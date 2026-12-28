import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { Observable, Subscription, finalize } from 'rxjs';
import { ConfigService } from '../shared/utils/config.service';
import { GroceryService } from '../shared/services/grocery.service';
import { UserService } from '../shared/services/user.service';
import { example } from '../shared/deals/planner';
import { recipeUnit } from '../recipe/models/recipe-format';
import { getTaxonomyValueLabel } from '../recipe/models/recipe-taxonomy';

type Preferences = Omit<ReturnType<typeof example>, 'days'> & {
    sessions:number; visits:number; avoid:string[]; usePantry:boolean; useCampaigns:boolean;
    weekly:boolean; language:'en'|'da'; notify:boolean;
};
interface Status {
    username:string; client:string; callback:string; scopes?:string[]; requested?:string[];
    preferences?: Preferences; expiresUtc?:string;
    weeklyEnabled:boolean; emailEnabled:boolean; weeklyDraft?:string; renewalDays:number;
}
interface Line { name:string; amount:number; amountType:string; }
interface Existing { title:string; plannedDate:string; mealSlot:string; servings:number; }
interface Review {
    version:string; approved:boolean; blocked:boolean; replace:boolean; expiresUtc:string; start:string;
    adults:number; days:{title:string; items:Line[]; instructions:string; kcal:number; protein:number}[][];
    changes:{previous:Existing[]; current:Existing[]; old:Line[]; needs:Line[]};
    report:{
        dailyPerAdult:{kcal:number; protein:number}[];
        targets: Preferences; checkout:number|null; pricedSubtotal:number|null; missing:string[]; meetsTargets:boolean;
        providers:{provider:string; status:string}[]; schedule:{day:number; cook:{title:string; servings:number}[]}[];
        pantryUsed?:{name:string; amount:number; unit:string}[];
        purchases:{name:string; chain:string; packages:number; checkout:number; kind:string; status:string; validTo?:string; membershipRequired?:boolean}[];
    };
}

@Component({
    standalone:true, imports:[CommonModule, FormsModule, RouterLink, TranslateModule],
    templateUrl:'./assistant.component.html',
    styleUrls:['../shared/deals/deals.css','../shared/deals/planner.component.css','./assistant.component.css']
})
export class AssistantComponent implements OnInit, OnDestroy {
    private readonly api = inject(ConfigService).getApiURI() + '/assistant';
    private readonly changes = inject(ChangeDetectorRef);
    private readonly translate = inject(TranslateService);
    private readonly formats = ['en-GB','da-DK'].map(locale => ({
        amount:new Intl.NumberFormat(locale,{maximumFractionDigits:3}),
        price:new Intl.NumberFormat(locale,{minimumFractionDigits:2,maximumFractionDigits:2}),
        day:new Intl.DateTimeFormat(locale,{weekday:'long',day:'numeric',month:'short',timeZone:'UTC'}),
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
    readonly fields = ['adults','budget','kcalMin','kcalMax','proteinMin','proteinMax','minutes','distinct','sessions','visits'] as const;
    readonly switches = ['batch','freezer','repeatBreakfast','repeatSnack'] as const;
    readonly priorities = ['usePantry','useCampaigns','economy'] as const;
    status?:Status;
    draft?:Review;
    targets:Preferences = { ...example(), visits:2, sessions:3, avoid:['pork','fish'],
        usePantry:true, useCampaigns:true, economy:true, weekly:false, notify:false,
        language:this.translate.currentLang === 'da' ? 'da' : 'en' };
    avoid = this.targets.avoid.join(', ');
    replace = false;
    busy = false;
    message = '';

    get ready() {
        const sync = this.groceries.sync;
        return !!sync && sync.known && !sync.pending && !sync.storageError && sync.status === 'saved';
    }
    get framed() { return window.self !== window.top; }
    ngOnInit() {
        if (this.framed || this.request && this.id || this.id && !/^[a-f0-9-]{36}$/.test(this.id)) {
            this.message = 'invalid'; return;
        }
        this.subscriptions.add(this.users.authStatus$.subscribe(() => {
            if (this.account !== this.users.groceryOwner()) this.clear();
        }));
        this.subscriptions.add(this.groceries.changed.subscribe(() => this.changes.markForCheck()));
        this.run(this.http.get<Status>(this.api, { params:this.request ? { request:this.request } : {} }), status => {
            this.status = status;
            if (this.request && !status.requested) this.message = 'invalid';
            if (status.preferences) {
                this.targets = status.preferences;
                this.avoid = status.preferences.avoid.join(', ');
            }
            if (this.id) this.run(this.http.get<Review>(this.api + '/draft/' + this.id), d => this.draft = d);
        });
    }
    ngOnDestroy() { this.subscriptions.unsubscribe(); }
    private clear() {
        this.subscriptions.unsubscribe();
        this.status = this.draft = undefined;
        this.message = 'invalid';
        this.changes.markForCheck();
    }
    private run<T>(request:Observable<T>, success:(data:T)=>void) {
        if (!this.account || this.account !== this.users.groceryOwner()) { this.clear(); return; }
        this.busy = true;
        this.message = '';
        this.subscriptions.add(request.pipe(finalize(() => {
            this.busy = false;
            this.changes.markForCheck();
        })).subscribe({
            next: value => this.account === this.users.groceryOwner() ? success(value) : this.clear(),
            error: e => this.message = e.status === 404 && !this.id ? 'disabled' : 'invalid'
        }));
    }
    consent(allow:boolean) {
        this.run(this.http.post<{redirect:string}>(this.api + '/consent', { request:this.request, allow }),
            response => window.location.replace(response.redirect));
    }
    revoke() {
        this.run(this.http.delete(this.api + '/grant'), () => {
            this.status!.scopes = undefined;
            this.message = 'revoked';
        });
    }
    save() {
        const body = { ...this.targets, notify:this.targets.weekly && this.targets.notify && !!this.status?.emailEnabled,
            avoid:this.avoid.split(',').map(s=>s.trim()).filter(Boolean) };
        this.run(this.http.put(this.api + '/preferences', body), () => {
            this.message = 'saved';
            this.targets = body;
            if (this.status?.weeklyDraft) {
                this.status.weeklyDraft = undefined;
                if (body.weekly) this.run(this.http.get<Status>(this.api), status => {
                    this.status = status;
                    this.message = 'saved';
                });
            }
        });
    }
    decide(approve:boolean) {
        if (this.busy || !this.draft || approve && (!this.ready || this.draft.blocked || this.draft.replace !== this.replace)) return;
        this.run(this.http.post<{saved:boolean}>(this.api + '/draft/' + this.id + (approve ? '/save' : ''), {
            version:this.draft.version, approve, replace:this.replace
        }), receipt => {
            if (approve && !receipt?.saved) { this.message = 'invalid'; return; }
            this.draft = undefined;
            this.message = approve ? 'approved' : 'cancelled';
            if (approve) this.groceries.refresh();
        });
    }
}
