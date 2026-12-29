import { ChangeDetectorRef, Component, ElementRef, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { Observable, Subscription, finalize } from 'rxjs';
import { ConfigService } from '../shared/utils/config.service';
import { GroceryService } from '../shared/services/grocery.service';
import { UserService } from '../shared/services/user.service';
import { SharedModule } from '../shared/modules/shared.module';
import { Period, fromQuery, validPeriod } from '../shared/deals/period.component';
import { example } from '../shared/deals/planner';
import { recipeUnit } from '../recipe/models/recipe-format';
import { getTaxonomyValueLabel } from '../recipe/models/recipe-taxonomy';

type Preferences = Omit<ReturnType<typeof example>, 'days'> & {
    sessions:number; visits:number; avoid:string[]; usePantry:boolean; useCampaigns:boolean;
    weekly:boolean; language:'en'|'da'; notify:boolean;
};
interface Connection {
    client:string; callback:string; scopes:string[]; expiresUtc:string;
}
interface Status {
    username:string; client:string; callback:string; scopes?:string[]; requested?:string[];
    connections:Connection[];
    preferences?: Preferences; expiresUtc?:string;
    weeklyEnabled:boolean; emailEnabled:boolean; weeklyDraft?:string; renewalDays:number;
    hasLocation:boolean; scheduleIssue?:string; nextProposalUtc?:string;
    proposalStart?:string; proposalState?:string;
    connectedDraft?:string; connectedApproved?:boolean; connectedExpiresUtc?:string;
}
const limits = {
    adults:[1,10], budget:[1,100000], kcalMin:[1,20000], kcalMax:[1,20000],
    proteinMin:[0,2000], proteinMax:[0,2000], minutes:[1,1440], distinct:[1,6], sessions:[1,7], visits:[1,2]
} as const;
type Field = keyof typeof limits;
const errors = new Set([
    'invalid_adults','invalid_budget','invalid_calories','invalid_protein','invalid_minutes','invalid_distinct',
    'invalid_sessions','invalid_visits','invalid_avoid','invalid_language','notify_requires_weekly',
    'weekly_unavailable','email_unavailable','account_ineligible','save_location_first','review_changed',
    'replacement_blocked','storage_unavailable','login_required','approval_required','no_plan','invalid_period','too_many_drafts','planner_busy'
]);
function defaults(language:'da'|'en'):Preferences {
    const {days, ...targets} = example();
    return { ...targets, visits:2, sessions:3, avoid:['pork','fish'], usePantry:true,
        useCampaigns:true, economy:true, weekly:false, notify:false, language };
}
interface Line { name:string; amount:number; amountType:string; }
interface Existing { title:string; plannedDate:string; mealSlot:string; servings:number; }
interface Review {
    operationId:string; end:string; version:string; approved:boolean; blocked:boolean; replace:boolean; expiresUtc:string; start:string;
    adults:number; days:{title:string; items:Line[]; instructions:string; kcal:number; protein:number}[][];
    changes:{retained?:Existing[]; previous:Existing[]; current:Existing[]; old:Line[]; needs:Line[]};
    report:{
        effectiveBudget?:number; weeklyBudget?:number; budgetSource?:string; conflicts?:string[];
        dailyPerAdult:{kcal:number; protein:number}[];
        targets: Preferences; remainingBudget?:number|null; checkout:number|null; pricedSubtotal:number|null; missing:string[]; meetsTargets:boolean;
        providers:{provider:string; status:string}[]; schedule:{day:number; cook:{title:string; servings:number}[]}[];
        pantryUsed?:{name:string; amount:number; unit:string}[];
        purchases:{name:string; packageSize?:string; chain:string; packages:number; checkout:number; kind:string; status:string; validTo?:string; membershipRequired?:boolean}[];
    };
}

@Component({
    standalone:true, imports:[CommonModule, FormsModule, RouterLink, TranslateModule, SharedModule],
    templateUrl:'./assistant.component.html',
    styleUrls:['../shared/deals/deals.css','../shared/deals/planner.component.css','./assistant.component.css']
})
export class AssistantComponent implements OnInit, OnDestroy {
    private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
    private readonly api = inject(ConfigService).getApiURI() + '/assistant';
    private readonly changes = inject(ChangeDetectorRef);
    private readonly translate = inject(TranslateService);
    private readonly formats = ['en-GB','da-DK'].map(locale => ({
        amount:new Intl.NumberFormat(locale,{maximumFractionDigits:3}),
        price:new Intl.NumberFormat(locale,{minimumFractionDigits:2,maximumFractionDigits:2}),
        day:new Intl.DateTimeFormat(locale,{weekday:'long',day:'numeric',month:'short',year:'numeric',timeZone:'UTC'}),
        expires:new Intl.DateTimeFormat(locale,{day:'numeric',month:'short',hour:'2-digit',minute:'2-digit',
            timeZone:'Europe/Copenhagen',timeZoneName:'short'})
    }));
    get format() { return this.formats[this.translate.currentLang === 'da' ? 1 : 0]; }
    expiration(utc:string) { return utc ? this.format.expires.format(new Date(utc)) : ''; }
    day(start:string, offset:number) { return this.format.day.format(Date.parse(start.slice(0,10)) + offset * 86400000); }
    quantity(amount:number, unit:string) { return this.format.amount.format(amount) + ' ' + recipeUnit(unit,this.translate,amount); }
    slot(value:string) { return getTaxonomyValueLabel(value,this.translate); }
    ingredient(name:string) {
        // Keep catalogue keys, saved grocery data and recipe titles intact.
        const labels = this.translate.instant('assistant.ingredients');
        return Object.hasOwn(labels,name) ? labels[name] : name;
    }
    private readonly http = inject(HttpClient);
    private readonly users = inject(UserService);
    private readonly groceries = inject(GroceryService);
    private readonly account = this.users.groceryOwner();
    private readonly params = inject(ActivatedRoute).snapshot.queryParamMap;
    private readonly subscriptions = new Subscription();
    readonly request = this.params.get('request');
    readonly id = this.params.get('draft');
    period:Period = fromQuery(this.params.get('start'),this.params.get('end'),'remaining');
    get canPrepare() { return !this.busy && !this.dirty && this.status?.preferences && this.status.hasLocation && validPeriod(this.period); }
    savedRange?:Period;
    savedCount = 0;
    savedLines = 0;
    private attempt?:{key:string; operationId:string};
    prepare() {
        if (!this.canPrepare) return;
        const key = JSON.stringify(this.period);
        if (this.attempt?.key !== key) this.attempt = { key, operationId:crypto.randomUUID() };
        this.run(this.http.post<Review>(this.api + '/prepare', {
            ...this.period, operationId:this.attempt.operationId, language:this.translate.currentLang === 'da' ? 'da' : 'en'
        }), d => window.location.assign('/assistant?draft=' + d.operationId));
    }
    readonly fields = Object.keys(limits) as Field[];
    readonly limits = limits;
    readonly switches = ['batch','freezer','repeatBreakfast','repeatSnack'] as const;
    readonly priorities = ['usePantry','useCampaigns','economy'] as const;
    status?:Status;
    draft?:Review;
    private readonly initial = defaults(this.translate.currentLang === 'da' ? 'da' : 'en');
    targets = {...this.initial};
    avoid = this.targets.avoid.join(', ');
    replace = false;
    private pending = 0;
    get busy() { return this.pending > 0; }
    message = '';
    error = '';

    get dirty() {
        const saved = this.status?.preferences ?? this.initial;
        return this.avoid !== saved.avoid.join(', ') ||
            (Object.keys(this.targets) as (keyof Preferences)[]).some(k => k !== 'avoid' && this.targets[k] !== saved[k]);
    }
    toggleWeekly(enabled:boolean) {
        this.targets.weekly = enabled;
        if (!enabled) this.targets.notify = false;
    }
    get needsLocation() { return this.targets.weekly && this.status?.hasLocation === false; }
    get scheduled() { return !!this.status?.preferences?.weekly && !this.status.scheduleIssue; }
    get emailOn() { return this.scheduled && this.status?.preferences?.notify && this.status.emailEnabled; }

    edit() { this.message = this.error = ''; }
    private load(status: Status) {
        this.status = status;
        this.targets = {...(status.preferences ?? this.initial)};
        this.avoid = this.targets.avoid.join(', ');
    }
    locationSaved() {
        // Refresh eligibility only. The location is saved independently of the unsaved form.
        this.run(this.http.get<Status>(this.api), status => {
            this.status = status;
            this.message = 'locationSaved';
        });
    }
    fieldError(key:Field) {
        const value = this.targets[key];
        const [min,max] = limits[key];
        const invalid = !Number.isInteger(value) || value < min || value > max;
        if (key === 'kcalMin' || key === 'kcalMax')
            return invalid || this.targets.kcalMin > this.targets.kcalMax ? 'invalid_calories' : '';
        if (key === 'proteinMin' || key === 'proteinMax')
            return invalid || this.targets.proteinMin > this.targets.proteinMax ? 'invalid_protein' : '';
        return invalid ? 'invalid_' + key : '';
    }

    get ready() {
        const sync = this.groceries.sync;
        return !!sync && sync.known && !sync.pending && !sync.storageError && sync.status === 'saved';
    }
    get framed() { return window.self !== window.top; }
    ngOnInit() {
        if (this.framed || this.request && this.id || this.id && !/^[a-f0-9-]{36}$/.test(this.id)) {
            this.error = 'invalid'; return;
        }
        this.subscriptions.add(this.users.authStatus$.subscribe(() => {
            if (this.account !== this.users.groceryOwner()) this.clear();
        }));
        this.subscriptions.add(this.groceries.changed.subscribe(() => this.changes.markForCheck()));
        this.run(this.http.get<Status>(this.api, { params:this.request ? { request:this.request } : {} }), status => {
            this.load(status);
            if (this.request && !status.requested) this.error = 'invalid';
            if (this.id) this.run(this.http.get<Review>(this.api + '/draft/' + this.id), d => this.draft = d);
        });
    }
    ngOnDestroy() { this.subscriptions.unsubscribe(); }
    private clear() {
        this.subscriptions.unsubscribe();
        this.status = this.draft = undefined;
        this.error = 'invalid';
        this.changes.markForCheck();
    }
    private run<T>(request:Observable<T>, success:(data:T)=>void) {
        if (!this.account || this.account !== this.users.groceryOwner()) { this.clear(); return; }
        this.pending++;
        this.edit();
        this.subscriptions.add(request.pipe(finalize(() => {
            this.pending--;
            this.changes.markForCheck();
        })).subscribe({
            next: value => this.account === this.users.groceryOwner() ? success(value) : this.clear(),
            error: (e:HttpErrorResponse) => {
                const code = e.error?.code;
                this.error = errors.has(code) ? code :
                    e.status === 0 ? 'offline' :
                    e.status === 401 ? 'login_required' :
                    e.status === 403 ? 'forbidden' :
                    e.status === 404 ? (this.id ? 'missingDraft' : 'disabled') :
                    e.status === 412 ? 'review_changed' :
                    e.status === 413 ? 'tooLarge' :
                    e.status === 429 ? 'limited' :
                    e.status === 400 ? (this.request ? 'invalid' : 'badInput') : 'serverError';
                if (this.status && code === 'save_location_first') {
                    this.status = {...this.status, hasLocation:false, scheduleIssue:code};
                }
            }
        }));
    }
    consent(allow:boolean) {
        this.run(this.http.post<{redirect:string}>(this.api + '/consent', { request:this.request, allow }),
            response => window.location.replace(response.redirect));
    }
    revoke(client:string) {
        this.run(this.http.delete<Status>(this.api + '/grant', {params:{client_id:client}}), status => {
            this.status = status;
            this.message = 'revoked';
        });
    }
    save() {
        if (this.busy || !this.status) return;
        this.edit();
        const invalid = this.fields.find(key => this.fieldError(key));
        if (invalid) { this.error = this.fieldError(invalid); return; }
        const avoid = this.avoid.split(',').map(s => s.trim()).filter(Boolean);
        if (avoid.length > 30 || avoid.some(s => s.length > 60 || /[\p{Cc}]/u.test(s))) {
            this.error = 'invalid_avoid'; return;
        }
        if (this.needsLocation) {
            this.error = 'save_location_first';
            this.host.nativeElement.querySelector<HTMLButtonElement>('.location-trigger')?.focus();
            return;
        }
        if (this.targets.weekly && this.targets.notify && !this.status.emailEnabled) {
            this.error = 'email_unavailable'; return;
        }
        const body = {...this.targets, avoid};
        this.run(this.http.put<Status>(this.api + '/preferences', body), status => {
            this.load(status);
            this.message = 'saved';
        });
    }
    decide(approve:boolean) {
        if (this.busy || !this.draft || approve && (!this.ready || this.draft.blocked || this.draft.replace !== this.replace)) return;
        this.run(this.http.post<{saved:boolean}>(this.api + '/draft/' + this.id + (approve ? '/save' : ''), {
            version:this.draft.version, approve, replace:this.replace
        }), receipt => {
            if (approve && !receipt?.saved) { this.error = 'review_changed'; return; }
            if (approve && this.draft) {
                this.savedRange = {start:this.draft.start,end:this.draft.end};
                this.savedCount = this.draft.days.length * 4;
                this.savedLines = this.draft.changes.needs.length;
            }
            this.draft = undefined;
            this.message = approve ? 'approved' : 'cancelled';
            if (approve) this.groceries.refresh();
        });
    }
}
