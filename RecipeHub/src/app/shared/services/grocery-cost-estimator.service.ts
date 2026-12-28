import { Injectable } from '@angular/core';
import { Observable, throwError } from 'rxjs';
import { map, switchMap } from 'rxjs/operators';
import { Ingredient } from 'src/app/recipe/models/ingredient.interface';
import { consolidate, normalizedName, packFraction, scaledIngredients, ServingRequest } from '../utils/servings';
import { GroceryCostEstimate, GroceryIngredientOffer, GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';
import { GroceryService } from './grocery.service';

@Injectable({ providedIn: 'root' })
export class GroceryCostEstimatorService {
    constructor(private groceryService: GroceryService) { }

    public estimateRecipes(recipes: ServingRequest[]): Observable<GroceryCostEstimate | null> {
        const ingredients = consolidate(recipes.flatMap(scaledIngredients));
        if (ingredients.length === 0) return throwError(() => new Error('No ingredients available.'));

        if (typeof navigator === 'undefined' || !navigator.geolocation) {
            return throwError(() => new Error('Location is unavailable.'));
        }

        return new Observable<GeolocationPosition>(subscriber => {
            navigator.geolocation.getCurrentPosition(
                position => { subscriber.next(position); subscriber.complete(); },
                error => subscriber.error(error),
                { enableHighAccuracy: false, timeout: 10000, maximumAge: 0 }
            );
        }).pipe(
            map(position => ({ position, ingredients })),
            map(({ position, ingredients }) => this.groceryService.findNearbyOffers({
                ingredientNames: Array.from(new Set(ingredients.map(ingredient => ingredient.name.trim()))),
                countryCode: this.getCountryCode(position.coords.latitude, position.coords.longitude),
                latitude: position.coords.latitude,
                longitude: position.coords.longitude,
                radiusKm: 10,
                shoppingPreference: 'balanced'
            })),
            switchMap(request => request.pipe(map(response => this.toEstimate(response, ingredients))))
        );
    }

    public toEstimate(response: GroceryOfferSearchResponse, ingredients: Ingredient[]): GroceryCostEstimate | null {
        const groups = new Map<string, GroceryIngredientOffer[]>();
        for (const offer of response.offers) {
            const key = normalizedName(offer.ingredientName);
            groups.set(key, [...(groups.get(key) ?? []), offer]);
        }
        let total = 0, originalTotal = 0, coveredCount = 0, currency = '';
        for (const item of ingredients) {
            for (const offer of groups.get(normalizedName(item.name)) ?? []) {
                if (!(offer.price > 0) || !offer.currency?.trim()) continue;
                const fraction = packFraction(item, offer.productName);
                if (fraction == null) continue;
                const code = offer.currency.trim().toUpperCase();
                if (currency && currency !== code) return null;
                currency = code;
                total += offer.price * fraction;
                originalTotal += Math.max(offer.originalPrice ?? 0, offer.price) * fraction;
                coveredCount++;
                break;
            }
        }
        return coveredCount ? {
            currency, total, originalTotal, savings: originalTotal - total,
            coveredCount, totalCount: ingredients.length, usesOldPrices: false
        } : null;
    }

    private getCountryCode(latitude: number, longitude: number): 'DK' | 'EE' | 'TR' | 'NO' | 'SE' {
        if (latitude >= 54.5 && latitude <= 57.8 && longitude >= 8.0 && longitude <= 15.2) return 'DK';
        if (latitude >= 57.5 && latitude <= 59.8 && longitude >= 21.5 && longitude <= 28.3) return 'EE';
        if (latitude >= 35.8 && latitude <= 42.2 && longitude >= 25.5 && longitude <= 45.1) return 'TR';
        if (latitude >= 58.0 && latitude <= 71.5 && longitude >= 4.0 && longitude <= 31.5) return 'NO';
        if (latitude >= 55.0 && latitude <= 69.5 && longitude >= 10.5 && longitude <= 24.5) return 'SE';
        return 'DK';
    }
}