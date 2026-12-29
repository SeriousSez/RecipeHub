import { CreatorCreditComponent } from '../creator-credit.component';
import { VisibilityComponent } from '../../studio/visibility.component';
// include directives/components commonly used in features modules in this shared modules
// and import me into the feature module
// importing them individually results in: Type xxx is part of the declarations of 2 modules: ... Please consider moving to a higher module...
// https://github.com/angular/angular/issues/10646  

import { RouterModule } from '@angular/router';
import { SaveCollectionComponent } from '../../collections/save-collection.component';
import { CollectionShelfComponent } from '../../collections/collection-shelf.component';
import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';

import { Focus } from '../../directives/focus.directive';
import { SpinnerComponent } from '../../spinner/spinner.component';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { AlertComponent } from '../alert/alert.component';
import { RegistrationModal } from '../modals/registration/registration.modal';
import { ingredientModal } from '../modals/ingredient/ingredient.modal';
import { ImageCropperComponent } from 'ngx-image-cropper';
import { ListOverlay } from '../overlays/list-overlay/list.overlay';
import { TranslateModule } from '@ngx-translate/core';
import { ConfirmationComponent } from '../confirmation/confirmation.component';
import { TaxonomySelectComponent } from '../../recipe/taxonomy-select/taxonomy-select.component';
import { FoodPlanModalComponent } from '../../food-plan/food-plan-modal/food-plan-modal.component';
import { DatePickerComponent } from '../date-picker/date-picker.component';
import { RecipeSelectionModalComponent } from '../recipe-selection-modal/recipe-selection-modal.component';
import { RecipeImageComponent } from '../recipe-image/recipe-image.component';
import { LocationComponent } from '../deals/location.component';
import { PeriodComponent } from '../deals/period.component';
import { BasketComponent } from '../deals/basket.component';


@NgModule({
  declarations: [
    SaveCollectionComponent,
    CollectionShelfComponent,
    LocationComponent,
    BasketComponent,
    PeriodComponent,
    Focus,
    SpinnerComponent,
    AlertComponent,
    RegistrationModal,
    ingredientModal,
    ListOverlay,
    ConfirmationComponent,
    TaxonomySelectComponent,
    FoodPlanModalComponent,
    DatePickerComponent,
    RecipeSelectionModalComponent,
    RecipeImageComponent
  ],
  imports: [
    CreatorCreditComponent,
    VisibilityComponent,
    RouterModule,
    CommonModule,
    FormsModule,
    ReactiveFormsModule,
    ImageCropperComponent,
    TranslateModule
  ],
  exports: [
    SaveCollectionComponent,
    CreatorCreditComponent,
    VisibilityComponent,
    CollectionShelfComponent,
    LocationComponent,
    BasketComponent,
    PeriodComponent,
    Focus,
    SpinnerComponent,
    AlertComponent,
    RegistrationModal,
    ingredientModal,
    ListOverlay,
    ConfirmationComponent,
    TaxonomySelectComponent,
    FoodPlanModalComponent,
    DatePickerComponent,
    RecipeSelectionModalComponent,
    RecipeImageComponent,
    ImageCropperComponent,
    TranslateModule
  ],
  providers: []
})

export class SharedModule { }
