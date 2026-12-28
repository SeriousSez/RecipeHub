import { FeaturedEditorComponent } from '../collections/featured-editor.component';
import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';

import { AccountRoutingModule } from './account.routing';
import { SharedModule } from '../shared/modules/shared.module';
import { ProfileComponent } from './profile/profile.component';
import { RecipesComponent } from './recipes/recipes.component';
import { SettingsComponent } from './settings/settings.component';

@NgModule({
  declarations: [
    ProfileComponent,
    RecipesComponent,
    SettingsComponent
  ],
  imports: [
    FeaturedEditorComponent,
    CommonModule,
    FormsModule,
    ReactiveFormsModule,

    AccountRoutingModule,
    SharedModule
  ],
  bootstrap: []
})
export class AccountModule { }