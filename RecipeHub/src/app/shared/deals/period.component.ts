import { TranslateService } from '@ngx-translate/core';
import { Component, EventEmitter, Input, Output } from '@angular/core';
import { dayInDenmark } from './basket';
import { periodBudget } from './planner';

export interface Period { start:string; end:string; budget?:number|null; }
export function shift(date:string, days:number) {
    return new Date(Date.parse(date) + days * 86400000).toISOString().slice(0,10);
}
export function duration({start,end}:Period) {
    const valid = (date:string) => /^\d{4}-\d\d-\d\d$/.test(date) && date >= '1000-01-01' &&
        date <= '9998-12-31' && Number.isFinite(Date.parse(date)) && shift(date,0) === date;
    if (!valid(start) || !valid(end)) return 0;
    const days = 1 + (Date.parse(end) - Date.parse(start)) / 86400000;
    return days > 0 && days <= 14 ? days : 0;
}
export function validPeriod(period:Period) {
    const b = period.budget;
    return duration(period) > 0 && (b == null || Number.isInteger(b) && b >= 1 && b <= 100000);
}
export function preset(name:string, today = dayInDenmark()):Period {
    const monday = shift(today, -((new Date(today).getUTCDay()+6)%7));
    switch (name) {
        case 'today': return {start:today, end:today};
        case 'tomorrow': return {start:shift(today,1), end:shift(today,1)};
        case 'remaining': return {start:today,end:shift(monday,6)};
        case 'weekend': return {start:shift(monday,5),end:shift(monday,6)};
        case 'next': return {start:shift(monday,7),end:shift(monday,13)};
        default: return {start:monday, end:shift(monday,6)};
    }
}
export function fromQuery(start:string|null, end:string|null, fallback:string) {
    return start && end && duration({start,end}) ? {start,end} : preset(fallback);
}

@Component({
    selector:'app-period', standalone:false, styleUrls:['./deals.css'],
    styles:[`
        :host { margin:.85rem 0; }
        .dates { display:grid; grid-template-columns:repeat(auto-fit,minmax(min(100%,9.25rem),1fr)); gap:.65rem; }
        label { display:grid; gap:.3rem; align-content:end; }
        select,input { width:100%; }
        small { margin-top:.5rem; }
        :host-context([data-theme=dark]) input { color-scheme:dark; }
    `],
    template:`
        <div class="dates">
            <label>{{ 'period.range'|translate }}
                <select [ngModel]="selected" (ngModelChange)="choose($event)" [disabled]="disabled">
                    @for (key of presets; track key) { <option [value]="key">{{ ('period.'+key)|translate }}</option> }
                </select>
            </label>
            <label>{{ 'period.start'|translate }}<input type="date" name="start" [ngModel]="value.start"
                [disabled]="disabled" (ngModelChange)="change('start',$event)"></label>
            <label>{{ 'period.end'|translate }}<input type="date" name="end" [ngModel]="value.end"
                [disabled]="disabled" (ngModelChange)="change('end',$event)"></label>
            @if (weekly) {
                <label>{{ 'period.override'|translate }}<input type="number" min="1" max="100000" name="override"
                    [disabled]="disabled" [placeholder]="('period.auto'|translate)" [ngModel]="value.budget"
                    (ngModelChange)="change('budget',$event)"></label>
            }
        </div>
        @if (!valid) { <small class="attention" role="alert">{{ 'period.invalid'|translate }}</small> }
        @else if (weekly) {
            <small>{{ 'period.budget'|translate }} · <b>{{ effective | number:'1.2-2':translate.currentLang }} DKK</b>
                @if (value.budget != null) { · {{ 'period.explicit'|translate }} }
                @else { · {{ weekly }} DKK × {{ count }} / 7 }
            </small>
        }
    `
})
export class PeriodComponent {
    constructor(public translate:TranslateService) {}
    @Input() value!:Period;
    @Input() weekly?:number;
    @Input() disabled = false;
    @Output() valueChange = new EventEmitter<Period>();
    readonly presets = ['today','tomorrow','remaining','weekend','week','next','custom'];
    private custom?:Period;
    get count() { return duration(this.value); }
    get valid() { return validPeriod(this.value); }
    get effective() { return periodBudget(this.weekly!,this.count,this.value.budget); }
    get selected() {
        if (this.custom === this.value) return 'custom';
        const today = dayInDenmark();
        return this.presets.find(key => {
            const p = preset(key,today);
            return p.start === this.value.start && p.end === this.value.end;
        }) ?? 'custom';
    }
    choose(name:string) {
        if (name === 'custom') { this.custom = this.value; return; }
        this.valueChange.emit({...preset(name),budget:this.value.budget});
    }
    change(key:keyof Period, input:string|number|null) {
        const updated = {...this.value,[key]:input};
        if (key !== 'budget' || this.custom === this.value) this.custom = updated;
        this.valueChange.emit(updated);
    }
}
