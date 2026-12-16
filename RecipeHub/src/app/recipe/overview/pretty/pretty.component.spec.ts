import { configureComponentTest } from 'src/app/testing/component-test';
import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { Recipe } from '../../models/recipe.interface';

import { PrettyComponent } from './pretty.component';

describe('PrettyComponent', () => {
  let component: PrettyComponent;
  let fixture: ComponentFixture<PrettyComponent>;

  beforeEach(configureComponentTest);

  beforeEach(() => {
    fixture = TestBed.createComponent(PrettyComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  describe('card photos', () => {
    const url = location.origin + '/assets/images/food.png?v=7';
    const photo = () => fixture.nativeElement.querySelector('.recipe-hero img') as HTMLImageElement | null;
    const placeholder = () => fixture.nativeElement.querySelector('.recipe-hero svg');
    function render(src: string | null, title = 'Pizza') {
      fixture.componentRef.setInput('recipes', [{ id: 'abc', title, image: src === null ? null : { url: src } } as Recipe]);
      fixture.detectChanges();
    }

    it('keeps the lazy image hidden until loaded and reuses it when translation replaces the recipe', () => {
      render(url);
      const original = photo()!;
      expect(original.loading).toBe('lazy');
      expect(getComputedStyle(original).opacity).toBe('0');
      original.dispatchEvent(new Event('load'));
      fixture.detectChanges();
      expect(getComputedStyle(original).opacity).toBe('1');
      render(url, 'Pitsa');
      expect(photo()).toBe(original);
      expect(original.alt).toBe('Pitsa');
      expect(getComputedStyle(original).opacity).toBe('1');
    });

    it('retries the original URL only once even when translated recipes arrive', fakeAsync(() => {
      render(url);
      photo()!.dispatchEvent(new Event('error'));
      render(url, 'Pitsa');
      expect(photo()).toBeNull();
      expect(placeholder()).toBeNull();
      tick(750);
      fixture.detectChanges();
      expect(photo()!.src).toBe(url);
      photo()!.dispatchEvent(new Event('error'));
      render(url, 'Pizza');
      tick(60000);
      fixture.detectChanges();
      expect(photo()).toBeNull();
      expect(placeholder()).toBeTruthy();
    }));

    it('cancels a pending retry when the version changes or the card is removed', fakeAsync(() => {
      render(url);
      photo()!.dispatchEvent(new Event('error'));
      fixture.detectChanges();
      const replacement = url.replace('v=7', 'v=8');
      render(replacement);
      photo()!.dispatchEvent(new Event('load'));
      tick(1000);
      fixture.detectChanges();
      expect(photo()!.src).toBe(replacement);
      expect(getComputedStyle(photo()!).opacity).toBe('1');
      render(url);
      photo()!.dispatchEvent(new Event('error'));
      fixture.componentRef.setInput('recipes', []);
      fixture.detectChanges();
    }, { flush: false }));

    it('uses the fallback immediately for absent or invalid inline images', fakeAsync(() => {
      for (const src of [null, '  ']) {
        render(src);
        expect(photo()).toBeNull();
        expect(placeholder()).toBeTruthy();
      }
      render('data:image/png;base64,invalid!');
      photo()!.dispatchEvent(new Event('error'));
      fixture.detectChanges();
      expect(photo()).toBeNull();
      expect(placeholder()).toBeTruthy();
    }));
  });
});
