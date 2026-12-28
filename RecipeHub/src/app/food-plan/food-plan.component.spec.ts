import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { TranslateService } from '@ngx-translate/core';
import { of } from 'rxjs';
import { configureComponentTest } from '../testing/component-test';
import { GroceryService } from '../shared/services/grocery.service';
import { GroceryCostEstimatorService } from '../shared/services/grocery-cost-estimator.service';
import { ShoppingLocation } from '../shared/deals/shopping-location.service';
import { defaults } from '../shared/deals/basket';
import { LanguageService } from '../shared/services/language.service';
import { UserService } from '../shared/services/user.service';
import { FoodPlanComponent } from './food-plan.component';
import { FoodPlanEntry } from './food-plan-entry.interface';
import { Recipe } from '../recipe/models/recipe.interface';
import { Ingredient } from '../recipe/models/ingredient.interface';
import { consolidate, scaledIngredients } from '../shared/utils/servings';

const ingredient = (name: string, amount: number, amountType = 'Gram'): Ingredient =>
    ({ id: name, name, amount, amountType, description: '', created: '2026-12-28', image: null });
const recipe = (id: string, ingredients: Ingredient[], portions = '4') =>
    ({ id, title: id, ingredients, portions, calories: 450, proteinGrams: 30, language: 'English' } as Recipe);
const bowls = recipe('Bowls', [
    ingredient('Chicken breast', 500), ingredient('Dry bulgur', 240),
    ingredient('Canned chickpeas', 240), ingredient('Frozen mixed vegetables', 400)
]);
const skillet = recipe('Skillet', [
    ingredient('Potatoes', 1000), ingredient('Eggs', 8, 'Piece'),
    ingredient('Cottage cheese', 600), ingredient('Frozen chopped spinach', 300)
]);
const chilli = recipe('Chilli', [
    ingredient('Lean minced beef', 400), ingredient('Kidney beans', 480),
    ingredient('Chopped tomatoes', 800), ingredient('Brown rice', 240)
]);
const entry = (recipe: Recipe, date: string, servings = 1) => ({
    id: recipe.id + date, userId: 'first', recipeId: recipe.id, recipe, occurrenceDate: date, servings
} as FoodPlanEntry);

describe('Weekly grocery calculations', () => {
    let owner: string;
    let service: GroceryService;
    const create = () => new GroceryService({} as any, { getApiURI: () => '' } as any, { getUserId: () => owner } as any);

    beforeEach(() => {
        localStorage.clear();
        owner = 'first';
        service = create();
    });
    afterEach(() => localStorage.clear());

    for (const [servings, expected] of [[1, 125], [2, 250], [3, 375], [4, 500], [6, 750]]) {
        it(`scales 500 g to ${expected} g for ${servings} servings`, () => {
            expect(scaledIngredients({ recipe: bowls, servings })[0].amount).toBe(expected);
            expect(bowls.ingredients[0].amount).toBe(500);
        });
    }

    it('replays the 14 servings across the year boundary, reprices the same amounts and preserves manual items', () => {
        const estimates = new GroceryCostEstimatorService({ options: defaults() } as ShoppingLocation);
        const estimate = spyOn(estimates, 'estimateRecipes').and.returnValue(of(null));
        const component = new FoodPlanComponent({} as any, {} as any, { getUserId: () => owner } as any,
            service, {} as any, {} as any, {} as any, {} as any, estimates);
        component.loading = false;
        component.recipes = [bowls, skillet, chilli];
        (component as any).weekStart = new Date(2026, 11, 28);
        for (const date of ['2026-12-28', '2026-12-29', '2026-12-30', '2026-12-31', '2027-01-01', '2027-01-02']) {
            component.entries.push(entry(bowls, date), entry(skillet, date));
        }
        component.entries.push(entry(chilli, '2027-01-03'), { ...entry(chilli, '2027-01-03'), id: 'sunday-dinner' });
        service.addIngredientsToList([ingredient('Breakfast oats', 20.25)]);
        component.addWeekToGroceries();
        component.addWeekToGroceries();
        const saved = create().getIngredientList();
        expect(Object.fromEntries(saved.map(item => [item.name, item.amount]))).toEqual({
            'Chicken breast': 750, 'Dry bulgur': 360, 'Canned chickpeas': 360, 'Frozen mixed vegetables': 600,
            'Potatoes': 1500, 'Eggs': 12, 'Cottage cheese': 900, 'Frozen chopped spinach': 450,
            'Lean minced beef': 200, 'Kidney beans': 240, 'Chopped tomatoes': 400, 'Brown rice': 120,
            'Breakfast oats': 20.25
        });
        expect(saved.length).toBe(13);
        expect(saved.filter(item => item.sourceWeek === '2026-12-28').length).toBe(12);
        expect(component.weekNutritionTotals.calories).toBe(450 * 14);
        expect(component.weekNutritionTotals.proteinGrams).toBe(30 * 14);
        component.checkWeekPrices();
        const requests = estimate.calls.mostRecent().args[0];
        expect(requests.map(r => r.servings)).toEqual([6, 6, 2]);
        const amounts = consolidate(requests.flatMap(scaledIngredients));
        const price = estimates.toEstimate({ offers: [
            { ingredientName: 'Chicken breast', price: 40, productName: 'Chicken 0,5 kg', currency: 'DKK' },
            { ingredientName: 'Eggs', price: 20, productName: 'Eggs 10 stk.', currency: 'DKK' },
            { ingredientName: 'Potatoes', price: 10, productName: 'Potatoes', currency: 'DKK' },
            { ingredientName: 'Brown rice', price: 2, productName: 'Rice 1 L', currency: 'DKK' }
        ] } as any, amounts);
        expect(price?.total).toBe(84);
        expect(price?.checkout).toBe(120);
        expect(price?.missing).toContain('Potatoes');
        expect(price?.estimates).toBe(2);
        expect(price?.coveredCount).toBe(2);
        expect(price?.totalCount).toBe(12);
    });

    it('refuses to import meals left open under an earlier login', () => {
        const component = new FoodPlanComponent({} as any, {} as any, { getUserId: () => owner } as any,
            service, {} as any, {} as any, {} as any, {} as any, new GroceryCostEstimatorService({ options: defaults() } as ShoppingLocation));
        component.loading = false;
        component.recipes = [bowls];
        component.entries = [entry(bowls, '2026-12-28')];
        owner = 'other';
        component.addWeekToGroceries();
        expect(component.groceryFeedbackType).toBe('danger');
        expect(service.getIngredientList()).toEqual([]);
    });

    it('replaces only the selected week and keeps direct, manual and recurring contributions separate', () => {
        service.importWeek('2026-12-28', [{ recipe: bowls, servings: 3 }]);
        service.importWeek('2027-01-04', [{ recipe: bowls, servings: 2 }]);
        service.addRecipeToList(bowls, 1);
        service.addRecipeToList({ ...bowls, title: 'Skål' }, 1);
        service.importWeek('2026-12-28', [{ recipe: bowls, servings: 1 }]);
        service.addIngredientsToList([ingredient('Chicken breast', 12.5)]);
        expect(consolidate(service.getIngredientList())[0].amount).toBe(512.5);
        service.removeRecipeFromList(bowls);
        expect(consolidate(service.getIngredientList())[0].amount).toBe(387.5);
        expect(service.importWeek('2026-12-28', [{ recipe: recipe('bad', []) }])).toBeFalse();
        expect(consolidate(create().getIngredientList())[0].amount).toBe(387.5);
    });

    it('uses stable identities, converts compatible measures and retains fractions and separate units', () => {
        const flour = ingredient('Flour', 0.25, 'Kilogram');
        const mel = { ...flour, name: 'Mel', displayName: 'Mel', amountType: 'Gram', amount: 125 };
        const items = consolidate([
            ...scaledIngredients({ recipe: recipe('A', [flour], '2'), servings: 1 }),
            ...scaledIngredients({ recipe: recipe('B', [mel], '3'), servings: 2 }),
            { ...flour, amountType: 'Liter' }, { ...mel, amountType: 'ml' },
            { ...mel, amountType: 'Piece' }, { ...mel, id: 'other' }
        ]);
        expect(items.map(i => i.amount)).toEqual([0.125 + 125 * (2 / 3) * .001, 0.375, 125, 125]);
        expect(items[0].sourceIngredients.length).toBe(2);
    });

    it('uses a single batch for missing, zero, invalid and ambiguous yields and one serving for invalid requests', () => {
        for (const portions of [undefined, '', '0', '-4', 'NaN', '3-4']) {
            expect(scaledIngredients({ recipe: { ...bowls, portions } as Recipe, servings: 2 })[0].amount).toBe(1000);
        }
        for (const servings of [NaN, -1, 0, Infinity]) expect(scaledIngredients({ recipe: bowls, servings })[0].amount).toBe(125);
        expect(scaledIngredients({ recipe: bowls })[0].amount).toBe(500);
        expect(scaledIngredients({ recipe: { ...bowls, portions: '2,5' }, servings: 1 })[0].amount).toBe(200);
    });

    it('isolates pending changes across login changes without attaching an unowned browser list', () => {
        const old = JSON.stringify(Array.from({ length: 31 }, (_, i) => ingredient('Manual ' + i, 0.25 + i)));
        localStorage.setItem('recipehub-grocery-ingredients', old);
        service.reload();
        expect(service.legacyAvailable).toBeTrue();
        expect(service.getIngredientList()).toEqual([]);
        service.addIngredientsToList([ingredient('Manual breakfast', 1)]);
        expect(create().getIngredientList().length).toBe(1);
        owner = 'other';
        expect(service.getIngredientList()).toEqual([]);
        expect(service.sync?.pending).toBe(0);
        service.importWeek('2026-12-28', [{ recipe: skillet, servings: 1 }]);
        owner = 'first';
        expect(service.getIngredientList().map(i => i.name)).toEqual(['Manual breakfast']);
        expect(localStorage.getItem('recipehub-grocery-ingredients')).toBe(old);
    });

    it('keeps the previous data on quota failures and refuses to overwrite an unreadable list', () => {
        service.addIngredientsToList([ingredient('Snack', 1)]);
        const write = spyOn(Storage.prototype, 'setItem').and.throwError('quota');
        expect(service.importWeek('w', [{ recipe: bowls }])).toBeFalse();
        expect(service.storageError).toBeTrue();
        expect(create().getIngredientList().length).toBe(1);
        write.and.callThrough();
        localStorage.setItem('recipehub-grocery-v3:first', '{');
        service.reload();
        expect(service.storageError).toBeTrue();
        expect(service.addRecipeToList(bowls)).toBeFalse();
        expect(localStorage.getItem('recipehub-grocery-v3:first')).toBe('{');
    });
});

describe('Food plan loading', () => {
    beforeEach(configureComponentTest);
    it('hides empty counts on failures, waits for retry, then switches the populated plan to Danish', fakeAsync(() => {
        const http = TestBed.inject(HttpTestingController);
        spyOn(TestBed.inject(UserService), 'getUserId').and.returnValue('current');
        const language = spyOn(TestBed.inject(LanguageService), 'getCurrentLanguage').and.returnValue('en');
        const fixture = TestBed.createComponent(FoodPlanComponent);
        const root = fixture.nativeElement as HTMLElement;
        const plan = () => http.expectOne(r => r.url.includes('/foodplan?'));
        const collection = (lang: string) => http.expectOne(r => r.url.includes('getallwithingredients?language=' + lang));
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
        expect(root.querySelector('.food-plan-status')).toBeTruthy();
        expect(root.querySelector('.food-plan-empty')).toBeNull();
        plan().flush({}, { status: 500, statusText: 'Error' });
        collection('English').flush([], { status: 500, statusText: 'Error' });
        fixture.changeDetectorRef.markForCheck();
        tick(60000);
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
        expect(root.querySelector('.food-plan-metrics strong')).toBeNull();
        expect(root.querySelector('.food-plan-week')).toBeNull();
        expect(root.querySelector('.alert-danger')?.textContent).toContain('Could not load');
        http.expectNone(r => /foodplan|getallwithingredients/.test(r.url));
        root.querySelector<HTMLButtonElement>('.alert-danger button')!.click();
        root.querySelector<HTMLButtonElement>('.alert-warning button')!.click();
        plan().flush([]);
        collection('English').flush([bowls]);
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
        expect(root.querySelectorAll('.food-plan-empty').length).toBe(7);
        fixture.componentInstance.loadEntries();
        const day = fixture.componentInstance.weekDays[0];
        const date = [day.getFullYear(), String(day.getMonth() + 1).padStart(2, '0'), String(day.getDate()).padStart(2, '0')].join('-');
        plan().flush([entry(bowls, date)]);
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
        expect(root.querySelector('.food-plan-entry')?.textContent).toContain('Bowls');
        language.and.returnValue('da');
        TestBed.inject(TranslateService).use('da');
        fixture.changeDetectorRef.markForCheck();
        tick();
        collection('Danish').flush([{ ...bowls, title: 'Skåle' }]);
        fixture.changeDetectorRef.markForCheck();
        fixture.detectChanges();
        expect(root.querySelector('.food-plan-entry')?.textContent).toContain('Skåle');
        fixture.destroy();
    }));
});
