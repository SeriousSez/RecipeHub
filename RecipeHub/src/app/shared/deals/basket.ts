import { Ingredient } from '../../recipe/models/ingredient.interface';
import { PantryItem } from '../../pantry/pantry-item.interface';
import { GroceryIngredientOffer as Offer } from '../models/grocery-offer-search.interface';
import { consolidate, convertAmount, normalizedName } from '../utils/servings';

export interface ShoppingOptions {
    preferredChains: string[];
    excludedChains: string[];
    memberships: string[];
    visitCost?: number;
    minimumSavings?: number;
}
export const defaults = (): ShoppingOptions => ({ preferredChains: [], excludedChains: [], memberships: [], visitCost: 5, minimumSavings: 5 });
export const chainKey = (s: string) => normalizedName(s).replace(/^coop 365/, '365').replace(/\s/g, '');
export function hasChain(list: string[], name: string) {
    return list.some(c => chainKey(c) === chainKey(name));
}

export interface Purchase {
    name: string;
    unit: string;
    needed: number;
    offer: Offer;
    store: string;
    checkout: number;
    consumption: number;
    packages: number;
    remaining: number;
    size: number;
    unitPrice: number;
}

export interface Basket {
    lines: Purchase[];
    pantry: {name: string; amount: number; unit: string}[];
    missing: string[];
    covered: number;
    total: number;
    checkout: number | null;
    consumption: number | null;
    currency: string;
    stores: string[];
    estimates: number;
    savings?: number;
    visitSavings?: number;
    withTravel?: number;
    campaignSavings?: number;
}

const money = (x: number) => Math.round((x + Number.EPSILON) * 100) / 100;
export function dayInDenmark(now = new Date()) {
    return now.toLocaleDateString('sv-SE', { timeZone: 'Europe/Copenhagen' });
}

export function priceState(o: Offer, day = dayInDenmark()) {
    if (o.validTo && o.validTo.slice(0, 10) < day) return 'expired';
    if (o.validFrom && o.validFrom.slice(0, 10) > day) return 'future';
    if ([o.validFrom, o.validTo].some(d => d && !Number.isFinite(Date.parse(d)))) return 'unverified';
    if (o.priceStatus === 'verified' && !(o.validFrom && o.validTo)) return 'unverified';
    if (o.lastSeen) {
        const age = Date.parse(day) - Date.parse(o.lastSeen.slice(0, 10));
        if (!Number.isFinite(age) || age < 0) return 'unverified';
        if (age > 7 * 86400000) return 'stale';
    }
    return o.priceStatus ?? (o.priceKind === 'campaign' ? 'unverified' : 'estimate');
}

function packageAmount(item: Ingredient, o: Offer) {
    const drained = /drained|drænet|afdryppet|chick ?peas?|garbanzo beans?|(?:canned|tinned) beans?|kidney ?(?:beans?|bønner?)|kikærter?/i.test(item.name + ' ' + (item.description ?? ''));
    let text = drained && convertAmount(1, item.amountType, 'g') != null
        ? o.drainedSize : o.packageSize?.trim() || o.productName;
    if (!text || /\d\s*[-–/]\s*\d|\d+\s*(?:for|til)\s*\d/i.test(text)) return null;
    text = text.replace(/(\d+(?:[.,]\d+)?\s*(?:kg|g|ml|l|stk))\s*[×x]\s*(\d+)\s*$/i, '$2 × $1');
    if (/\d\s*(?:kg|g|ml|l|stk)\s*[×x]\s*\d/i.test(text)) return null;
    const matches = [...text.matchAll(/(?:(\d+)\s*[x×]\s*)?(\d+(?:[.,]\d+)?)\s*(kg|g|gr|gram|mg|ml|cl|dl|l|liter|oz|lb|pcs?|stk|pieces?|stykker)\b/gi)];
    if (matches.length !== 1) return null;
    const [, count, amount, unit] = matches[0];
    const value = Number(count || 1) * Number(amount.replace(',', '.'));
    if (!Number.isFinite(value) || value <= 0) return null;
    return convertAmount(value, unit.toLowerCase() === 'gr' ? 'g' : unit, item.amountType);
}

export function priceLine(item: Ingredient, offer: Offer, options = defaults(), day = dayInDenmark()): Purchase | null {
    if (!(item.amount > 0) || !Number.isFinite(item.amount) || !(offer.price > 0) || !Number.isFinite(offer.price) ||
        !offer.currency?.trim() || offer.locationUnknown || offer.matchQuality === 'uncertain' ||
        !['estimate', 'verified'].includes(priceState(offer, day)) ||
        hasChain(options.excludedChains, offer.chainName) ||
        offer.membershipRequired && !hasChain(options.memberships, offer.chainName)) return null;
    const size = packageAmount(item, offer);
    const bundle = offer.bundleQuantity ?? 1;
    const minimum = offer.minimumQuantity ?? 1;
    if (size == null || !Number.isFinite(size) || !(size > 0) || ![bundle, minimum, offer.maximumQuantity ?? 1].every(n => Number.isSafeInteger(n) && n > 0)) return null;
    const packages = Math.ceil(Math.max(minimum, Math.ceil(item.amount / size - 1e-10)) / bundle) * bundle;
    if (!Number.isSafeInteger(packages) || packages > (offer.maximumQuantity ?? Infinity)) return null;
    const checkout = money(packages / bundle * offer.price);
    const unitPrice = offer.price / (bundle * size);
    return { name: item.name, needed: item.amount, unit: item.amountType, offer, packages, checkout, size, unitPrice,
        store: offer.storeId || [offer.chainName, offer.storeName, offer.storeAddress].join('|'),
        consumption: money(item.amount * unitPrice), remaining: Math.max(0, packages * size - item.amount) };
}

export function optimize(ingredients: Ingredient[], offers: Offer[], stock: PantryItem[] = [],
                         options = defaults(), visits = 2, day = dayInDenmark()) {
    const items = consolidate(ingredients);
    const pantry: Basket['pantry'] = [];
    const byName = new Map<string, Offer[]>();
    for (const offer of offers) {
        const key = normalizedName(offer.ingredientName);
        const group = byName.get(key);
        if (group) group.push(offer);
        else byName.set(key, [offer]);
    }
    const lots = stock.filter(p => p.amount != null && p.amount > 0 &&
        (!p.expirationDate || p.expirationDate.slice(0, 10) >= day)).map(p => ({ ...p, amount: p.amount! }));
    const rows = items.flatMap(item => {
        let needed = item.amount;
        for (const lot of lots) {
            if (normalizedName(lot.name) !== normalizedName(item.name) || needed <= 0) continue;
            const available = convertAmount(lot.amount, lot.amountType, item.amountType);
            if (!available || available <= 0) continue;
            const used = Math.min(available, needed);
            needed -= used;
            lot.amount -= convertAmount(used, item.amountType, lot.amountType)!;
        }
        if (needed < item.amount) pantry.push({ name: item.name, amount: item.amount - needed, unit: item.amountType });
        if (needed <= 1e-10 && item.amount > 0) return [];
        const choices = (byName.get(normalizedName(item.name)) ?? [])
            .map(o => priceLine({ ...item, amount: needed }, o, options, day)).filter((p): p is Purchase => !!p);
        return [{ name: item.name, choices }];
    });
    const currencies = new Set(rows.flatMap(r => r.choices.map(p => p.offer.currency.trim().toUpperCase())));
    const currency = [...currencies][0] || 'DKK';
    const preferred = (p: Purchase) => +hasChain(options.preferredChains, p.offer.chainName);
    for (const row of rows) {
        if (currencies.size > 1) row.choices = [];
        row.choices.sort((a, b) => a.checkout - b.checkout || preferred(b) - preferred(a) ||
            +(a.offer.priceStatus !== 'verified') - +(b.offer.priceStatus !== 'verified') ||
            a.remaining - b.remaining || a.offer.distanceKm - b.offer.distanceKm);
    }
    const stores = [...new Set(rows.flatMap(r => r.choices.map(c => c.store)))];
    function basket(allowed?: string[]): Basket {
        const lines: Purchase[] = [];
        const missing: string[] = [];
        const purchased = new Map<string, number>();
        for (const row of rows) {
            const key = (p: Purchase) => p.store + '/' + p.offer.productId;
            const line = row.choices.find(p => (!allowed || allowed.includes(p.store)) &&
                (purchased.get(key(p)) ?? 0) + p.packages <= (p.offer.maximumQuantity ?? Infinity));
            if (!line) { missing.push(row.name); continue; }
            purchased.set(key(line), (purchased.get(key(line)) ?? 0) + line.packages);
            lines.push(line);
        }
        const sum = (field: 'checkout' | 'consumption') => !lines.length && missing.length ? null :
            money(lines.reduce((sum, p) => sum + p[field], 0));
        const campaignSavings = missing.length ? undefined : money(lines.reduce((sum,p) =>
            sum + (p.offer.priceStatus === 'verified' && !p.offer.bundleQuantity && p.offer.originalPrice
                ? Math.max(0, p.offer.originalPrice - p.offer.price) * p.packages : 0), 0));
        return { currency, pantry, lines, missing, campaignSavings, covered: items.length - missing.length, total: items.length,
            stores: [...new Set(lines.map(p => p.store))], checkout: sum('checkout'), consumption: sum('consumption'),
            estimates: lines.filter(p => p.offer.priceStatus !== 'verified').length };
    }
    const better = (a: Basket, b: Basket) => a.covered > b.covered ||
        a.covered === b.covered && ((a.checkout ?? Infinity) < (b.checkout ?? Infinity) ||
            a.checkout === b.checkout && (a.stores.length < b.stores.length ||
                a.stores.length === b.stores.length && a.lines.filter(preferred).length > b.lines.filter(preferred).length));
    let single = basket([]);
    for (const store of stores) {
        const candidate = basket([store]);
        if (better(candidate, single)) single = candidate;
    }
    let multi = basket();
    if (better(single, multi)) multi = single;
    // Keep the best equivalent basket at each stop count before applying the
    // user's travel cost and minimum net saving. Never compare partial subtotals.
    const frontier = new Map<number, Basket>();
    const retain = (candidate: Basket) => {
        const n = candidate.stores.length;
        const prior = frontier.get(n);
        if (!prior || better(candidate, prior)) frontier.set(n, candidate);
    };
    retain(single);
    // Search subsets for the UI's one to four visit limit. Keep the cheapest
    // compatible SKU per row. An unconstrained basket needs no subset search.
    const cap = Math.max(1, Math.min(4, Math.floor(visits)));
    function visit(start: number, selected: string[]) {
        if (selected.length > 1) {
            const candidate = basket(selected);
            retain(candidate);
        }
        if (selected.length < cap)
            for (let i = start; i < stores.length; i++) visit(i + 1, [...selected, stores[i]]);
    }
    if (cap > 1) visit(0, []);
    if (multi.stores.length <= cap) retain(multi);
    const cost = Math.max(0, options.visitCost ?? 5);
    const threshold = Math.max(0, options.minimumSavings ?? 5);
    const effective = (b: Basket) => money((b.checkout ?? 0) + cost * Math.max(0, b.stores.length - 1));
    let convenient = single;
    for (const [_, candidate] of [...frontier].sort(([a],[b]) => a - b)) {
        if (better(candidate, multi)) multi = candidate;
        const gain = money(effective(convenient) - effective(candidate));
        if (candidate.covered > convenient.covered ||
            (!candidate.missing.length && gain > 0 && gain >= threshold)) convenient = candidate;
    }
    for (const b of [single, convenient, multi]) if (!b.missing.length) b.withTravel = effective(b);
    for (const other of [multi, convenient]) {
        if (single.checkout != null && other.checkout != null && !single.missing.length && !other.missing.length)
            other.savings = money(single.checkout - other.checkout);
    }
    if (!convenient.missing.length && !multi.missing.length && convenient.checkout != null && multi.checkout != null)
        multi.visitSavings = money(convenient.checkout - multi.checkout);
    return { single, convenient, multi, mixed: currencies.size > 1 };
}
export type Strategies = ReturnType<typeof optimize>;
