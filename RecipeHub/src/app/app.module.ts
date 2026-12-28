import { SitePageComponent } from './studio/site-page.component';
import { DatePipe } from '@angular/common';
import { RecipeComponent } from './recipe/recipe/recipe.component';
import { RecipeGeneratePreviewComponent } from './recipe/generate-preview/recipe-generate-preview.component';
import { RecipeService } from './recipe/services/recipe.service';
import { IngredientService } from './recipe/services/ingredient.service';
import { AuthGuard } from './shared/guards/auth.guard';
import { SafeService } from './shared/utils/safe.service';
import { FavoriteService } from './shared/services/favorite.service';
import { UtilityService } from './shared/utils/utility.service';
import { sessionInterceptor } from './shared/services/session.interceptor';
import { NgModule } from '@angular/core';
import { BrowserModule } from '@angular/platform-browser';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { AppRoutingModule } from './app-routing.module';
import { HttpClient, provideHttpClient, withInterceptors, withInterceptorsFromDi } from '@angular/common/http';

import { AppComponent } from './app.component';
import { HomeComponent } from './home/home.component';
import { HeaderComponent } from './header/header.component';
import { ConfigService } from './shared/utils/config.service';
import { UserService } from './shared/services/user.service';
import { SharedModule } from './shared/modules/shared.module';
import { LoginComponent } from './login/login.component';
import { RecipeHubComponent } from './svgs/recipe-hub.component';
import { RegistrationComponent } from './registration/registration.component';
import { AngularEditorModule } from '@kolkov/angular-editor';
import { MobileHeaderComponent } from './header/mobile-header/mobile-header.component';
import { FooterComponent } from './footer/footer.component';
import { MobileFooterComponent } from './footer/mobile-footer/mobile-footer.component';
import { JwtHelperService } from '@auth0/angular-jwt';
import { FridgesComponent } from './fridges/fridges.component';
import { ForgotPasswordComponent } from './forgot-password/forgot-password.component';
import { ResetPasswordComponent } from './reset-password/reset-password.component';
import { ConfirmEmailComponent } from './confirm-email/confirm-email.component';
import { FridgeService } from './fridges/fridge.service';
import { PantryComponent } from './pantry/pantry.component';
import { PublicProfileComponent } from './public-profile/public-profile.component';
import { TranslateModule } from '@ngx-translate/core';
import { provideTranslateHttpLoader } from '@ngx-translate/http-loader';
import { FoodPlanComponent } from './food-plan/food-plan.component';
import { FoodPlanService } from './food-plan/food-plan.service';
import { GuideComponent } from './guide/guide.component';

@NgModule({
  declarations: [
    AppComponent,
    RecipeComponent,
    RecipeGeneratePreviewComponent,
    HomeComponent,
    HeaderComponent,
    MobileHeaderComponent,
    RegistrationComponent,
    LoginComponent,
    RecipeHubComponent,
    FooterComponent,
    MobileFooterComponent,
    FridgesComponent,
    ForgotPasswordComponent,
    ResetPasswordComponent,
    ConfirmEmailComponent,
    PantryComponent,
    PublicProfileComponent,
    FoodPlanComponent,
    GuideComponent
  ],
  bootstrap: [AppComponent], imports: [BrowserModule, SitePageComponent,
    FormsModule,
    ReactiveFormsModule,
    AppRoutingModule,
    SharedModule,
    AngularEditorModule,
    TranslateModule.forRoot({
      fallbackLang: 'en'
    })], providers: [
    AuthGuard, RecipeService, IngredientService, DatePipe, SafeService, FavoriteService, UtilityService,
    { provide: JwtHelperService, useFactory: () => new JwtHelperService() }, HttpClient, ConfigService, UserService, FridgeService, FoodPlanService, provideHttpClient(withInterceptors([sessionInterceptor]), withInterceptorsFromDi()), provideTranslateHttpLoader({ prefix: './assets/i18n/', suffix: '.json' })]
})
export class AppModule { }
