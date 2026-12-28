import { Injectable } from '@angular/core';
import { Observable, throwError, map } from 'rxjs';
import { Ingredient } from '../../recipe/models/ingredient.interface';
import { PantryItem } from '../../pantry/pantry-item.interface';
import { consolidate, scaledIngredients, ServingRequest } from '../utils/servings';
import { GroceryCostEstimate, GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';
import { ShoppingLocation } from '../deals/shopping-location.service';
import { optimize } from '../deals/basket';

@Injectable({ providedIn: 'root' })
export class GroceryCostEstimatorService {
    constructor(private shopping: ShoppingLocation) { }

    estimateRecipes(recipes: ServingRequest[]): Observable<GroceryCostEstimate | null> {
        const ingredients = consolidate(recipes.flatMap(scaledIngredients));
        if (!ingredients.length) return throwError(() => new Error('No shopping request.'));
        const ingredientNames = Array.from(new Set(ingredients.map(i => i.name.trim())));
        return this.shopping.search({ ingredientNames }).pipe(map(({ offers, stock }) =>
            this.toEstimate(offers, ingredients, stock)));
    }

    toEstimate(response: GroceryOfferSearchResponse, ingredients: Ingredient[], stock: PantryItem[] | null = []): GroceryCostEstimate | null {
        const { multi } = optimize(ingredients, response.offers, stock ?? [], this.shopping.options, 1);
        if (multi.checkout == null || multi.consumption == null) return null;
        return {
            currency: multi.currency, total: multi.consumption, checkout: multi.checkout,
            missing: multi.missing, estimates: multi.estimates, pantryUnavailable: stock == null,
            fromShelfAtlas: multi.lines.some(line => line.offer.provider === 'ShelfAtlas'),
            coveredCount: multi.covered, totalCount: multi.total
        };
    }
}
