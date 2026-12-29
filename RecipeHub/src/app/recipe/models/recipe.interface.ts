import { Image } from "./image.interface";
import { Ingredient } from "./ingredient.interface";

export interface Recipe {
    id: string;
    title: string;
    creator: string;
    creatorPublic?: boolean;
    description: string;
    instructions: string;
    language?: string;
    translationPartial?: boolean;
    portions: string;
    preparationMinutes?: number | null;
    cookingMinutes?: number | null;
    proofingMinutes?: number | null;
    chillingMinutes?: number | null;
    coolingMinutes?: number | null;
    restingMinutes?: number | null;
    shelfLifeDays?: number | null;
    canBeFrozen?: boolean | null;
    calories?: number | null;
    proteinGrams?: number | null;
    carbohydrateGrams?: number | null;
    fatGrams?: number | null;
    fiberGrams?: number | null;
    sugarGrams?: number | null;
    sodiumMilligrams?: number | null;
    madeCount?: number;
    averageRating?: number | null;
    ratingCount?: number;
    created: string;
    image: Image | null;
    ingredients: Ingredient[];
    categories?: string[];
    tags?: string[];
    taxonomyLabels?: Record<string, string>;
}
