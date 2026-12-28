import { Ingredient } from '../../recipe/models/ingredient.interface';
import { Recipe } from '../../recipe/models/recipe.interface';

export interface ServingRequest {
    recipe: Recipe;
    // Omitted for a direct, whole-recipe addition.
    servings?: number;
    occurrences?: Ingredient['occurrences'];
}

export function recipeYield(value?: string | null): number | null {
    const match = String(value ?? '').trim().match(/^(\d+(?:[.,]\d+)?)(?:\s+(?:servings?|portions?|portioner|personer|portsjonit|porsiyon))?$/i);
    const count = Number(match?.[1].replace(',', '.'));
    return Number.isFinite(count) && count > 0 ? count : null;
}

export function servingCount(value: number): number {
    return Number.isFinite(value) && value > 0 ? value : 1;
}

// A missing or ambiguous yield represents one whole batch. Never divide by zero.
export function servingScale(portions?: string | null, servings?: number): number {
    return servings == null ? 1 : servingCount(servings) / (recipeYield(portions) ?? 1);
}

export function scaledIngredients({ recipe, servings, occurrences }: ServingRequest): Ingredient[] {
    const factor = servingScale(recipe.portions, servings);
    return (recipe.ingredients ?? []).map(ingredient => ({
        ...ingredient,
        amount: ingredient.amount * factor,
        sourceRecipeId: recipe.id,
        sourceRecipeTitle: recipe.title,
        sourceRecipeCreator: recipe.creator,
        occurrences,
        image: null
    }));
}

export function normalizedName(name?: string): string {
    return (name ?? '').trim().toLowerCase().replace(/\s+/g, ' ');
}

export function ingredientIdentity(item: Ingredient): string {
    return item.id && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(item.id)
        ? 'id:' + item.id.toLowerCase() : 'name:' + normalizedName(item.name);
}

const units = new Map<string, { dimension: string; factor: number }>();
function register(dimension: string, factor: number, labels: string) {
    for (const label of labels.split('|')) units.set(label, { dimension, factor });
}
register('mass', 1, 'g|gram|grams');
register('mass', 1000, 'kg|kilogram|kilograms');
register('mass', 0.001, 'mg|milligram|milligrams');
register('mass', 28.349523125, 'oz|ounce|ounces');
register('mass', 453.59237, 'lb|lbs|pound|pounds');
register('volume', 1, 'ml|milliliter|milliliters|millilitre|millilitres');
register('volume', 100, 'dl|deciliter|deciliters');
register('volume', 10, 'cl|centiliter|centiliters');
register('volume', 1000, 'l|liter|liters|litre|litres');
register('volume', 5, 'tsp|teaspoon|teaspoons|tsk');
register('volume', 15, 'tbsp|tablespoon|tablespoons|spsk');
register('count', 1, 'piece|pieces|pcs|pc|stk|styk|stykker');

function unit(value: string) {
    const key = normalizedName(value).replace(/\.$/, '');
    // Free-form units only combine with themselves.
    return units.get(key) ?? { dimension: 'unit:' + key, factor: 1 };
}

export function convertAmount(amount: number, from: string, to: string): number | null {
    const source = unit(from);
    const target = unit(to);
    return source.dimension === target.dimension ? amount * (source.factor / target.factor) : null;
}

export type IngredientSummary = Ingredient & { sourceIngredients: Ingredient[] };

export function consolidate(items: Ingredient[]): IngredientSummary[] {
    const groups = new Map<string, IngredientSummary>();
    // Manual and legacy rows may lack an ID. Only infer it if their source
    // name points to a single ID in this list, never from a translated label.
    const identities = new Map<string, Set<string>>();
    for (const item of items) {
        const id = ingredientIdentity(item);
        if (!id.startsWith('id:')) continue;
        const name = normalizedName(item.name);
        if (!identities.has(name)) identities.set(name, new Set());
        identities.get(name)!.add(id);
    }
    for (const item of items) {
        const ids = identities.get(normalizedName(item.name));
        const identity = ids?.size === 1 ? Array.from(ids)[0] : ingredientIdentity(item);
        const key = identity + '|' + unit(item.amountType).dimension;
        const summary = groups.get(key);
        if (summary) {
            summary.amount += convertAmount(item.amount, item.amountType, summary.amountType)!;
            summary.sourceIngredients.push(item);
        } else {
            groups.set(key, { ...item, sourceIngredients: [item] });
        }
    }
    return Array.from(groups.values());
}

// Providers currently expose the pack size only in the product text. Never
// price a weight as a piece, or guess how many grams an unlabelled pack holds.
export function packFraction(item: Ingredient, product: string): number | null {
    const sizes = [...product.matchAll(/(\d+(?:[.,]\d+)?)\s*(kg|g|mg|ml|cl|dl|l|oz|lb|pcs?|stk|pieces?|stykker)\b/gi)];
    if (sizes.length !== 1 || /\d\s*[-–×x/]\s*\d/i.test(product)) return null;
    const size = Number(sizes[0][1].replace(',', '.'));
    const quantity = convertAmount(item.amount, item.amountType, sizes[0][2]);
    return quantity != null && quantity > 0 && size > 0 ? quantity / size : null;
}
