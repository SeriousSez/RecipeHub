import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { TranslateLoader, TranslateService } from '@ngx-translate/core';
import { of } from 'rxjs';
import english from '../../assets/i18n/en.json';
import { AppModule } from '../app.module';
import { AccountModule } from '../account/account.module';
import { DashboardModule } from '../dashboard/dashboard.module';
import { GroceryModule } from '../grocery/grocery.module';
import { RecipeModule } from '../recipe/recipe.module';

// Use the same declarations, pipes, routing and service providers as the application.
// Keep requests in the test backend and supply the real catalog synchronously.
export async function configureComponentTest(): Promise<void> {
  await TestBed.configureTestingModule({
    // Direct fixture creation bypasses the router that loads these feature modules.
    imports: [AppModule, AccountModule, DashboardModule, GroceryModule, RecipeModule],
    providers: [
      provideHttpClientTesting(),
      { provide: TranslateLoader, useValue: { getTranslation: () => of(english) } }
    ],
    errorOnUnknownElements: true,
    errorOnUnknownProperties: true
  }).compileComponents();
  TestBed.inject(TranslateService).use('en');
}
