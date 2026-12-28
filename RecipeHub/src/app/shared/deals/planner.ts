import { Ingredient } from '../../recipe/models/ingredient.interface';
import { Recipe } from '../../recipe/models/recipe.interface';
import { PantryItem } from '../../pantry/pantry-item.interface';
import { GroceryOfferSearchResponse } from '../models/grocery-offer-search.interface';
import { normalizedName, recipeYield, scaledIngredients } from '../utils/servings';
import { dayInDenmark, optimize, ShoppingOptions, Strategies } from './basket';

export interface Targets {
    adults: number; days: number; budget: number;
    kcalMin: number; kcalMax: number; proteinMin: number; proteinMax: number;
    distinct: number; repeatBreakfast: boolean; repeatSnack: boolean;
    minutes: number; batch: boolean; freezer: boolean; economy?: boolean;
}

export const example = (): Targets => ({
    adults: 1, days: 7, budget: 460, kcalMin: 1800, kcalMax: 2000, proteinMin: 120, proteinMax: 140,
    distinct: 4, repeatBreakfast: false, repeatSnack: false,
    minutes: 30, batch: true, freezer: true
});

export interface Meal {
    title: string; instructions?: string; recipeId?: string; slot: 'breakfast' | 'main' | 'snack';
    kcal: number; protein: number; minutes: number; freezes: boolean; items: Ingredient[];
}

// Approximate energy and protein per 100 g (per medium fruit or egg for counts).
// Recipes in the user's library already carry their own per-serving nutrition.
const nutrition: Record<string, [number, number, string?]> = {
    Oats: [370, 13], Skyr: [63, 11], Bananas: [100, 1, 'Piece'], Apples: [80, .4, 'Piece'],
    'Rye bread': [205, 6.5], 'Cottage cheese': [90, 12], 'Chicken breast': [110, 23],
    'Lean minced beef': [140, 21], Rice: [355, 7.5], Pasta: [350, 12], Potatoes: [77, 2],
    'Frozen mixed vegetables': [44, 2.5], Eggs: [75, 6.5, 'Piece']
};

function meal(title: string, slot: Meal['slot'], minutes: number, freezes: boolean, quantities: Record<string, number>): Meal {
    let kcal = 0, protein = 0;
    const items = Object.entries(quantities).map(([name, amount]) => {
        const [energy, grams, unit] = nutrition[name];
        const factor = unit ? amount : amount / 100;
        kcal += factor * energy;
        protein += factor * grams;
        return { name, amount, amountType: unit ?? 'Gram', image: null, created: '', description: '' };
    });
    return { title, slot, minutes, freezes, kcal, protein, items };
}

const ideas = [
    meal('bananaOats', 'breakfast', 4, false, { Oats: 80, Skyr: 200, Bananas: 1 }),
    meal('appleOats', 'breakfast', 4, false, { Oats: 90, Skyr: 180, Apples: 1 }),
    meal('toast', 'breakfast', 10, false, { 'Rye bread': 120, Eggs: 2, 'Cottage cheese': 100 }),
    meal('openRye', 'main', 8, false, { 'Rye bread': 150, 'Cottage cheese': 180, 'Frozen mixed vegetables': 100 }),
    meal('chickenRice', 'main', 25, true, { 'Chicken breast': 140, Rice: 110, 'Frozen mixed vegetables': 180 }),
    meal('chickenPasta', 'main', 20, true, { 'Chicken breast': 130, Pasta: 110, 'Frozen mixed vegetables': 160 }),
    meal('chickenPotatoes', 'main', 30, true, { 'Chicken breast': 140, Potatoes: 480, 'Frozen mixed vegetables': 180 }),
    meal('beefPasta', 'main', 20, true, { 'Lean minced beef': 125, Pasta: 110, 'Frozen mixed vegetables': 150 }),
    meal('potatoBowl', 'main', 22, false, { Potatoes: 400, 'Cottage cheese': 200, 'Frozen mixed vegetables': 150 }),
    meal('fruitSkyr', 'snack', 2, false, { Skyr: 150, Apples: 1 }),
    meal('bananaCheese', 'snack', 2, false, { 'Cottage cheese': 120, Bananas: 1 }),
    meal('skyrOats', 'snack', 2, false, { Skyr: 150, Oats: 30 })
];

export function candidates(recipes: Recipe[], targets: Targets, avoid: string[]): Meal[] {
    const restricted = (s: string) => avoid.some(word => {
        const text = normalizedName(s);
        switch (normalizedName(word)) {
            case 'pork': case 'svinekød': return /pork|svin|gris|skinke|bacon|flæsk|\bham\b|prosciutto|salami|medister|pepperoni|pølse/.test(text);
            case 'fish': case 'fisk': return /fish|fisk|salmon|laks|tuna|\btun\b|torsk|\bcod\b|sild|herring|makrel|mackerel|ansjos|anchov|reje|shrimp|prawn|seafood|skaldyr/.test(text);
            case 'dairy': case 'mejeri': return /milk|cheese|skyr|cream|butter|mælk|\bost\b|hytteost|smør|fløde|yogh?urt/.test(text);
            case 'vegetarian': case 'vegetar': return /chicken|kylling|beef|okse|pork|fish|fisk|svin|gris|laks|bacon|lamb|lammekød|turkey|kalkun|gelatin|skinke|salami|tuna|\bham\b|torsk|salmon/.test(text);
            default: return text.includes(normalizedName(word));
        }
    });
    const library: Meal[] = recipes.filter(r => r.ingredients?.length && recipeYield(r.portions) &&
        r.calories && r.proteinGrams && r.preparationMinutes != null && r.cookingMinutes != null &&
        !restricted([r.title, r.description, r.instructions, ...r.ingredients.map(i => i.name + ' ' + i.description)].join(' ')))
        .map(r => ({
            title: r.title, instructions: r.instructions, recipeId: r.id, slot: 'main', kcal: r.calories!, protein: r.proteinGrams!,
            minutes: r.preparationMinutes! + r.cookingMinutes!, freezes: !!r.canBeFrozen,
            items: scaledIngredients({ recipe: r, servings: 1 })
        }));
    const result: Meal[] = [];
    const terms = new Set<string>();
    for (const m of [...ideas, ...library]) {
        if (m.minutes > targets.minutes || m.items.some(i => restricted(i.name) || i.amount <= 0)) continue;
        const names = m.items.map(i => i.name);
        if (new Set([...terms, ...names]).size > 32) continue;
        names.forEach(n => terms.add(n));
        result.push(m);
        if (result.length >= ideas.length + 6) break;
    }
    return result;
}

export interface DayMenu { meals: Meal[]; kcal: number; protein: number; miss: number; }
export interface Plan {
    meals: Meal[]; menu: DayMenu[]; strategies: Strategies; kcal: number; protein: number; minutes: number;
    sessions: number[]; portions: number[]; score: number; meetsTargets: boolean;
}

// Enumerate feasible days before pricing combinations of them. A day outside either
// range cannot hide behind a weekly average.
export function planWeek(pool: Meal[], targets: Targets, response: GroceryOfferSearchResponse,
                         stock: PantryItem[], options: ShoppingOptions, visits: number, day = dayInDenmark(),
                         priceLimit = 48): Plan | undefined {
    const mains = pool.filter(m => m.slot === 'main');
    const breakfasts = pool.filter(m => m.slot === 'breakfast');
    const snacks = pool.filter(m => m.slot === 'snack');
    const count = Math.min(targets.distinct, targets.days * 2);
    if (!count || count > mains.length || count > 6) return;
    const gap = (v: number, low: number, high: number) => Math.max(low - v, v - high, 0);
    const pairs = new Map<Meal, Map<Meal, DayMenu[]>>();
    for (const lunch of mains) {
        const choices = new Map<Meal, DayMenu[]>();
        pairs.set(lunch, choices);
        for (const dinner of mains) {
            const days: DayMenu[] = [];
            for (const breakfast of breakfasts) for (const snack of snacks) {
                const meals = [breakfast, lunch, dinner, snack];
                const kcal = Math.round(meals.reduce((sum, m) => sum + m.kcal, 0));
                const protein = Math.round(meals.reduce((sum, m) => sum + m.protein, 0) * 10) / 10;
                const miss = gap(kcal, targets.kcalMin, targets.kcalMax) + 10 * gap(protein, targets.proteinMin, targets.proteinMax);
                days.push({ meals, kcal, protein, miss });
            }
            choices.set(dinner, days);
        }
    }

    const proposals: { menu: DayMenu[]; penalty: number }[] = [];
    function assemble(group: Meal[]) {
        const combos: DayMenu[] = [];
        for (const a of group) for (const b of group)
            if (a !== b || count === 1) combos.push(...pairs.get(a)!.get(b)!);
        for (const fixedB of targets.repeatBreakfast ? breakfasts : [undefined])
        for (const fixedS of targets.repeatSnack ? snacks : [undefined]) {
            const allowed = combos.filter(d => (!fixedB || d.meals[0] === fixedB) && (!fixedS || d.meals[3] === fixedS));
            const menu: DayMenu[] = [];
            const frequency = new Map<DayMenu, number>();
            const uses = new Map<Meal,number>();
            const used = (m: Meal) => uses.get(m) ?? 0;
            const available = new Set(group);
            for (let i = 0; i < targets.days; i++) {
                let pick: DayMenu | undefined;
                let lowest = Infinity;
                for (const d of allowed) {
                    // A non-negative repeat/use penalty and at most two new mains.
                    if (d.miss * 10000 - 40 >= lowest) continue;
                    const b = d.meals[0], l = d.meals[1], r = d.meals[2], s = d.meals[3];
                    const fresh = +available.has(l) + +(l !== r && available.has(r));
                    if (available.size - fresh > 2 * (targets.days - i - 1)) continue;
                    const repeat = frequency.get(d) ?? 0;
                    const same = menu[i-1]?.meals;
                    const penalty = d.miss * 10000 + repeat * 200 + (used(l) + used(r)) * 8 +
                        (!fixedB ? used(b) * 6 + +(same?.[0] === b) * 10 : 0) +
                        (!fixedS ? used(s) * 6 + +(same?.[3] === s) * 10 : 0) +
                        +(same?.includes(l) ?? false) * 5 + +(same?.includes(r) ?? false) * 5 - fresh * 20;
                    if (penalty < lowest) { pick = d; lowest = penalty; }
                }
                if (!pick) return;
                menu.push(pick);
                frequency.set(pick, (frequency.get(pick) ?? 0) + 1);
                for (const meal of pick.meals) { uses.set(meal, used(meal)+1); available.delete(meal); }
            }
            const miss = menu.reduce((n,d) => n + d.miss, 0);
            const repeats = menu.length - new Set(menu.map(d => d.meals.map(m => m.title).join('|'))).size;
            const unfound = [...uses.keys()].flatMap(m => m.items).filter(i =>
                !priced.has(normalizedName(i.name)) && !stocked.has(normalizedName(i.name))).length;
            proposals.push({ menu, penalty: miss * 1000 + unfound * 500 + repeats * 20 -
                15 * group.filter(m => m.recipeId).length + group.reduce((n,m) => n + m.minutes, 0) });
        }
    }
    const priced = new Set(response.offers.map(o => normalizedName(o.ingredientName)));
    const stocked = new Set(stock.map(i => normalizedName(i.name)));
    function choose(start: number, group: Meal[]) {
        if (group.length === count) { assemble(group); return; }
        for (let i = start; i <= mains.length - count + group.length; i++) choose(i + 1, [...group, mains[i]]);
    }
    choose(0, []);
    let best: Plan | undefined;
    // Bound the expensive store subset search for large recipe libraries.
    for (const {menu} of proposals.sort((a,b) => a.penalty-b.penalty).slice(0,priceLimit)) {
        const all = menu.flatMap(d => d.meals);
        const meals = [...new Set(all)];
        const portions = meals.map(m => all.filter(x => x === m).length * targets.adults);
        const sessions = meals.map((m,i) => targets.batch && targets.freezer && m.freezes ? 1 : portions[i] / targets.adults);
        const minutes = meals.reduce((sum,m,i) => sum + m.minutes * sessions[i], 0);
        const items = meals.flatMap((m,i) => m.items.map(item => ({ ...item, amount: item.amount * portions[i] })));
        const strategies = optimize(items, response.offers, stock, options, visits, day);
        const b = strategies.convenient;
        const missing = b.missing.length || +(b.checkout == null || b.currency !== 'DKK');
        const excess = Math.max(0, (b.checkout ?? 0) - targets.budget);
        const miss = menu.reduce((n,d) => n + d.miss, 0);
        const waste = b.lines.reduce((sum,p) => sum + p.remaining / p.size, 0);
        const meetsTargets = !missing && !miss && !excess;
        const score = missing * 1e7 + miss * 1000 + excess * 100 + (b.withTravel ?? 0) * (targets.economy ? 2 : 1) +
            minutes * (targets.batch ? .65 : .2) + waste * 3 - meals.filter(m => m.recipeId).length * 15;
        if (!best || (meetsTargets && !best.meetsTargets) || (meetsTargets === best.meetsTargets && score < best.score))
            best = { meals, menu, strategies, portions, sessions, minutes, score, meetsTargets,
                kcal: Math.round(menu.reduce((n,d) => n+d.kcal,0)/menu.length),
                protein: Math.round(menu.reduce((n,d) => n+d.protein,0)*10/menu.length)/10 };
    }
    return best;
}
