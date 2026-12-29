import { firstValueFrom } from 'rxjs';
import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { configureComponentTest } from '../../testing/component-test';
import { Ingredient } from '../../recipe/models/ingredient.interface';
import { GroceryIngredientOffer as Offer } from '../models/grocery-offer-search.interface';
import { defaults, optimize, priceLine } from './basket';
import { locate, ShoppingLocation } from './shopping-location.service';
import { duration, preset, shift, validPeriod } from './period.component';
import { candidates, conflicts, example, periodBudget, planWeek } from './planner';

const item = (name = 'Chicken breast', amount = 750, amountType = 'Gram'): Ingredient =>
    ({ name, amount, amountType, description: '', created: '', image: null });
const offer = (overrides: Partial<Offer> = {}): Offer => ({
    ingredientName: 'Chicken breast', productName: 'Chicken breast 500 g', productId: 'chicken',
    offerId: 'a', chainName: 'A', storeName: 'Store', storeAddress: '', storeCity: '', distanceKm: 1,
    price: 40, currency: 'DKK', priceKind: 'regular', ...overrides
});
describe('Copenhagen planning periods', () => {
    it('uses inclusive date arithmetic across year and DST boundaries', () => {
        const today = '2026-12-29';
        expect(preset('remaining',today)).toEqual({start:today,end:'2027-01-03'});
        expect(preset('weekend',today)).toEqual({start:'2027-01-02',end:'2027-01-03'});
        expect(preset('tomorrow',today)).toEqual({start:'2026-12-30',end:'2026-12-30'});
        expect(preset('next',today)).toEqual({start:'2027-01-04',end:'2027-01-10'});
        expect(duration(preset('remaining','2027-01-03'))).toBe(1);
        expect(shift('2027-03-27',2)).toBe('2027-03-29');
        expect(duration({start:today,end:'2027-01-11'})).toBe(14);
        for (const end of ['','2026-12-28','2027-01-12','2026-12-32','2026-12-30T00:00:00Z'])
            expect(validPeriod({start:today,end})).toBeFalse();
    });
    it('only credits dated pantry lots through their last usable meal', () => {
        const t = {...example(),days:2,adults:2,distinct:1};
        const pool = candidates([],t,[]).filter(m => ['bananaOats','potatoBowl','fruitSkyr'].includes(m.title));
        const name = 'Frozen mixed vegetables';
        const lot = {id:'a',name,amount:0.5,amountType:'kg',expirationDate:'2027-01-02'};
        const stock = [lot,{...lot,id:'b'},{...lot,id:'c',amount:.1,expirationDate:null}];
        const p = planWeek(pool,t,{offers:[],stores:[],generatedAtUtc:'',unmatchedIngredients:[]},
            stock,defaults(),2,'2026-12-29',48,'2027-01-02')!;
        // Two meals × two adults × 150g on day one, plus 100g with no expiry.
        expect(p.strategies.convenient.pantry.find(x => x.name === name)?.amount).toBeCloseTo(700);
        expect(p.strategies.convenient.missing).toContain(name);
        expect(lot.amount).toBe(.5);
    });
    it('shows the closest alternative when nutrition and costs conflict', () => {
        const t = {...example(),days:2,budget:1,proteinMin:1000,proteinMax:1200};
        const pool = candidates([],t,['pork','fish']);
        const offers = [...new Set(pool.flatMap(m => m.items.map(i => i.name)))].map(name =>
            offer({ingredientName:name,price:10,packageSize:['Bananas','Apples','Eggs'].includes(name)?'6 stk':'1 kg'}));
        const plan = planWeek(pool,t,{offers,stores:[],generatedAtUtc:'',unmatchedIngredients:[]},[],defaults(),2)!;
        expect(plan.meetsTargets).toBeFalse();
        expect(conflicts(plan,t)).toEqual(['budget','nutrition']);
        expect(periodBudget(460,6)).toBe(394.29);
        expect(periodBudget(460,2,580)).toBe(580);
        expect(periodBudget(460,14)).toBe(920);
    });
});

describe('Nearby grocery basket', () => {
    it('avoids extra stops for 15 øre but allows explicit zero thresholds', () => {
        const ingredients = [item('A',500),item('B',500)];
        const offers = [offer({ingredientName:'A'}),offer({ingredientName:'B'}),
            offer({ingredientName:'B',chainName:'B',price:39.85})];
        const normal = optimize(ingredients,offers);
        expect(normal.convenient.stores.length).toBe(1);
        expect(normal.multi.visitSavings).toBe(.15);
        expect(normal.multi.withTravel).toBe(84.85);
        expect(optimize(ingredients,offers,[],{...defaults(),visitCost:0,minimumSavings:.2}).convenient.checkout).toBe(80);
        expect(optimize(ingredients,offers,[],{...defaults(),visitCost:0,minimumSavings:0}).convenient.checkout).toBe(79.85);
    });

    it('rounds checkout up and charges consumption by compatible weight', () => {
        expect(priceLine(item(), offer())).toEqual(jasmine.objectContaining({ packages: 2, checkout: 80, consumption: 60, remaining: 250 }));
        expect(priceLine(item('Chicken breast', .75, 'Kilogram'), offer())?.checkout).toBe(80);
        expect(priceLine(item('Chicken breast', 1, 'Liter'), offer())).toBeNull();
    });
    it('prices multipacks and multipurchase bundles separately', () => {
        expect(priceLine(item(), offer({ packageSize: '2 × 250 g', bundleQuantity: 3, price: 90 })))
            .toEqual(jasmine.objectContaining({ packages: 3, checkout: 90, consumption: 45, remaining: 750 }));
        expect(priceLine(item(), offer({ minimumQuantity: 4 }))?.checkout).toBe(160);
        expect(priceLine(item(), offer({ maximumQuantity: 1 }))).toBeNull();
        expect(priceLine(item(), offer({ packageSize: '400-500 g' }))).toBeNull();
        expect(priceLine(item(), offer({ packageSize: '250 g × 2' }))?.packages).toBe(2);
    });
    it('uses drained quantities only when available', () => {
        const beans = item('Canned chickpeas', 360);
        expect(priceLine(beans, offer({ packageSize: '400g' }))).toBeNull();
        expect(priceLine(item('Kikærter', 360), offer({ packageSize: '400g' }))).toBeNull();
        expect(priceLine(beans, offer({ packageSize: '400g', drainedSize: '240g' }))?.packages).toBe(2);
    });
    it('does not count expired, future, stale, uncertain or unpriced products', () => {
        for (const change of [{ validTo: '1999-01-01' }, { validFrom: '2999-01-01' }, { price: 0 },
            { priceStatus: 'stale' as const }, { lastSeen: '2999-01-01' }, { lastSeen: 'unknown' },
            { matchQuality: 'uncertain' as const }, { locationUnknown: true }])
            expect(priceLine(item(), offer(change))).toBeNull();
        expect(optimize([item()], []).multi.checkout).toBeNull();
    });
    it('checks both boundaries of a dated campaign and requires both dates', () => {
        const current = offer({ priceKind:'campaign', priceStatus:'verified', validFrom:'2026-12-27', validTo:'2026-12-31' });
        const check = (day: string, value = current) => priceLine(item(), value, defaults(), day);
        expect(check('2026-12-26')).toBeNull();
        expect(check('2026-12-27')?.checkout).toBe(80);
        expect(check('2026-12-31')?.checkout).toBe(80);
        expect(check('2027-01-01')).toBeNull();
        expect(check('2026-12-28', { ...current, validTo:undefined })).toBeNull();
    });
    it('does not mix currencies', () => {
        const result = optimize([item()], [offer(), offer({ currency: 'NOK' })]);
        expect(result.mixed).toBeTrue();
        expect(result.single.checkout).toBeNull();
    });
    it('honours membership and exclusions and prefers a selected chain on ties', () => {
        const member = offer({ membershipRequired: true });
        expect(priceLine(item(), member)).toBeNull();
        const options = { ...defaults(), memberships: ['A'], preferredChains: ['B'] };
        expect(priceLine(item(), member, options)?.checkout).toBe(80);
        expect(optimize([item()], [member, offer({chainName:'B'})], [], options).single.lines[0].offer.chainName).toBe('B');
        expect(priceLine(item(), member, { ...options, excludedChains: ['A'] })).toBeNull();
    });
    it('uses equivalent whole baskets for single, multi and limited visits', () => {
        const items = [item(), item('Oats'), item('Skyr')];
        const offers = items.flatMap((i, index) => [
            offer({ingredientName:i.name, chainName:'A', price:15}),
            offer({ingredientName:i.name, chainName:'BCD'[index], price:10})
        ]);
        const { single, convenient, multi } = optimize(items, offers);
        expect(single.checkout).toBe(90);
        expect(multi.checkout).toBe(60);
        expect(multi.savings).toBe(30);
        expect(convenient.stores.length).toBe(2);
        expect(convenient.checkout).toBe(80);
    });
    it('keeps unmatched ingredients and suppresses savings for partial estimates', () => {
        const b = optimize([item(), item('Oats')], [offer()]).multi;
        expect(b.checkout).toBe(80);
        expect(b.covered).toBe(1);
        expect(b.total).toBe(2);
        expect(b.missing).toEqual(['Oats']);
        expect(b.savings).toBeUndefined();
    });
    it('deducts unexpired compatible pantry lots once for shared ingredients without writing them', () => {
        const lot = { id: 'a', name: 'chicken breast', amount: .5, amountType: 'Kilogram', expirationDate: null };
        const b = optimize([item(), item('Chicken breast', 200)], [offer()], [lot, { ...lot, expirationDate: '2000-01-01' }]).multi;
        expect(b.checkout).toBe(40);
        expect(b.lines[0].needed).toBe(450);
        expect(lot.amount).toBe(.5);
    });
    it('scales a weekly preview and rejects a budget win if prices are missing or over budget', () => {
        const t = example();
        const pool = candidates([], t, ['pork', 'fish']);
        const prices = [...new Set(pool.flatMap(m => m.items.map(i => i.name)))].map(name =>
            offer({ ingredientName: name, price: 10, packageSize: ['Bananas', 'Apples', 'Eggs'].includes(name) ? '6 stk' : '1 kg' }));
        const run = (budget: number, offers: Offer[]) => planWeek(pool, { ...t, budget },
            { offers, stores: [], generatedAtUtc: '', unmatchedIngredients: [] }, [], defaults(), 2)!;
        const plan = run(460, prices);
        expect(plan.meetsTargets).toBeTrue();
        expect(plan.menu.every(d => d.meals.length === 4)).toBeTrue();
        expect(new Set(plan.menu.flatMap(d => d.meals.slice(1,3))).size).toBe(4);
        expect(plan.menu.every(d=>d.kcal>=1800 && d.kcal<=2000 && d.protein>=120 && d.protein<=140)).toBeTrue();
        expect(new Set(plan.menu.map(d=>d.meals.map(m=>m.title).join(','))).size).toBe(7);
        expect(plan.kcal).toBeGreaterThanOrEqual(1800);
        expect(plan.protein).toBeLessThanOrEqual(140);
        t.repeatBreakfast = true;
        const fixed = run(460,prices);
        expect(new Set(fixed.menu.map(d=>d.meals[0])).size).toBe(1);
        expect(new Set(fixed.menu.map(d=>d.meals[3])).size).toBeGreaterThan(1);
        t.repeatBreakfast = false;
        t.repeatSnack = true;
        const fixedSnack = run(460,prices);
        expect(new Set(fixedSnack.menu.map(d=>d.meals[3])).size).toBe(1);
        expect(new Set(fixedSnack.menu.map(d=>d.meals[0])).size).toBeGreaterThan(1);
        t.repeatSnack = false;
        expect(run(5, prices).meetsTargets).toBeFalse();
        expect(run(460, []).meetsTargets).toBeFalse();
        expect(candidates([],t,['kylling','æg']).flatMap(m => m.items)
            .some(i => ['Chicken breast','Eggs'].includes(i.name))).toBeFalse();
        expect(candidates([], t, ['chicken']).some(m => m.items.some(i => i.name === 'Chicken breast'))).toBeFalse();
    });
});

describe('Shopping location', () => {
    beforeEach(configureComponentTest);
    it('handles granted, denied and unavailable browser location', async () => {
        const yes = { getCurrentPosition: (f: any) => f({ coords: {latitude:55, longitude:10} }) } as Geolocation;
        const no = { getCurrentPosition: (_: any, f: any) => f({code:1}) } as Geolocation;
        expect((await firstValueFrom(locate(yes))).latitude).toBe(55);
        await expectAsync(firstValueFrom(locate(no))).toBeRejectedWithError('denied');
        await expectAsync(firstValueFrom(locate())).toBeRejectedWithError('unavailable');
    });
    it('selects a manual postcode, searches without GPS and restores a saved preference after override', () => {
        const locations = TestBed.inject(ShoppingLocation);
        const http = TestBed.inject(HttpTestingController);
        locations.saved = { label:'A', latitude:55, longitude:11, radiusKm:5, ...defaults() };
        locations.lookup('5000', 'DK').subscribe(r => locations.select(r[0]));
        http.expectOne(r => r.url.endsWith('grocery/locations')).flush([{label:'Odense',latitude:55.39,longitude:10.38}]);
        const gps = spyOn(locations,'detect');
        locations.search({ ingredientNames:['milk'] }).subscribe();
        const request = http.expectOne(r => r.url.endsWith('grocery/nearbyoffers'));
        expect(request.request.body.latitude).toBe(55.39);
        request.flush({ offers:[] });
        expect(gps).not.toHaveBeenCalled();
        locations.restore();
        expect(locations.place?.label).toBe('A');
        expect(locations.radiusKm).toBe(5);
    });
});
