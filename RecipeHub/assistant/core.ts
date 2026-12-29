// Shared by the Node CLI and the server's isolated managed JS engine.
import { candidates, planWeek, Targets, Meal, periodBudget, conflicts } from '../src/app/shared/deals/planner';
import { priceState, ShoppingOptions } from '../src/app/shared/deals/basket';
import { normalizedName } from '../src/app/shared/utils/servings';
import { PantryItem } from '../src/app/pantry/pantry-item.interface';
import { Recipe } from '../src/app/recipe/models/recipe.interface';
import { GroceryOfferSearchResponse } from '../src/app/shared/models/grocery-offer-search.interface';
import en = require('../src/assets/i18n/en.json');
import da = require('../src/assets/i18n/da.json');

// The managed interpreter has a tighter allocation budget than Node or Chrome.
declare const MANAGED: boolean;
const managed = typeof MANAGED !== 'undefined' && MANAGED;

interface Input {
    recipes: (Recipe & {owned?:boolean})[];
    targets: Targets & { avoid: string[], visits: number, sessions: number };
    stock: PantryItem[];
    options: ShoppingOptions;
    prices?: GroceryOfferSearchResponse;
    day: string;
    start?: string;
    days?: number;
    budget?: number;
    language: 'en' | 'da';
}

export function prepare({ recipes, targets: saved, stock, options, prices, day, start = day, language, days: length = 7, budget }: Input) {
    const targets = { ...saved, days: length, budget: periodBudget(saved.budget, length, budget),
        sessions: Math.min(length, Math.ceil(saved.sessions * length / 7)) };
    const labels: Record<string,string> = (language === 'da' ? da : en).deal;
    const available = new Set(stock.filter(x => x.amount && x.amount > 0 &&
        (!x.expirationDate || x.expirationDate.slice(0,10) >= day)).map(x => normalizedName(x.name)));
    const hits = (r: Recipe) => r.ingredients.filter(i => available.has(normalizedName(i.name))).length;
    // The shared candidate selector limits terms and library recipes. Prefer stock before that cutoff.
    const usable = recipes.filter(r => r.instructions?.trim() && r.ingredients.every(i => i.name?.trim() && i.amountType?.trim()));
    const all = candidates(usable.sort((a,b) => Number(!!b.owned) - Number(!!a.owned) || hits(b) - hits(a)), targets, targets.avoid);
    let mains = 0;
    const pool = managed ? all.filter(m => m.slot !== 'main' || ++mains <= 8) : all;
    if (!prices) {
        // Keep the 16-term provider request useful even with a long catalogue recipe.
        const items = pool.filter(m => !m.recipeId).concat(pool.filter(m => m.recipeId));
        return Array.from(new Set(items.flatMap(m => m.items.map(i => i.name))));
    }
    const plan = planWeek(pool, targets, prices, stock, options, targets.visits, day, managed ? 4 : 48, start);
    if (!plan) return null;
    const title = (m: Meal) => m.recipeId ? m.title : labels[m.title];
    const batch = (m: Meal) => targets.freezer && m.freezes && targets.batch;
    const days = plan.menu.map(d => d.meals.map(m => ({
        title: title(m), recipeId: m.recipeId, kcal: m.kcal, protein: m.protein, minutes: m.minutes,
        instructions: m.recipeId ? m.instructions : labels[m.title + 'Steps'], batch: batch(m),
        items: m.items.map(({name,amount,amountType}) => ({ name, amount, amountType }))
    })));
    // Cook each freezer-friendly dish in one batch by its first use. Combine
    // sessions when needed. Split a large batch only if another day is wanted.
    const uses = plan.menu.flatMap((d,i) => d.meals.filter(batch).map(meal => ({meal, day:i+1})));
    const batches = plan.meals.filter(batch).map(meal => ({
        meal, days: uses.filter(x => x.meal === meal).map(x => x.day)
    }));
    const sessions = new Set(batches.map(b => b.days[0]).sort((a,b) => a-b).slice(0,targets.sessions));
    while (sessions.size < targets.sessions) {
        const next = batches.filter(b => b.days.some(day => !sessions.has(day)))
            .sort((a,b) => b.days.length - a.days.length)[0];
        if (!next) break;
        const split = next.days.filter(d => !sessions.has(d)).sort((a,b) =>
            Math.abs(next.days.indexOf(a) - next.days.length/2) - Math.abs(next.days.indexOf(b) - next.days.length/2))[0];
        sessions.add(split);
        batches.push({ meal:next.meal, days:next.days.splice(next.days.indexOf(split)) });
    }
    const starts = [...sessions].sort((a,b) => a-b);
    const schedule = starts.map((day,i) => ({ day, cook: batches
        .filter(b => b.days[0] >= day && b.days[0] < (starts[i+1] ?? length + 1))
        .map(b => ({title:title(b.meal), servings:b.days.length * targets.adults})) }));
    const b = plan.strategies.convenient;
    const complete = !b.missing.length && b.currency === 'DKK' && b.checkout != null;
    const checkout = complete ? b.checkout : null;
    const gaps = conflicts(plan, targets);
    const suggestions = language === 'da' ? {
        budget: 'Hæv periodens budget eller brug flere varer fra dit forråd.',
        nutrition: 'Tilføj flere egnede opskrifter eller justér de daglige mål.',
        prices: 'Kontrollér manglende priser før køb eller vælg andre butikker.',
        variety: 'Sænk antallet af forskellige hovedretter eller tilføj flere opskrifter.'
    } : {
        budget: 'Raise the period budget or use more pantry ingredients.',
        nutrition: 'Add eligible recipes or adjust the daily nutrition targets.',
        prices: 'Check missing prices before buying or select other stores.',
        variety: 'Reduce the number of distinct mains or add eligible recipes.'
    };
    return { days, report: {
        effectiveBudget: targets.budget, weeklyBudget: saved.budget,
        budgetSource: budget != null ? 'override' : length === 7 ? 'weekly' : 'proportional',
        conflicts: gaps, alternatives: gaps.map(key => suggestions[key]),
        language, pricingDay: day, targets, meetsTargets: plan.meetsTargets,
        dailyPerAdult: plan.menu.map(({kcal,protein}) => ({kcal, protein})), schedule,
        preparation: !schedule.length ? (language === 'da' ? 'Lav måltiderne på dagen.' : 'Prepare meals on the day.') :
            language === 'da' ? 'Frys ekstra portioner. Lav de øvrige måltider på dagen.' :
            'Freeze extra portions. Prepare the other meals on the day.',
        pantryUsed: b.pantry, providers: prices.providers, storesCovered: prices.stores.length,
        currency: b.currency, checkout, pricedSubtotal: b.checkout, missing: b.missing,
        remainingBudget: checkout == null ? null : Math.round((targets.budget - checkout) * 100) / 100,
        pricedLines: b.lines.length, shoppingLines: b.lines.length + b.missing.length,
        visits: b.stores.length, includingTravel: b.withTravel,
        purchases: b.lines.map(({name, packages, checkout, offer}) => ({
            name, packages, checkout, chain: offer.chainName, store: offer.storeName, product: offer.productName,
            packageSize: offer.packageSize, provider: offer.provider, kind: offer.priceKind,
            status: priceState(offer,day), validTo: offer.validTo, membershipRequired: offer.membershipRequired
        }))
    }};
}
