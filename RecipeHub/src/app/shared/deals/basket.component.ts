import { Component, Input, OnChanges } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';
import { Basket, Strategies } from './basket';
import { recipeUnit } from '../../recipe/models/recipe-format';

@Component({
    selector: 'app-basket', standalone: false, styleUrls: ['./deals.css'],
    templateUrl: './basket.component.html'
})
export class BasketComponent implements OnChanges {
    @Input() strategies: Strategies;
    @Input() visits = 2;
    @Input() budget?: number;
    readonly keys = ['single', 'convenient', 'multi'] as const;
    selected: typeof this.keys[number] = 'convenient';
    constructor(public i18n: TranslateService) {}
    ngOnChanges() { this.selected = 'convenient'; }
    get current(): Basket { return this.strategies[this.selected]; }
    unit(label: string) { return recipeUnit(label, this.i18n, 2); }
    get locale() { return this.i18n.currentLang || 'en'; }
}
