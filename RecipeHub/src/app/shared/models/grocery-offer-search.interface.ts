export interface GroceryOfferSearchRequest {
    ingredientNames: string[];
    ingredientContexts?: Record<string, string>;
    ingredientCategories?: Record<string, string>;
    shoppingPreference?: GroceryShoppingPreference;
    countryCode: 'DK' | 'EE' | 'TR' | 'NO' | 'SE';
    forceRefresh?: boolean;
    preferredChains?: string[];
    excludedChains?: string[];
    avoid?: string[];
    latitude: number;
    longitude: number;
    radiusKm: number;
}

export type GroceryOfferCategory = string;
export type GroceryShoppingPreference = 'balanced' | 'budget' | 'deals' | 'organic' | 'premium';

export interface GroceryOfferSearchResponse {
    providers?: {provider: string; status: string; completed: number; requests: number; elapsedMs: number; cacheHits: number}[];
    stores: GroceryNearbyStore[];
    offers: GroceryIngredientOffer[];
    unmatchedIngredients: string[];
    availableCategories?: string[];
    ingredientDisplayNames?: Record<string, string>;
    generatedAtUtc: string;
}

export interface GroceryNearbyStore {
    id: string;
    name: string;
    chainName: string;
    address: string;
    city: string;
    postalCode?: string;
    latitude: number;
    longitude: number;
    distanceKm: number;
    isOnlineOnly?: boolean;
}

export interface GroceryIngredientOffer {
    provider?: string;
    matchQuality?: 'exact' | 'alternative' | 'uncertain';
    priceStatus?: 'verified' | 'estimate' | 'unverified' | 'stale' | 'expired' | 'future';
    packageSize?: string;
    drainedSize?: string;
    storeId?: string;
    lastSeen?: string;
    membershipRequired?: boolean;
    minimumQuantity?: number;
    maximumQuantity?: number;
    bundleQuantity?: number;
    locationUnknown?: boolean;
    ingredientName: string;
    productCategory?: string;
    productName: string;
    productId: string;
    offerId: string;
    productUrl?: string;
    chainName: string;
    storeName: string;
    storeAddress: string;
    storeCity: string;
    storePostalCode?: string;
    distanceKm: number;
    isOnlineOnly?: boolean;
    price: number;
    originalPrice?: number;
    discountPercentage?: number;
    currency: string;
    priceKind: 'campaign' | 'regular';
    validFrom?: string;
    validTo?: string;
    imageUrl?: string;
}

export interface GroceryOfferGroup {
    ingredientName: string;
    offers: GroceryIngredientOffer[];
}

export interface GroceryCostEstimate {
    checkout: number;
    pantryUnavailable: boolean;
    currency: string;
    total: number;
    missing: string[];
    estimates: number;
    fromShelfAtlas: boolean;
    coveredCount: number;
    totalCount: number;
}
