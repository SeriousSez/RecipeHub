import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { configureComponentTest } from '../testing/component-test';
import { RecipeSelectionModalComponent } from '../shared/recipe-selection-modal/recipe-selection-modal.component';
import { Recipe } from '../recipe/models/recipe.interface';
import { CollectionService, collectionSlug } from './collection.service';
import { WorkspaceComponent } from './workspace.component';
import en from '../../assets/i18n/en.json';
import da from '../../assets/i18n/da.json';

describe('Personal cookbooks', () => {
  beforeEach(configureComponentTest);

  it('has a Danish label for every English collection key', () => {
    expect(Object.keys(da.profile).sort()).toEqual(Object.keys(en.profile).sort());
    expect(Object.keys(da.books).sort()).toEqual(Object.keys(en.books).sort());
    expect(Object.values(da.books).every(value => value.trim().length > 0)).toBeTrue();
    expect(collectionSlug(' Æble, rødgrød & blåbær! ')).toBe('aeble-roedgroed-blaabaer');
  });

  it('adds multiple cards once and moves them without changing creator', () => {
    const editor = TestBed.createComponent(WorkspaceComponent).componentInstance;
    const one = { id: '1', title: 'Bread', creator: 'sam', hasPhoto: false };
    const two = { ...one, id: '2', creator: 'alex' };
    editor.toggle(one);
    editor.toggle(two);
    editor.add();
    editor.add();
    editor.move(1, 0);
    expect(editor.ordered).toEqual([two, one]);
    expect(editor.selected.size).toBe(0);
  });

  it('keeps planner objects, order and search while excluding unavailable IDs', () => {
    const modal = TestBed.createComponent(RecipeSelectionModalComponent).componentInstance;
    const first = { id: '1', title: 'Bread', portions: '4', calories: 320 } as Recipe;
    const second = { id: '2', title: 'Rolls', portions: '3' } as Recipe;
    modal.recipes = [first, second];
    spyOn(TestBed.inject(CollectionService), 'recipeIds').and.returnValue(of(['2', 'gone', '1']));
    modal.changeSource('book');
    expect(modal.filteredRecipes).toEqual([second, first]);
    modal.searchTerm = 'bread';
    expect(modal.filteredRecipes[0]).toBe(first);
    expect(modal.recipes).toEqual([first, second]);
  });
});
