import { DatePipe } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslateService } from '@ngx-translate/core';
import { of, Subject, throwError } from 'rxjs';
import { LanguageService } from 'src/app/shared/services/language.service';
import { Recipe } from '../models/recipe.interface';
import { RecipeComponent } from './recipe.component';
import da from 'src/assets/i18n/da.json';
import en from 'src/assets/i18n/en.json';
import et from 'src/assets/i18n/et.json';
import tr from 'src/assets/i18n/tr.json';

describe('Recipe reader localization', () => {
  const source = {
    id: 'pizza', title: 'Hjemmelavet Pizza', creator: 'author', language: 'Danish',
    instructions: 'Hæld vandet i', portions: '2 pizzaer',
    ingredients: [{ name: 'Flour', amountType: 'Gram', amount: 500, description: '' }]
  } as Recipe;
  let component: RecipeComponent;
  let changes: Subject<{ lang: string }>;
  let pending: Map<string, Subject<Recipe>>;
  let translate: TranslateService;

  beforeEach(() => {
    pending = new Map();
    changes = new Subject();
    translate = {
      currentLang: 'en', onLangChange: changes,
      instant: (key: string) => key === 'recipe.units.TablespoonPlural' ? 'spsk.' : key
    } as unknown as TranslateService;
    const route = { snapshot: { params: { id: 'pizza' } } } as unknown as ActivatedRoute;
    const api = {
      getRecipeById: () => of(source), getEngagement: () => of({}),
      getRecipeTranslation: (_id: string, language: string) => {
        const response = new Subject<Recipe>();
        pending.set(language, response);
        return response;
      }
    };
    component = new RecipeComponent(route, new DatePipe('en'), {} as Router,
      { fromSlug: () => '', transformToSafeHtml: (text: string) => text } as any,
      api as any, { isInGroceries: () => false } as any, { getIngredientsLite: () => of([]) } as any,
      { authStatus$: of(false), isAuthenticated: () => false, getUserName: () => '' } as any,
      {} as any, {} as any, translate, LanguageService.prototype, {} as any, {} as any, {} as any);
    component.ngOnInit();
  });

  afterEach(() => component.ngOnDestroy());

  it('resolves an old colliding prefix by a unique slug and retries a failed detail without guessing', () => {
    const id = '08df64e7-2222-4444-8888-222222222222';
    const api = (component as any).recipeService;
    component.utilityService.toSlug = (title: string) => title.toLowerCase();
    component.recipeId = '08df64e7';
    component.title = 'skillet';
    api.getRecipeById = jasmine.createSpy().and.callFake((key: string) =>
      key === id ? of({ ...source, id, title: 'Skillet', language: 'English' }) : throwError(() => ({ status: 404 })));
    const other = { titles: ['Chilli', 'Skillet'], id: '08df64e7-1111' };
    api.getLegacyCandidates = () => of([other, { titles: ['Skillet'], id }]);
    component.getRecipe();
    expect(component.loadFailed).toBeTrue();
    expect(api.getRecipeById).not.toHaveBeenCalled();
    api.getLegacyCandidates = () => of([other, { titles: ['Skillet', 'Stegepande'], id }]);
    component.title = 'stegepande';
    component.getRecipe();
    expect(component.recipe.id).toBe(id);
    expect(component.loadFailed).toBeFalse();
  });

  it('requests English for Danish originals and ignores late responses when switching', () => {
    expect(pending.has('English')).toBeTrue();
    changes.next({ lang: 'et' });
    changes.next({ lang: 'tr' });
    pending.get('Turkish')!.next({ ...source, language: 'Turkish', title: 'Ev Yapımı Pizza' });
    pending.get('Estonian')!.next({ ...source, language: 'Estonian', title: 'Kodune pitsa' });
    expect(component.recipe.title).toBe('Ev Yapımı Pizza');
    expect(component.translationFallbackVisible).toBeFalse();
    component.startEditing();
    expect(component.recipe.title).toBe(source.title);
    expect(component.currentIngredients[0].name).toBe('Flour');
    changes.next({ lang: 'da' });
    expect(pending.has('Danish')).toBeFalse();
  });

  it('keeps canonical ingredient keys when displaying a source-language translation', () => {
    changes.next({ lang: 'da' });
    pending.get('Danish')!.next({ ...source, ingredients: [{ ...source.ingredients[0], displayName: 'Mel' }] });
    expect(component.currentIngredients[0].name).toBe('Flour');
    expect(component.currentIngredients[0].displayName).toBe('Mel');
    expect(component.getMeasurementAbbreviation('Tablespoon', 2)).toBe('spsk.');
    expect(component.formatPortions('2 pizzaer')).toBe('2 pizzaer');
  });

  it('shows the original with a notice on fallback or HTTP failure', () => {
    pending.get('English')!.next(source);
    expect(component.translationFallbackVisible).toBeTrue();
    changes.next({ lang: 'et' });
    pending.get('Estonian')!.error(new Error('offline'));
    expect(component.translationFallbackVisible).toBeTrue();
    expect(component.translationLoading).toBeFalse();
    expect(component.recipe.title).toBe(source.title);
  });

  it('formats dates and decimal amounts in the active locale', () => {
    Object.assign(translate, { currentLang: 'tr' });
    expect(component.displayDateOnly('2026-09-18T05:29:00')).toBe('18 Eylül 2026');
    expect(component.getScaledIngredientAmount(1.25)).toBe('1,25');
  });

  it('displays preparation notes without guessing at isolated abbreviations', () => {
    const ingredient = source.ingredients[0];
    expect(component.ingredientNote({ ...ingredient, description: 'Sift or substitute rye flour' })).toBe('Sift or substitute rye flour');
    expect(component.ingredientNote({ ...ingredient, description: 'ss' })).toBe('');
    expect(component.ingredientNote({ ...ingredient, description: 'raw' })).toBe('raw');
  });

  it('uses the same tablespoon labels as the instructions and omits only duplicate notes', () => {
    const ingredient = { ...source.ingredients[0], amountType: 'To taste', amount: 0 };
    for (const [locale, catalog, tablespoon] of [
      ['da', da, 'spsk.'], ['en', en, 'tbsp'], ['tr', tr, 'yemek kaşığı'], ['et', et, 'sl']
    ] as const) {
      Object.assign(translate, {
        currentLang: locale,
        instant: (key: string) => key.split('.').reduce((value: any, part) => value?.[part], catalog) ?? key
      });
      expect(component.getMeasurementAbbreviation('Tablespoon', 2)).toBe(tablespoon);
      const description = catalog.pantry.units['To taste'];
      expect(component.ingredientNote({ ...ingredient, description })).toBe('');
      if (locale === 'da') expect(component.ingredientNote({ ...ingredient, description: 'Til smag' })).toBe('');
      const longer = description + ' (optional)';
      expect(component.ingredientNote({ ...ingredient, description: longer })).toBe(longer);
    }
  });
});
