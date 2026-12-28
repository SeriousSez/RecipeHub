import { configureComponentTest } from 'src/app/testing/component-test';
import { HttpTestingController } from '@angular/common/http/testing';
import { TranslateService } from '@ngx-translate/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { optimize, priceState } from '../../shared/deals/basket';
import { GroceryIngredientOffer as Offer } from '../../shared/models/grocery-offer-search.interface';
import { GroceryComponent } from './grocery.component';

describe('GroceryComponent', () => {
  let component: GroceryComponent;
  let fixture: ComponentFixture<GroceryComponent>;

  beforeEach(configureComponentTest);

  beforeEach(() => {
    // The guest snapshot can survive a previous spec in the same Karma browser.
    localStorage.removeItem('recipehub-grocery-v2:guest');
    fixture = TestBed.createComponent(GroceryComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => localStorage.removeItem('recipehub-grocery-v2:guest'));

  it('keeps saved groceries visible through English and Danish selector and translation failures', () => {
    const http = TestBed.inject(HttpTestingController);
    component.groceryService.addIngredientsToList([{ name: 'Eggs', amount: 3, amountType: 'Piece', image: null, created: '2026-12-28', description: '' }]);
    component.getIngredients(false);
    const get = (path: string) => http.expectOne(req => req.url.includes(path));
    get('getalllite?language=English').flush([]);
    get('getallwithingredients?language=English').flush([{ id: 'a', title: 'Skillet' }]);
    expect(component.recipes.length).toBe(1);
    TestBed.inject(TranslateService).use('da');
    get('getalllite?language=Danish').flush({}, { status: 500, statusText: 'Error' });
    get('getallwithingredients?language=Danish').flush({}, { status: 500, statusText: 'Error' });
    fixture.changeDetectorRef.markForCheck();
    fixture.detectChanges();
    expect(component.labelsFailed).toBeTrue();
    expect(component.recipesFailed).toBeTrue();
    expect(fixture.nativeElement.querySelector('.grocery-empty-state')).toBeNull();
    expect(fixture.nativeElement.querySelector('.grocery-table').textContent).toContain('Eggs');
    component.loadRecipes();
    component.loadIngredientTranslations();
    get('getallwithingredients?language=Danish').flush([{ id: 'a', title: 'Pande' }]);
    get('getalllite?language=Danish').flush([{ name: 'Eggs', displayName: 'Æg' }]);
    expect(component.recipes[0].title).toBe('Pande');
    expect(component.getIngredientDisplayName(component.ingredients[0])).toBe('Æg');
    expect(component.ingredients[0].amount).toBe(3);
  });

  it('returns no estimate before a search has run', () => {
    component.calculate();
    expect(component.strategies).toBeUndefined();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});

// FIX1 cost scenarios now use package checkout and dated evidence.
describe('GroceryComponent cost estimate', () => {
  const items = ['milk','flour'].map(name=>({name,amount:500,amountType:'Gram',created:'',image:null,description:''}));
  const milk = {ingredientName:'milk',price:12,productName:'Milk',packageSize:'500 g',chainName:'A',
    currency:'DKK',priceKind:'regular',productId:'milk'} as Offer;
  const flour = {...milk,ingredientName:'flour',productId:'flour',price:20};
  it('returns no estimate when the search found no offers', () => {
    expect(optimize(items,[]).convenient.checkout).toBeNull();
  });
  it('sums one offer per ingredient in a single currency', () => {
    const b = optimize(items,[milk,{...milk,price:14},flour]).single;
    expect([b.checkout,b.covered,b.total,b.currency]).toEqual([32,2,2,'DKK']);
  });
  it('picks the cheapest offer per ingredient for budget shopping', () => {
    expect(optimize(items,[milk,{...milk,price:9},flour]).multi.checkout).toBe(29);
  });
  it('suppresses the estimate when offers use mixed currencies', () => {
    const result = optimize(items,[milk,{...flour,currency:'NOK'}]);
    expect(result.mixed).toBeTrue();
    expect(result.single.checkout).toBeNull();
  });
  it('reports partial coverage when ingredients are unmatched', () => {
    expect(optimize(items,[milk]).multi.missing).toEqual(['flour']);
  });
  it('calculates savings from original prices', () => {
    const current = {...milk,price:8,originalPrice:12,priceKind:'campaign' as const,
      priceStatus:'verified' as const, validFrom:'2026-12-27', validTo:'2026-12-31'};
    const b = optimize(items,[current,flour],[],undefined,2,'2026-12-28').multi;
    expect(b.checkout).toBe(28);
    expect(b.campaignSavings).toBe(4);
  });
  it('flags estimates that rely on old prices', () => {
    const old = {...milk,lastSeen:'2000-01-01'};
    expect(priceState(old)).toBe('stale');
    expect(optimize(items,[old]).multi.checkout).toBeNull();
  });
});
