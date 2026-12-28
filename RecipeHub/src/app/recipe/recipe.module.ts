import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { SharedModule } from '../shared/modules/shared.module';

import { RecipeRoutingModule } from './recipe.routing';
import { OverviewComponent } from './overview/overview.component';
import { CreateComponent } from './create/create.component';
import { ImageCropperComponent } from 'ngx-image-cropper';
import { AngularEditorModule } from '@kolkov/angular-editor';
import { CKEditorModule } from 'ckeditor4-angular';
import { PrettyComponent } from './overview/pretty/pretty.component';
@NgModule({
  imports: [
    RecipeRoutingModule,
    CommonModule,
    FormsModule,
    ReactiveFormsModule,
    SharedModule,
    ImageCropperComponent,
    AngularEditorModule,
    CKEditorModule
  ],
  declarations: [
    OverviewComponent,
    PrettyComponent,
    CreateComponent,
  ],
  exports: [],
})

export class RecipeModule { } 