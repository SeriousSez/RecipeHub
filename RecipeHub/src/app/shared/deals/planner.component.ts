import { Component, EventEmitter, Input, OnChanges, OnDestroy, Output } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';
import { HttpClient } from '@angular/common/http';
import { ConfigService } from '../utils/config.service';
import { GroceryService } from '../services/grocery.service';
import { UserService } from '../services/user.service';
import { Subscription, timeout, finalize } from 'rxjs';
import { Recipe } from '../../recipe/models/recipe.interface';
import { recipeUnit } from '../../recipe/models/recipe-format';
import { GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';
import { optimize } from './basket';
import { ShoppingLocation } from './shopping-location.service';
import { Period, duration, preset, shift, validPeriod } from './period.component';
import { candidates, conflicts, example, Meal, periodBudget, Plan, planWeek, Targets } from './planner';

interface Row { name: string; amount: number; amountType: string; }
interface Review {
    tag: string; needs: Row[]; old: Row[]; blocked: boolean;
    current: {title:string; plannedDate:string; mealSlot:string; repeatWeekly:boolean}[];
    previous: {recipe:{title:string}; plannedDate:string; mealSlot:string}[];
}

@Component({
    selector: 'app-deal-planner', standalone: false,
    templateUrl: './planner.component.html', styleUrls: ['./deals.css', './planner.component.css']
})
export class PlannerComponent implements OnChanges, OnDestroy {
    @Input() recipes: Recipe[] = [];
    @Input() visits = 2;
    @Input() avoid = '';
    @Output() avoidChange = new EventEmitter<string>();
    targets: Targets = example();
    readonly switches = ['repeatBreakfast','repeatSnack','batch','freezer'] as const;
    readonly fields = ['adults', 'minutes', 'kcalMin', 'kcalMax', 'proteinMin', 'proteinMax', 'distinct'] as const;
    plan?: Plan;
    results?: GroceryOfferSearchResponse;
    noPantry = false;
    busy = false;
    error = '';
    progress = { done: 0, total: 0, found: 0 };
    period:Period = preset('week');
    weekly = 460;
    saved?:Targets & {avoid:string[], usePantry:boolean, visits:number};
    useSaved = false;
    private preferences?:Subscription;
    private preferenceOwner?:string|null;
    loadingPreferences = false;
    private assistantApi:string;
    private attempt?:{ key:string; operationId:string };
    get start() { return this.period.start; }
    get issues() { return this.plan ? conflicts(this.plan,this.targets) : []; }
    date(day:number) { return shift(this.start,day); }
    replace = false;
    review?: Review;
    saving = false;
    status = '';
    recovery = '';
    private pantryTag?: string;
    private proposal?: ReturnType<PlannerComponent['propose']>;
    private saveRequest?: Subscription;
    private readonly api: string;

    selectPeriod(value:Period) {
        this.clear();
        this.period = value;
        this.targets.days = duration(value);
        this.targets.budget = periodBudget(this.weekly,this.targets.days,value.budget);
    }

    private get key() { return 'recipehub-week-receipt:' + this.users.groceryOwner(); }
    get ready() {
        const list = this.groceries.sync;
        return !!this.pantryTag && this.location.authenticated && list?.known && !list.pending &&
            !list.storageError && list.status === 'saved' && !this.saving && !this.recovery;
    }

    resetReview() {
        this.review = this.proposal = undefined;
        this.status = '';
    }

    private propose() {
        return { operationId: crypto.randomUUID(), start: this.start, adults: this.targets.adults,
            replace: this.replace, confirmed: false, usePantry: this.saved?.usePantry ?? true, pantryTag: this.pantryTag,
            days: this.plan!.menu.map(day => day.meals.map(m => ({
                title: this.label(m), recipeId: m.recipeId, kcal: m.kcal, protein: m.protein, minutes: m.minutes,
                instructions: m.recipeId ? m.instructions : this.translate.instant('deal.' + m.title + 'Steps'),
                batch: m.freezes && this.targets.freezer && this.targets.batch,
                items: m.items.map(({name,amount,amountType}) => ({name,amount,amountType}))
            }))) };
    }

    inspect() {
        if (!this.ready || !this.plan || this.plan.menu.length !== duration(this.period)) return;
        this.resetReview();
        const body = this.propose();
        this.saving = true;
        this.saveRequest = this.http.post<Review>(this.api + 'preview', body).pipe(
            timeout(15000), finalize(() => this.saving = false)).subscribe({
            next: value => {
                this.review = value;
                this.proposal = body;
                // Reprice the exact net quantities after server-side reservations
                // for retained meals. They have already been deducted from these rows.
                if (this.plan && this.results) {
                    const net = value.needs.map(row => ({...row,description:'',created:'',image:null}));
                    const strategies = optimize(net,this.results.offers,[],this.location.options,this.visits);
                    this.plan = {...this.plan,strategies};
                    this.plan.meetsTargets = this.issues.length === 0;
                }
            },
            error: () => this.status = 'changed'
        });
    }

    confirm() {
        if (!this.ready || !this.review || this.review.blocked || !this.proposal) return;
        const id = this.proposal.operationId;
        const key = this.key;
        try { localStorage.setItem(key, id); } catch { this.status = 'storage'; return; }
        this.recovery = id;
        this.saving = true;
        const headers = { 'If-Match': this.review.tag };
        this.saveRequest = this.http.post(this.api + 'confirm', { ...this.proposal, confirmed: true }, {headers})
            .pipe(timeout(20000), finalize(() => this.saving = false)).subscribe({
                next: () => this.onSaved(key,id),
                error: e => {
                    if (this.key !== key) return;
                    if ([400,403,409,412,428].includes(e.status)) {
                        this.forget(key,id);
                        this.resetReview();
                        this.status = 'changed';
                    } else this.status = 'uncertain';
                }
            });
    }

    check() {
        const key = this.key;
        const id = this.recovery;
        if (!this.location.authenticated || !id || this.saving) return;
        this.saving = true;
        this.saveRequest = this.http.get(this.api + 'receipt/' + encodeURIComponent(id))
            .pipe(timeout(12000), finalize(() => this.saving = false)).subscribe({
                next: () => this.onSaved(key,id),
                error: e => {
                    if (key !== this.key) return;
                    if (e.status === 404) {
                        this.forget(key,id);
                        this.status = 'unconfirmed';
                    } else this.status = 'uncertain';
                }
            });
    }

    private forget(key: string, id: string) {
        if (localStorage.getItem(key) === id) localStorage.removeItem(key);
        this.recovery = '';
    }

    private onSaved(key: string, id: string) {
        if (key !== this.key) return;
        this.forget(key,id);
        this.resetReview();
        this.status = 'committed';
        this.groceries.refresh();
    }

    private request?: Subscription;
    private locationChange: Subscription;
    constructor(public location: ShoppingLocation, public translate: TranslateService,
                private http: HttpClient, config: ConfigService, private groceries: GroceryService, private users: UserService) {
        this.assistantApi = config.getApiURI() + '/assistant';
        this.loadPreferences();
        this.api = config.getApiURI() + '/foodplan/week/';
        this.locationChange = location.changed.subscribe(() => {
            if (this.preferenceOwner !== this.users.groceryOwner()) this.loadPreferences();
            this.saveRequest?.unsubscribe();
            this.resetReview();
            this.plan = this.results = undefined;
            this.replace = false;
            this.readPending();
        });
        this.readPending();
    }
    private loadPreferences() {
        this.preferences?.unsubscribe();
        this.saved = this.attempt = undefined;
        this.useSaved = false;
        this.targets = example();
        this.weekly = this.targets.budget;
        this.selectPeriod(this.period);
        const owner = this.preferenceOwner = this.users.groceryOwner();
        if (!owner || !this.location.authenticated) return;
        this.loadingPreferences = true;
        this.preferences = this.http.get<{preferences?:NonNullable<PlannerComponent['saved']>,hasLocation:boolean}>(this.assistantApi)
            .pipe(timeout(10000),finalize(() => this.loadingPreferences = false)).subscribe({
                next: s => {
                    if (!s?.preferences || this.users.groceryOwner() !== owner) return;
                    this.saved = s.preferences;
                    this.weekly = this.saved.budget;
                    this.targets = {...this.saved,days:duration(this.period)};
                    this.useSaved = s.hasLocation;
                    this.selectPeriod(this.period);
                }, error: () => { /* Manual planning remains available without the assistant. */ }
            });
    }
    private readPending() {
        this.recovery = '';
        try { if (this.location.authenticated) this.recovery = localStorage.getItem(this.key) ?? ''; }
        catch { this.status = 'storage'; }
    }
    ngOnChanges() { this.clear(); }
    ngOnDestroy() { this.preferences?.unsubscribe(); this.clear(); this.locationChange.unsubscribe(); }
    clear() {
        this.request?.unsubscribe();
        this.saveRequest?.unsubscribe();
        this.resetReview();
        this.replace = false;
        this.pantryTag = undefined;
        this.plan = this.results = undefined;
        this.error = '';
    }
    preset() {
        this.clear();
        this.targets = example();
        this.weekly = this.saved?.budget ?? this.targets.budget;
        this.selectPeriod(preset('week'));
        this.avoidChange.emit('pork, fish');
    }
    label(m: Meal) { return m.recipeId ? m.title : this.translate.instant('deal.' + m.title); }
    unit(label: string, n: number) { return recipeUnit(label, this.translate, n); }
    get valid() {
        const t = this.targets;
        if (!validPeriod(this.period)) return false;
        if (this.useSaved) return !!this.saved;
        return this.fields.every(k => Number.isSafeInteger(t[k]) && t[k] >= (k.startsWith('protein') ? 0 : 1)) &&
            t.kcalMax >= t.kcalMin && t.proteinMax >= t.proteinMin && t.days <= 14 && t.adults <= 10 && t.distinct <= 6;
    }
    generate() {
        if (!this.valid || this.busy || this.loadingPreferences) return;
        this.clear();
        if (this.useSaved) {
            const owner = this.users.groceryOwner();
            const avoid = this.avoid.split(',').map(s => s.trim()).filter(Boolean);
            const key = JSON.stringify([owner,this.period,avoid]);
            if (this.attempt?.key !== key) this.attempt = {key,operationId:crypto.randomUUID()};
            this.busy = true;
            this.request = this.http.post<{operationId:string}>(this.assistantApi + '/prepare', {
                ...this.period, avoid, operationId:this.attempt.operationId, language:this.translate.currentLang === 'da' ? 'da' : 'en'
            }).pipe(finalize(() => this.busy = false)).subscribe({
                next: d => {
                    if (owner === this.users.groceryOwner()) window.location.assign('/assistant?draft=' + d.operationId);
                },
                error: e => this.error = e.error?.code === 'no_plan' ? 'noPlan' :
                    e.error?.code === 'invalid_avoid' ? 'invalidAvoid' : 'planFailed'
            });
            return;
        }
        const avoid = [...new Set([...(this.saved?.avoid ?? []), ...this.avoid.split(',').map(s => s.trim()).filter(Boolean)])];
        const pool = candidates(this.recipes.filter(r => r.instructions?.trim()), this.targets, avoid);
        const ingredientNames = Array.from(new Set(pool.flatMap(m => m.items.map(i => i.name))));
        if (!ingredientNames.length) { this.error = 'noPlan'; return; }
        this.busy = true;
        this.progress = { done: 0, total: ingredientNames.length, found: 0 };
        this.request = this.location.search({ ingredientNames, avoid, shoppingPreference: 'deals' }, (done,total,offers) => {
            this.progress = { done, total, found: offers.offers.length };
            this.results = offers;
        })
            .pipe(finalize(() => this.busy = false)).subscribe({
                next: ({ stock, offers, pantryTag }) => {
                    this.noPantry = stock == null;
                    this.results = offers;
                    this.pantryTag = pantryTag;
                    this.plan = planWeek(pool, this.targets, offers, this.saved?.usePantry === false ? [] : stock ?? [], this.location.options, this.visits, undefined, undefined, this.start);
                    if (!this.plan) this.error = 'noPlan';
                },
                error: () => this.error = 'planFailed'
            });
    }
}
