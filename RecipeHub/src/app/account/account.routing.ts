import { NgModule } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';
import { RecipesComponent } from './recipes/recipes.component';
import { SettingsComponent } from './settings/settings.component';

const routes: Routes = ([
  { path: 'profile', pathMatch: 'full', redirectTo: '/studio' },
  { path: 'recipes', component: RecipesComponent },
  { path: 'settings', component: SettingsComponent }
]);

@NgModule({
  imports: [RouterModule.forChild(routes)],
  exports: [RouterModule]
})
export class AccountRoutingModule { }
