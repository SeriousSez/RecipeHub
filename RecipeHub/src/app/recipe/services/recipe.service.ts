import { Injectable } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';

import { ConfigService } from '../../shared/utils/config.service';

import { BaseService } from '../../shared/services/base.service';

import { Observable } from 'rxjs';
import { map, timeout } from 'rxjs/operators';
import { Recipe } from '../models/recipe.interface';
import { RecipeCreation } from 'src/app/shared/models/recipe.creation.interface';
import { Ingredient } from '../models/ingredient.interface';
import { ingredientModal } from 'src/app/shared/modals/ingredient/ingredient.modal';
import { RecipeUpdate } from '../models/recipe-update.interface';
import { RecipePagedQuery, RecipePagedResult } from '../models/recipe-paged.interface';
import { NutritionEstimate, NutritionEstimateIngredient } from '../models/nutrition-estimate.interface';
import { RecipeEngagement } from '../models/recipe-engagement.interface';
import { GeneratedRecipe, RecipeGenerationRequest } from '../models/recipe-generation.interface';

@Injectable()

export class RecipeService extends BaseService {

  baseUrl: string = '';
  private get httpOptions() {
    const authToken = localStorage.getItem('authToken');
    return authToken
      ? { headers: new HttpHeaders({ 'Authorization': `Bearer ${authToken}` }) }
      : {};
  }

  constructor(private http: HttpClient, private configService: ConfigService) {
    super();
    this.baseUrl = configService.getApiURI();
  }

  getRecipe(title: string, creator: string): Observable<Recipe> {
    return this.http.get<Recipe>(this.baseUrl + `/recipe/get?title=${encodeURIComponent(title)}&creator=${encodeURIComponent(creator)}`, this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  getLegacyCandidates(prefix: string): Observable<{ id: string; titles: string[] }[]> {
    return this.http.get<{ id: string; titles: string[] }[]>(this.baseUrl + '/recipe/legacy/' + encodeURIComponent(prefix), this.httpOptions);
  }

  getRecipeById(id: string): Observable<Recipe> {
    return this.http.get<Recipe>(this.baseUrl + `/recipe/getbyid/${encodeURIComponent(id)}`, this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  getRecipeTranslation(id: string, language: string): Observable<Recipe> {
    return this.http.get<Recipe>(this.baseUrl + `/recipe/getbyid/${encodeURIComponent(id)}/translation?language=${encodeURIComponent(language)}`, this.httpOptions);
  }

  getEngagement(recipeId: string): Observable<RecipeEngagement> {
    return this.http.get<RecipeEngagement>(this.baseUrl + `/recipe/engagement/${encodeURIComponent(recipeId)}`, this.httpOptions);
  }

  getRecommendations(limit: number = 3, language: string = 'English'): Observable<Recipe[]> {
    return this.http.get<Recipe[]>(this.baseUrl + `/recipe/recommendations?limit=${limit}&language=${encodeURIComponent(language)}`, this.httpOptions);
  }

  saveEngagement(recipeId: string, rating: number | null): Observable<RecipeEngagement> {
    return this.http.post<RecipeEngagement>(this.baseUrl + '/recipe/engagement', { recipeId, rating }, this.httpOptions);
  }

  getRecipes(): Observable<Recipe[]> {
    return this.http.get<Recipe[]>(this.baseUrl + "/recipe/getall", this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  getRecipesWithIngredients(language: string = 'English'): Observable<Recipe[]> {
    return this.http.get<Recipe[]>(this.baseUrl + "/recipe/getallwithingredients?language=" + encodeURIComponent(language), this.httpOptions)
      .pipe(timeout(20000), map(recipes => {
        if (!Array.isArray(recipes)) throw new Error('Invalid recipe collection');
        return recipes.filter(recipe => recipe?.id && recipe.title?.trim());
      }));
  }

  getRecipesPaged(query: RecipePagedQuery): Observable<RecipePagedResult> {
    const params = new URLSearchParams();
    params.set('page', String(query.page));
    params.set('pageSize', String(query.pageSize));
    if (query.search) params.set('search', query.search);
    if (query.category) params.set('category', query.category);
    if (query.tag) params.set('tag', query.tag);
    if (query.sortBy) params.set('sortBy', query.sortBy);
    if (query.ascending !== undefined) params.set('ascending', String(query.ascending));
    if (query.creator) params.set('creator', query.creator);
    if (query.favoriteIds) params.set('favoriteIds', query.favoriteIds);
    if (query.language) params.set('language', query.language);
    if (query.canBeFrozen !== undefined) params.set('canBeFrozen', String(query.canBeFrozen));

    return this.http.get<RecipePagedResult>(this.baseUrl + `/recipe/paged?${params.toString()}`, this.httpOptions)
      .pipe(timeout(20000));
  }

  getRecipesByCreator(creator: string): Observable<Recipe[]> {
    return this.http.get<Recipe[]>(this.baseUrl + "/recipe/getallbycreator?creator=" + creator, this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  create(recipe: RecipeCreation): Observable<Recipe> {
    return this.http.post<Recipe>(this.baseUrl + "/recipe/create", recipe, this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  estimateNutrition(ingredients: NutritionEstimateIngredient[], portions: number, instructions: string): Observable<NutritionEstimate> {
    return this.http.post<NutritionEstimate>(this.baseUrl + "/recipe/estimate-nutrition", { ingredients, portions, instructions }, this.httpOptions);
  }

  generateRecipe(request: RecipeGenerationRequest): Observable<GeneratedRecipe> {
    return this.http.post<GeneratedRecipe>(this.baseUrl + "/recipe/generate", request, this.httpOptions);
  }

  addIngredients(recipe: Recipe, ingredients: Ingredient[]): Observable<Ingredient[]> {
    return this.http.post<Ingredient[]>(this.baseUrl + `/recipe/addingredients?title=${recipe.title}&creator=${recipe.creator}`, ingredients, this.httpOptions)
      .pipe(map(ingredients => {
        return ingredients;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  update(recipe: RecipeUpdate): Observable<Recipe> {
    return this.http.post<Recipe>(this.baseUrl + "/recipe/update", recipe, this.httpOptions)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  deleteRecipes(recipes: string[]): Observable<Recipe[]> {
    return this.http.post<Recipe[]>(this.baseUrl + "/recipe/delete", recipes, this.httpOptions)
      .pipe(map(recipes => {
        return recipes;
      }, (error: any) => console.log(error, "fails")
      ));
  }

  deleteRecipeIngredient(ingredients: Ingredient[]): Observable<Ingredient[]> {
    return this.http.post<Ingredient[]>(this.baseUrl + "/recipe/deleterecipeingredient", ingredients, this.httpOptions)
      .pipe(map(ingredients => {
        return ingredients;
      }, (error: any) => console.log(error, "fails")
      ));
  }
}