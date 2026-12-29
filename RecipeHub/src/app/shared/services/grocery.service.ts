import { Injectable } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Subject } from 'rxjs';
import { ConfigService } from '../utils/config.service';
import { Recipe } from 'src/app/recipe/models/recipe.interface';
import { Ingredient } from 'src/app/recipe/models/ingredient.interface';
import { scaledIngredients, ServingRequest } from '../utils/servings';
import { UserService } from './user.service';
import { GroceryOfferSearchRequest, GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';
import { Change, GrocerySync, line, validIngredient } from './grocery-sync';
import { LegacyGroceries } from './legacy-groceries';

@Injectable({ providedIn: 'root' })
export class GroceryService {
    private readonly guestKey = 'recipehub-grocery-v2:guest';
    private revision: string | null = null;
    private guestError = false;
    private owner = '';
    loginRequired = false;
    private readonly baseUrl: string;
    readonly changed = new Subject<void>();
    sync?: GrocerySync;
    legacy?: LegacyGroceries;
    recipeList: Recipe[] = [];
    private ingredientList: Ingredient[] = [];

    constructor(private http: HttpClient, configService: ConfigService, private userService: UserService) {
        this.baseUrl = configService.getApiURI();
        this.reload();
        let initial = true;
        userService.authStatus$?.subscribe(() => {
            if (!initial) this.reload();
            initial = false;
        });
    }

    listen() {
        window.addEventListener('focus', this.refresh);
        window.addEventListener('online', this.refresh);
        window.addEventListener('offline', this.refresh);
        window.addEventListener('storage', event => {
            if (event.key === this.sync?.key) this.reload();
        });
    }

    private currentOwner() {
        if (this.userService.groceryOwner) return this.userService.groceryOwner() ?? '';
        return this.userService.isAuthenticated?.() === false ? '' : this.userService.getUserId();
    }

    private ensureOwner() {
        if (this.owner !== this.currentOwner()) this.reload();
    }

    refresh = () => {
        this.ensureOwner();
        this.sync?.refresh();
    };

    get storageError() { return this.guestError || !!this.sync?.storageError; }
    get legacyAvailable() { return !!this.legacy?.sources.length; }
    get known() { return !this.loginRequired && (!this.sync || this.sync.known); }

    reload() {
        this.sync?.close();
        this.sync = this.legacy = undefined;
        this.owner = this.currentOwner();
        this.ingredientList = [];
        this.recipeList = [];
        this.guestError = false;
        this.loginRequired = this.userService.groceryOwner?.() === null;
        if (this.loginRequired) { this.changed.next(); return; }
        if (this.owner) {
            this.sync = new GrocerySync(this.owner, this.http, this.baseUrl + '/grocery/list', this.userService, () => this.publish());
            this.legacy = new LegacyGroceries(this.sync, this.userService.getEmail?.() || this.owner);
            this.publish();
            this.sync.refresh();
            return;
        }
        try {
            this.revision = localStorage.getItem(this.guestKey);
            if (this.revision) {
                const state = JSON.parse(this.revision);
                if (!Array.isArray(state.ingredients) || !state.ingredients.every(validIngredient) || !Array.isArray(state.recipes)) throw Error();
                this.ingredientList = state.ingredients.map((i: Ingredient) => line(i, i.itemId));
                this.recipeList = state.recipes;
            }
        } catch { this.guestError = true; }
        this.changed.next();
    }

    private publish() {
        this.ingredientList = this.sync!.items.map(i => ({ ...i }));
        this.recipeList = this.recipeRefs(this.ingredientList);
        this.changed.next();
    }

    private recipeRefs(items: Ingredient[]) {
        const recipes: Recipe[] = [];
        for (const i of items) {
            if (i.sourceWeek || !(i.sourceRecipeId || i.sourceRecipeTitle)) continue;
            const recipe = { id: i.sourceRecipeId, title: i.sourceRecipeTitle, creator: i.sourceRecipeCreator } as Recipe;
            if (!recipes.some(r => this.sameRecipe(r, recipe))) recipes.push(recipe);
        }
        return recipes;
    }

    private save(change: Omit<Change, 'operationId'>): boolean {
        if (this.owner !== this.currentOwner()) { this.reload(); return false; }
        if (this.storageError || this.loginRequired) return false;
        if (this.sync) return this.sync.enqueue({ ...change, operationId: crypto.randomUUID() });
        const additions = change.items ?? [];
        if (additions.some(i => !validIngredient(i))) return false;
        const items = this.ingredientList.filter(i => !change.ids?.includes(i.itemId!) &&
            !(change.week && i.sourceWeek === change.week) &&
            !(change.kind === 'edit' && i.itemId === additions[0].itemId)).concat(additions);
        const recipes = this.recipeRefs(items);
        try {
            if (localStorage.getItem(this.guestKey) !== this.revision) throw Error();
            const value = JSON.stringify({ ingredients: items.map(i => ({ ...i, image: null })), recipes });
            localStorage.setItem(this.guestKey, value);
            this.revision = value;
            this.ingredientList = items;
            this.recipeList = recipes;
            this.changed.next();
            return true;
        } catch { this.guestError = true; return false; }
    }

    private get httpOptions() {
        const token = localStorage.getItem('authToken');
        return token ? { headers: new HttpHeaders({ Authorization: 'Bearer ' + token }) } : {};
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
        return !additions.length || this.addIngredientsToList(additions.flatMap(recipe => scaledIngredients({ recipe })));
    }

    addRecipeToList(recipe: Recipe, servings?: number) {
        return this.isInGroceries(recipe) || this.addIngredientsToList(scaledIngredients({ recipe, servings }));
    }

    importWeek(week: string, requests: ServingRequest[], end?:string): boolean {
        this.ensureOwner();
        if (!requests.length || requests.some(request => !request.recipe?.ingredients?.length)) return false;
        const items = requests.flatMap(scaledIngredients).map(i => line({ ...i, sourceWeek: week }));
        return this.save({ kind: 'week', week, end, items });
    }

    addIngredientsToList(ingredients: Ingredient[]) {
        this.ensureOwner();
        return ingredients.length > 0 && ingredients.every(validIngredient) &&
            this.save({ kind: 'add', items: ingredients.map(i => line(i)) });
    }

    updateIngredientInList(ingredient: Ingredient, updated: Ingredient) {
        if (!ingredient.itemId || !this.ingredientList.includes(ingredient)) return ingredient;
        return this.save({ kind: 'edit', items: [line(updated, ingredient.itemId)] }) ? updated : ingredient;
    }

    addIngredientsFromRecipeToList(recipe: Recipe) {
        return this.addIngredientsToList(scaledIngredients({ recipe }));
    }

    clearRecipeList() {
        return this.removeItems(this.ingredientList);
    }

    removeRecipeFromList(recipe: Recipe) {
        return this.removeItems(this.getIngredientList().filter(i => !i.sourceWeek && (i.sourceRecipeId && recipe.id
            ? i.sourceRecipeId === recipe.id : i.sourceRecipeTitle === recipe.title && i.sourceRecipeCreator === recipe.creator)));
    }

    removeItems(items: Ingredient[], transfer = false) {
        if (!items.length || items.some(i => !i.itemId || !this.ingredientList.includes(i))) return false;
        return this.save({ kind: transfer ? 'transfer' : 'remove', ids: [...new Set(items.map(i => i.itemId!))] });
    }

    removeIngredientFromList(ingredient: Ingredient) { return this.removeItems([ingredient]); }
}
