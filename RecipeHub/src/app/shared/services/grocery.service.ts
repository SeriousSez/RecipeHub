import { Injectable } from '@angular/core';
import { ConfigService } from '../utils/config.service';

import { BaseService } from "./base.service";

//import * as _ from 'lodash';

// Add the RxJS Observable operators we need in this app.
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Recipe } from 'src/app/recipe/models/recipe.interface';
import { Ingredient } from 'src/app/recipe/models/ingredient.interface';
import { GroceryPlan } from '../models/grocery-plan.interface';
import { map } from 'rxjs/operators';
import { ingredientIdentity, normalizedName, scaledIngredients, ServingRequest } from '../utils/servings';
import { UserService } from './user.service';
import { GroceryList } from '../models/grocery-list.interface';
import { GroceryOfferSearchRequest, GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';

@Injectable({ providedIn: 'root' })
export class GroceryService extends BaseService {
    private readonly legacyOwnerKey = 'recipehub-grocery-legacy-owner';
    private owner = '';
    private revision: string | null = null;
    private migrated = false;
    public legacyAvailable = false;
    public storageError = false;
    public recipeList: Recipe[] = [];
    public ingredientList: Ingredient[] = [];
    private readonly baseUrl: string;

    private get httpOptions() {
        const token = localStorage.getItem('authToken');
        return token ? { headers: new HttpHeaders({ Authorization: 'Bearer ' + token }) } : {};
    }

    constructor(private http: HttpClient, configService: ConfigService, private userService: UserService) {
        super();
        this.baseUrl = configService.getApiURI();
        this.reload();
        userService.authStatus$?.subscribe(() => this.ensureOwner());
    }

    private get key() {
        return 'recipehub-grocery-v2:' + (this.owner || 'guest');
    }

    private currentOwner() {
        return this.userService.isAuthenticated?.() === false ? '' : this.userService.getUserId();
    }

    private ensureOwner() {
        if (this.owner !== this.currentOwner()) this.reload();
    }

    private parseItems(items: Ingredient[]): Ingredient[] {
        if (!Array.isArray(items) || items.some(item => !item?.name?.trim() || !Number.isFinite(item.amount) ||
            typeof item.amountType !== 'string')) throw new Error('Invalid grocery data');
        return items;
    }

    reload() {
        this.owner = this.currentOwner();
        this.recipeList = [];
        this.ingredientList = [];
        this.storageError = this.legacyAvailable = this.migrated = false;
        try {
            this.revision = localStorage.getItem(this.key);
            if (this.revision !== null) {
                const state = JSON.parse(this.revision);
                this.ingredientList = this.parseItems(state.ingredients);
                if (!Array.isArray(state.recipes)) throw new Error('Invalid grocery data');
                this.recipeList = state.recipes;
                this.migrated = !!state.migrated;
            }
            // Old lists have no owner. Never expose them to the next login automatically.
            const claim = localStorage.getItem(this.legacyOwnerKey);
            const legacy = localStorage.getItem('recipehub-grocery-ingredients');
            this.legacyAvailable = !!this.owner && !this.migrated && (!claim || claim === this.owner)
                && !!legacy && legacy !== '[]';
        } catch {
            this.storageError = true;
        }
    }

    claimLegacyList(): boolean {
        this.ensureOwner();
        if (!this.legacyAvailable || this.storageError) return false;
        try {
            const claim = localStorage.getItem(this.legacyOwnerKey);
            if (claim && claim !== this.owner) return false;
            const items = this.parseItems(JSON.parse(localStorage.getItem('recipehub-grocery-ingredients') ?? 'null'));
            const recipes = JSON.parse(localStorage.getItem('recipehub-grocery-recipes') ?? '[]');
            if (!Array.isArray(recipes)) throw new Error('Invalid grocery data');
            localStorage.setItem(this.legacyOwnerKey, this.owner);
            const additions = recipes.filter((recipe: Recipe) => !this.isInGroceries(recipe));
            return this.save([...this.ingredientList, ...items], [...this.recipeList, ...additions], true);
        } catch {
            this.storageError = true;
            return false;
        }
    }

    // One atomic browser write for ingredients, recipe references and the migration receipt.
    // Keep both the last readable snapshot and the legacy keys intact on failure.
    private save(ingredients: Ingredient[], recipes = this.recipeList, migrated = this.migrated): boolean {
        if (this.storageError || this.owner !== this.currentOwner()) return false;
        try {
            if (localStorage.getItem(this.key) !== this.revision) throw new Error('List changed in another tab');
            const state = JSON.stringify({
                ingredients: this.parseItems(ingredients).map(item => ({ ...item, image: null })),
                recipes: recipes.map(({ id, title, creator }) => ({ id, title, creator })),
                migrated
            });
            localStorage.setItem(this.key, state);
            this.revision = state;
            this.ingredientList = ingredients;
            this.recipeList = recipes;
            this.migrated = migrated;
            if (migrated) this.legacyAvailable = false;
            return true;
        } catch {
            this.storageError = true;
            return false;
        }
    }

    getGroceryLists(userId: string, recipe: Recipe) {
        return this.http.get<Ingredient[]>(this.baseUrl + `/grocery/getgrocerylists?userId=${userId}`, this.httpOptions)
            .pipe(map(groceryLists => {
                return groceryLists;
            }, (error: any) => console.log(error, "fails")
            ));
    }

    createPlan() {
        var model: GroceryPlan = {
            UserId: this.userService.getUserId(),
            Recipes: this.recipeList
        }

        return this.http.post<GroceryPlan>(this.baseUrl + "/grocery/createplan", model, this.httpOptions)
            .pipe(map(result => {
                return result;
            }, (error: any) => console.log(error, "fails")
            ));
    }

    createGroceryList() {
        var model: GroceryList = {
            UserId: this.userService.getUserId(),
            Ingredients: this.ingredientList
        }

        return this.http.post<GroceryList>(this.baseUrl + "/grocery/creategrocerylist", model, this.httpOptions)
            .pipe(map(result => {
                return result;
            }, (error: any) => console.log(error, "fails")
            ));
    }

    findNearbyOffers(model: GroceryOfferSearchRequest) {
        return this.http.post<GroceryOfferSearchResponse>(this.baseUrl + "/grocery/nearbyoffers", model, this.httpOptions);
    }

    saveCategoryFeedback(ingredientName: string, category: string, rating: 1 | -1) {
        return this.http.post(this.baseUrl + "/grocery/categoryfeedback", { ingredientName, category, rating }, this.httpOptions);
    }

    getRecipeList() {
        this.ensureOwner();
        return this.recipeList;
    }

    getIngredientList() {
        this.ensureOwner();
        return this.ingredientList;
    }

    private sameRecipe(left: Recipe, right: Recipe) {
        return left.id && right.id ? left.id === right.id : left.title === right.title && left.creator === right.creator;
    }

    isInGroceries(recipe: Recipe) {
        return this.getRecipeList().some(item => this.sameRecipe(item, recipe));
    }

    toggleRecipeToList(recipe: Recipe, servings?: number) {
        return this.isInGroceries(recipe) ? this.removeRecipeFromList(recipe) : this.addRecipeToList(recipe, servings);
    }

    addRecipes(recipes: Recipe[]) {
        const additions = recipes.filter(recipe => !this.isInGroceries(recipe));
        if (additions.some(recipe => !recipe.ingredients?.length)) return false;
        const items = additions.flatMap(recipe => scaledIngredients({ recipe }));
        return this.save([...this.ingredientList, ...items], [...this.recipeList, ...additions]);
    }

    addRecipeToList(recipe: Recipe, servings?: number) {
        if (this.isInGroceries(recipe)) return true;
        const items = scaledIngredients({ recipe, servings });
        return items.length > 0 && this.save([...this.ingredientList, ...items], [...this.recipeList, recipe]);
    }

    importWeek(week: string, requests: ServingRequest[]): boolean {
        this.ensureOwner();
        if (!requests.length || requests.some(request => !request.recipe?.ingredients?.length)) return false;
        const other = this.ingredientList.filter(item => item.sourceWeek !== week);
        const additions = requests.flatMap(scaledIngredients).map(item => ({ ...item, sourceWeek: week }));
        return this.save([...other, ...additions]);
    }

    addIngredientsToList(ingredients: Ingredient[]) {
        const items = [...this.getIngredientList()];
        for (const ingredient of ingredients) {
            const index = items.findIndex(item => !item.sourceWeek && !item.sourceRecipeId && !item.sourceRecipeTitle &&
                ingredientIdentity(item) === ingredientIdentity(ingredient) &&
                normalizedName(item.amountType) === normalizedName(ingredient.amountType));
            if (index < 0) items.push(ingredient);
            else items[index] = { ...items[index], amount: items[index].amount + ingredient.amount };
        }
        return this.save(items);
    }

    updateIngredientInList(ingredient: Ingredient, updated: Ingredient) {
        const items = this.getIngredientList().map(item => item === ingredient ? updated : item);
        return this.save(items) ? updated : ingredient;
    }

    addIngredientsFromRecipeToList(recipe: Recipe) {
        return this.save([...this.getIngredientList(), ...scaledIngredients({ recipe })]);
    }

    clearRecipeList() {
        this.ensureOwner();
        return this.save([], []);
    }

    removeRecipeFromList(recipe: Recipe) {
        const recipes = this.getRecipeList().filter(item => !this.sameRecipe(item, recipe));
        const items = this.ingredientList.filter(item => item.sourceWeek || !(item.sourceRecipeId && recipe.id
            ? item.sourceRecipeId === recipe.id
            : item.sourceRecipeTitle === recipe.title && item.sourceRecipeCreator === recipe.creator));
        return this.save(items, recipes);
    }

    removeIngredientFromList(ingredient: Ingredient) {
        const items = this.getIngredientList().filter(item => item !== ingredient);
        const recipes = this.recipeList.filter(recipe => items.some(item => !item.sourceWeek &&
            (item.sourceRecipeId ? item.sourceRecipeId === recipe.id : item.sourceRecipeTitle === recipe.title)));
        return this.save(items, recipes);
    }
}
