import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { from, mergeMap, scan, last, Observable, Subject, Subscription, catchError, defer, finalize, forkJoin, map, of, switchMap, takeUntil, tap, throwError, timeout } from 'rxjs';
import { PantryService } from '../../pantry/pantry.service';
import { PantryItem } from '../../pantry/pantry-item.interface';
import { ConfigService } from '../utils/config.service';
import { GroceryService } from '../services/grocery.service';
import { UserService } from '../services/user.service';
import { GroceryOfferSearchResponse, GroceryOfferSearchRequest } from '../models/grocery-offer-search.interface';
import { defaults, ShoppingOptions } from './basket';

export interface Place { label: string; latitude: number; longitude: number }
export interface Preference extends Place, ShoppingOptions { radiusKm: number }

export function locate(geo?: Geolocation) {
    return new Observable<Place>(subscriber => {
        if (!geo) { subscriber.error(new Error('unavailable')); return; }
        geo.getCurrentPosition(({ coords }) => {
            subscriber.next({ label: 'GPS', latitude: coords.latitude, longitude: coords.longitude });
            subscriber.complete();
        }, e => subscriber.error(new Error(e.code === 1 ? 'denied' : 'unavailable')),
        { enableHighAccuracy: false, timeout: 8000, maximumAge: 120000 });
    });
}

@Injectable({ providedIn: 'root' })
export class ShoppingLocation {
    private readonly api: string;
    private owner?: string;
    private session: string | null = null;
    private load?: Subscription;
    private version = 0;
    saved?: Preference;
    place?: Place;
    options = defaults();
    radiusKm = 10;
    notice = '';
    open = false;
    loading = false;
    readonly changed = new Subject<void>();

    constructor(private http: HttpClient, config: ConfigService, private user: UserService,
                private pantry: PantryService, private groceries: GroceryService) {
        this.api = config.getApiURI() + '/grocery/';
        user.authStatus$.subscribe(() => this.connect());
        window.addEventListener('storage', e => {
            if (!e.key || ['userId', 'authToken'].includes(e.key)) this.connect();
        });
        window.addEventListener('focus', () => this.connect());
    }

    get authenticated() { return !!this.owner && this.owner === this.user.groceryOwner(); }

    private headers() {
        const token = this.user.groceryToken(this.owner!);
        if (!token) throw Error('login');
        return { headers: { Authorization: 'Bearer ' + token } };
    }

    connect() {
        const owner = this.user.groceryOwner() || '';
        const token = localStorage.getItem('authToken');
        if (owner === this.owner && this.session === token) return;
        this.session = token;
        this.load?.unsubscribe();
        this.owner = owner;
        this.saved = this.place = undefined;
        this.options = defaults();
        this.radiusKm = 10;
        this.open = false;
        this.reset();
        const version = this.version;
        if (!owner) return;
        this.loading = true;
        this.load = this.http.get<Preference | null>(this.api + 'preferences', this.headers())
            .pipe(timeout(7000), finalize(() => this.loading = false)).subscribe({
                next: value => {
                    if (this.authenticated && value && this.version === version) {
                        this.saved = value;
                        this.restore();
                    }
                },
                error: () => { if (this.authenticated && this.version === version) this.notice = 'loadFailed'; }
            });
    }

    reset() {
        this.version++;
        this.notice = '';
        this.changed.next();
    }

    select(place: Place) {
        this.place = { label: place.label, latitude: place.latitude, longitude: place.longitude };
        this.reset();
    }

    restore() {
        if (!this.saved) return;
        const { radiusKm, preferredChains, excludedChains, memberships } = this.saved;
        this.radiusKm = radiusKm;
        this.options = { visitCost: this.saved.visitCost ?? 5, minimumSavings: this.saved.minimumSavings ?? 5,
            preferredChains: [...preferredChains], excludedChains: [...excludedChains], memberships: [...memberships] };
        this.select(this.saved);
    }

    lookup(query: string, countryCode: string) {
        return this.http.post<Place[]>(this.api + 'locations', { query: query.trim(), countryCode }).pipe(timeout(18000));
    }

    detect() {
        const version = this.version;
        return locate(typeof navigator === 'undefined' ? undefined : navigator.geolocation).pipe(
            tap(place => {
                if (version !== this.version) throw Error('changed');
                this.select(place);
            }),
            catchError(error => {
                if (version === this.version) {
                    this.open = true;
                    this.notice = error.message === 'denied' ? 'denied' : 'noGPS';
                }
                return throwError(() => error);
            }));
    }

    save(remove = false) {
        const owner = this.owner;
        const session = this.session;
        const version = this.version;
        const url = this.api + 'preferences';
        const payload = { ...this.place, ...this.options, radiusKm: this.radiusKm };
        return defer(() => {
            if (session !== localStorage.getItem('authToken') || version !== this.version) throw Error('changed');
            return remove ? this.http.delete<null>(url, this.headers()) :
            this.http.put<Preference>(url, payload, this.headers()); }).pipe(timeout(9000), tap(value => {
            if (owner !== this.owner || !this.authenticated || this.version !== version) return;
            this.saved = value ?? undefined;
            if (remove) {
                this.place = undefined;
                this.options = defaults();
                this.radiusKm = 10;
                this.reset();
            }
            this.notice = remove ? 'removed' : 'saved';
        }));
    }

    search(request: Partial<GroceryOfferSearchRequest> & {ingredientNames: string[]},
           progress?: (done: number, total: number, partial: GroceryOfferSearchResponse) => void) {
        this.connect();
        const owner = this.owner;
        const current = this.place ? of(this.place) : this.detect();
        return current.pipe(switchMap(place => {
            const version = this.version;
            const stock = owner ? this.pantry.readDocument(owner).pipe(timeout(7000), map(doc => ({ items: doc.items, tag: doc.tag })),
                catchError(() => of(null))) : of({items: this.pantry.guestStock(), tag: undefined});
            const names = [...new Set(request.ingredientNames)];
            const dk = place.latitude >= 54.5 && place.latitude <= 57.8 && place.longitude >= 8 && place.longitude < 12.9;
            const size = dk && progress ? Math.max(4, Math.ceil(names.length / 4)) : names.length;
            const groups = Array.from({length: Math.ceil(names.length / size)}, (_,i) => names.slice(i*size, (i+1)*size));
            let done = 0;
            const offers = from(groups).pipe(mergeMap(ingredientNames => this.groceries.findNearbyOffers({
                countryCode: 'DK', ...request, ingredientNames, latitude: place.latitude, longitude: place.longitude,
                radiusKm: this.radiusKm, preferredChains: this.options.preferredChains,
                excludedChains: this.options.excludedChains
            }).pipe(timeout(55000), tap(() => done += ingredientNames.length)), 2),
                scan((a,b) => combine(a,b)), tap(result => {
                    if (version !== this.version || owner !== (this.user.groceryOwner() || '')) throw Error('changed');
                    progress?.(done, names.length, result);
                }), last());
            return forkJoin({ stock, offers }).pipe(takeUntil(this.changed), map(value => {
                if (version !== this.version || owner !== (this.user.groceryOwner() || '')) throw Error('changed');
                return { ...value, stock: value.stock?.items ?? null, pantryTag: value.stock?.tag };
            }));
        }));
    }
}

function combine(a: GroceryOfferSearchResponse, b: GroceryOfferSearchResponse): GroceryOfferSearchResponse {
    const providers = new Map((a.providers ?? []).map(p => [p.provider, p]));
    for (const p of b.providers ?? []) {
        const previous = providers.get(p.provider);
        if (!previous) { providers.set(p.provider, p); continue; }
        providers.set(p.provider, { ...p, status: previous.status === p.status ? p.status : 'partial',
            requests: previous.requests + p.requests, completed: previous.completed + p.completed,
            cacheHits: previous.cacheHits + p.cacheHits, elapsedMs: previous.elapsedMs + p.elapsedMs });
    }
    return { ...b, providers: [...providers.values()], stores: b.stores?.length ? b.stores : a.stores,
        offers: [...a.offers, ...b.offers], unmatchedIngredients: [...a.unmatchedIngredients, ...b.unmatchedIngredients],
        ingredientDisplayNames: { ...a.ingredientDisplayNames, ...b.ingredientDisplayNames },
        availableCategories: [...new Set([...(a.availableCategories ?? []), ...(b.availableCategories ?? [])])] };
}
