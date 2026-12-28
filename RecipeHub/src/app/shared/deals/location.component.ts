import { Component, OnDestroy, Output, EventEmitter } from '@angular/core';
import { Subscription, finalize } from 'rxjs';
import { Place, ShoppingLocation } from './shopping-location.service';
import { hasChain } from './basket';

@Component({
    selector: 'app-shopping-location', standalone: false,
    templateUrl: './location.component.html', styleUrls: ['./deals.css']
})
export class LocationComponent implements OnDestroy {
    @Output() locationSaved = new EventEmitter<void>();
    @Output() locationChanged = new EventEmitter<void>();
    readonly chains = ['Netto', 'Rema 1000', 'Lidl', '365discount', 'Føtex', 'Bilka', 'SuperBrugsen',
        'Kvickly', 'Meny', 'Spar', 'Min Købmand', "Dagli'Brugsen", 'Løvbjerg'];
    readonly costs = ['visitCost', 'minimumSavings'] as const;
    query = '';
    country = 'DK';
    places: Place[] = [];
    busy = false;
    private request?: Subscription;
    private changes: Subscription;

    constructor(public location: ShoppingLocation) {
        location.connect();
        this.changes = location.changed.subscribe(() => {
            this.locationChanged.emit();
            this.query = '';
            this.places = [];
            this.request?.unsubscribe();
        });
    }

    ngOnDestroy() { this.request?.unsubscribe(); this.changes.unsubscribe(); }

    lookup() {
        if (this.busy || this.query.trim().length < 2) return;
        this.places = [];
        this.busy = true;
        this.location.notice = '';
        this.request = this.location.lookup(this.query, this.country).pipe(finalize(() => this.busy = false)).subscribe({
            next: rows => { this.places = rows; if (!rows.length) this.location.notice = 'noLocation'; },
            error: () => this.location.notice = 'lookupFailed'
        });
    }

    gps() {
        this.busy = true;
        this.request = this.location.detect().pipe(finalize(() => this.busy = false)).subscribe({ error: () => {} });
    }

    save(remove = false) {
        this.busy = true;
        this.request = this.location.save(remove).pipe(finalize(() => this.busy = false)).subscribe({
            next: () => { if (!remove && this.location.saved) this.locationSaved.emit(); },
            error: () => this.location.notice = 'saveFailed'
        });
    }

    state(chain: string) {
        const opts = this.location.options;
        return hasChain(opts.excludedChains, chain) ? 'exclude' : hasChain(opts.preferredChains, chain) ? 'prefer' : '';
    }

    member(chain: string) { return hasChain(this.location.options.memberships, chain); }

    update(chain: string, value: string, member: boolean) {
        const opts = this.location.options;
        for (const [list, add] of [[opts.preferredChains, value === 'prefer'], [opts.excludedChains, value === 'exclude'],
            [opts.memberships, member]] as const) {
            const index = list.findIndex(c => hasChain([c], chain));
            if (index >= 0) list.splice(index, 1);
            if (add) list.push(chain);
        }
        this.location.reset();
    }
}
