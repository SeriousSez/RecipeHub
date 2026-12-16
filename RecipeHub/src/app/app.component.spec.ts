import { configureComponentTest } from 'src/app/testing/component-test';
import { TestBed } from '@angular/core/testing';
import { AppComponent } from './app.component';

describe('AppComponent', () => {
  beforeEach(configureComponentTest);

  it('should create the app', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it(`should have as title 'Recipe Hub'`, () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app.title).toEqual('Recipe Hub');
  });

  it('renders the current brand and navigation in the application shell', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement;
    expect(compiled.querySelector('app-header .brand-text').textContent.trim()).toBe('RecipeHub');
    expect(compiled.querySelector('main router-outlet')).toBeTruthy();
    expect(compiled.querySelector('.main-nav a').textContent.trim()).toBe('Recipes');
  });
});
