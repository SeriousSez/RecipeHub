import { fakeAsync, tick } from '@angular/core/testing';
import { of } from 'rxjs';
import { LanguageService } from 'src/app/shared/services/language.service';
import { OverviewComponent } from './overview.component';

describe('Recipe card translations', () => {
  let component: OverviewComponent;
  let getPage: jasmine.Spy;
  const original = { id: 'pizza', title: 'Hjemmelavet Pizza', language: 'Danish' };
  const english = { ...original, title: 'Homemade Pizza', language: 'English' };

  beforeEach(() => {
    getPage = jasmine.createSpy().and.returnValue(of({ items: [original] }));
    component = new OverviewComponent({ getRecipesPaged: getPage } as any, {} as any, {} as any, {} as any,
      {} as any, {} as any, {} as any, { currentLang: 'en' } as any, LanguageService.prototype, {} as any);
    spyOn(Storage.prototype, 'setItem');
  });

  afterEach(() => component.ngOnDestroy());

  it('updates a cold card once the worker saves its translation', fakeAsync(() => {
    component.getRecipes();
    expect(component.shownRecipes[0].title).toBe(original.title);
    getPage.and.returnValue(of({ items: [english] }));
    tick(5000);
    expect(component.shownRecipes[0].title).toBe(english.title);
    tick(60000);
    expect(getPage).toHaveBeenCalledTimes(2);
  }));

  it('bounds refreshes when a translation remains unavailable', fakeAsync(() => {
    component.getRecipes();
    tick(120000);
    expect(getPage).toHaveBeenCalledTimes(4);
    expect(component.shownRecipes[0].title).toBe(original.title);
  }));

  it('cancels the pending refresh on navigation', fakeAsync(() => {
    component.getRecipes();
    component.ngOnDestroy();
    tick(60000);
    expect(getPage).toHaveBeenCalledTimes(1);
  }));
});
