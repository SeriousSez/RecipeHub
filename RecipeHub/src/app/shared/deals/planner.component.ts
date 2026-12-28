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
import { ShoppingLocation } from './shopping-location.service';
import { candidates, example, Meal, Plan, planWeek, Targets } from './planner';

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
    readonly fields = ['adults', 'days', 'budget', 'minutes', 'kcalMin', 'kcalMax', 'proteinMin', 'proteinMax', 'distinct'] as const;
    plan?: Plan;
    results?: GroceryOfferSearchResponse;
    noPantry = false;
    busy = false;
    error = '';
    progress = { done: 0, total: 0, found: 0 };
    start = this.monday(new Date());
    replace = false;
    review?: Review;
    saving = false;
    status = '';
    recovery = '';
    private pantryTag?: string;
    private proposal?: ReturnType<PlannerComponent['propose']>;
    private saveRequest?: Subscription;
    private readonly api: string;

    private monday(date: Date) {
        date.setDate(date.getDate() - (date.getDay()+6)%7);
        return date.toLocaleDateString('sv-SE');
    }

    move(days: number) {
        const date = new Date(this.start + 'T12:00:00');
        date.setDate(date.getDate()+days);
        this.start = this.monday(date);
        this.resetReview();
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
            replace: this.replace, confirmed: false, pantryTag: this.pantryTag,
            days: this.plan!.menu.map(day => day.meals.map(m => ({
                title: this.label(m), recipeId: m.recipeId, kcal: m.kcal, protein: m.protein, minutes: m.minutes,
                instructions: m.recipeId ? m.instructions : this.translate.instant('deal.' + m.title + 'Steps'),
                batch: m.freezes && this.targets.freezer && this.targets.batch,
                items: m.items.map(({name,amount,amountType}) => ({name,amount,amountType}))
            }))) };
    }

    inspect() {
        if (!this.ready || !this.plan || this.plan.menu.length !== 7) return;
        this.resetReview();
        const body = this.propose();
        this.saving = true;
        this.saveRequest = this.http.post<Review>(this.api + 'preview', body).pipe(
            timeout(15000), finalize(() => this.saving = false)).subscribe({
            next: value => { this.review = value; this.proposal = body; },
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
                next: () => this.saved(key,id),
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
                next: () => this.saved(key,id),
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

    private saved(key: string, id: string) {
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
        this.api = config.getApiURI() + '/foodplan/week/';
        this.locationChange = location.changed.subscribe(() => {
            this.saveRequest?.unsubscribe();
            this.resetReview();
            this.plan = this.results = undefined;
            this.replace = false;
            this.readPending();
        });
        this.readPending();
    }
    private readPending() {
        this.recovery = '';
        try { if (this.location.authenticated) this.recovery = localStorage.getItem(this.key) ?? ''; }
        catch { this.status = 'storage'; }
    }
    ngOnChanges() { this.clear(); }
    ngOnDestroy() { this.clear(); this.locationChange.unsubscribe(); }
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
        this.avoidChange.emit('pork, fish');
    }
    label(m: Meal) { return m.recipeId ? m.title : this.translate.instant('deal.' + m.title); }
    unit(label: string, n: number) { return recipeUnit(label, this.translate, n); }
    get valid() {
        const t = this.targets;
        return this.fields.every(k => Number.isSafeInteger(t[k]) && t[k] > 0) &&
            t.kcalMax >= t.kcalMin && t.proteinMax >= t.proteinMin && t.days <= 7 && t.adults <= 10 && t.distinct <= 6;
    }
    generate() {
        if (!this.valid || this.busy) return;
        this.clear();
        const avoid = this.avoid.split(',').map(s => s.trim()).filter(Boolean);
        const pool = candidates(this.recipes, this.targets, avoid);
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
                    this.plan = planWeek(pool, this.targets, offers, stock ?? [], this.location.options, this.visits);
                    if (!this.plan) this.error = 'noPlan';
                },
                error: () => this.error = 'planFailed'
            });
    }
}
