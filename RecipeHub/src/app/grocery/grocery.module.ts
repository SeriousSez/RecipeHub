import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';

import { GroceryRoutingModule } from './grocery.routing';
import { SharedModule } from '../shared/modules/shared.module';
import { GroceryComponent } from './grocery/grocery.component';
import { PlannerComponent } from '../shared/deals/planner.component';
import { ProviderStatusComponent } from '../shared/deals/provider-status.component';
@NgModule({
  declarations: [
    GroceryComponent,
    PlannerComponent
  ],
  imports: [
    ProviderStatusComponent,
    CommonModule,
    FormsModule,
    ReactiveFormsModule,

    GroceryRoutingModule,
    SharedModule
  ],
  bootstrap: []
})
export class GroceryModule { }
