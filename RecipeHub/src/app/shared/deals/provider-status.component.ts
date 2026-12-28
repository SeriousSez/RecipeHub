import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslateModule } from '@ngx-translate/core';
import { GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';

@Component({
    selector: 'app-provider-status', standalone: true, imports: [CommonModule, TranslateModule], styleUrls: ['./deals.css'],
    template: `
        @if (noPantry) { <p class="attention">{{ 'deal.noPantry' | translate }}</p> }
        @for (p of results.providers; track p.provider) {
            @if (p.status !== 'ok') {
                <p class="attention" role="status">{{ p.provider }} · {{ ('deal.' + p.status) | translate }} ({{ p.completed }}/{{ p.requests }})</p>
            }
        }
        <small>
            @for (p of results.providers; track p.provider) {
                @if (p.provider === 'ShelfAtlas') { <a href="https://shelfatlas.com" target="_blank" rel="noopener noreferrer">Data from ShelfAtlas</a> · }
                @else if (p.provider === 'Primat') { <a href="https://primat.nu" target="_blank" rel="noopener noreferrer">Prisdata från primat.nu</a> · }
                @else if (p.provider !== 'Stores') { {{ p.provider }} · }
            }
            {{ results.generatedAtUtc | date:'short' }}
        </small>
    `
})
export class ProviderStatusComponent {
    @Input() results: GroceryOfferSearchResponse;
    @Input() noPantry = false;
}
