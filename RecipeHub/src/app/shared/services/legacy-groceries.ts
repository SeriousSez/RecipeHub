import { Ingredient } from '../../recipe/models/ingredient.interface';
import { consolidate, convertAmount, normalizedName } from '../utils/servings';
import { Change, GrocerySync, line, Line, validIngredient } from './grocery-sync';

const original = 'recipehub-grocery-ingredients';
const recipes = 'recipehub-grocery-recipes';
const v2 = 'recipehub-grocery-v2:';
const claimKey = 'recipehub-grocery-legacy-owner';

interface Source { key: string; label: string; }
interface ReviewLine {
    item: Line;
    overlap: boolean;
    incompatible: boolean;
    choice: '' | 'add' | 'skip';
}

function overlaps(a: Ingredient, b: Ingredient) {
    const similar = (name: string) => normalizedName(name).replace(/[\s-]/g, '').replace(/s$/, '');
    return !!a.id && a.id === b.id || similar(a.name) === similar(b.name);
}

function supported(i: Ingredient) {
    if (!validIngredient(i) || +i.amount.toFixed(12) !== i.amount) return false;
    const text = (value: unknown, limit: number) => value == null || typeof value === 'string' && value.length <= limit;
    const date = (value: string) => /^\d{4}-\d{2}-\d{2}$/.test(value) && Number.isFinite(Date.parse(value))
        && new Date(value).toISOString().slice(0, 10) === value;
    const guid = (value: string) => typeof value === 'string' && /^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/i.test(value);
    return (!i.created || typeof i.created === 'string' && Number.isFinite(Date.parse(i.created)) && new Date(i.created).getUTCFullYear() >= 1000)
        && [i.id, i.sourceRecipeId, i.recipeIngredientId].every(id => id == null || guid(id))
        && text(i.sourceRecipeCreator, 256) && text(i.sourceRecipeTitle, 300) && text(i.description, 4000)
        && text(i.category, 100) && (i.sourceWeek == null || date(i.sourceWeek))
        && (i.occurrences == null || Array.isArray(i.occurrences) && i.occurrences.length <= 200 &&
            i.occurrences.every(o => o && guid(o.entryId) && date(o.date) && Number.isFinite(o.servings) && o.servings > 0));
}

export class LegacyGroceries {
    sources: Source[] = [];
    selected?: Source;
    rows: ReviewLine[] = [];
    rejected: number[] = [];
    server: Line[] = [];
    totals: Ingredient[] = [];
    status = '';
    agreed = false;
    private raw = '';
    private operation?: Change;
    private version = -1;

    constructor(private sync: GrocerySync, readonly destination: string) { this.scan(); }

    private marker(key: string) {
        return key === original ? claimKey : 'recipehub-grocery-claim:' + key;
    }

    private scan() {
        try {
            const account = v2 + this.sync.owner;
            const data = localStorage.getItem(account);
            let claimed = false;
            if (data) {
                try { claimed = !!JSON.parse(data).migrated; }
                catch { this.status = 'invalid'; }
            }
            const candidates = [{ key: account, label: 'account' }, { key: v2 + 'guest', label: 'guest' }];
            if (!claimed) candidates.push({ key: original, label: 'original' });
            this.sources = candidates.filter(({ key }) => {
                const owner = localStorage.getItem(this.marker(key));
                const raw = localStorage.getItem(key);
                if (!raw || owner && owner !== this.sync.owner) return false;
                try {
                    const state = JSON.parse(raw);
                    return (key === original ? state : state.ingredients)?.length !== 0;
                } catch { return true; }
            });
        } catch { this.status = 'invalid'; }
    }

    private snapshot(key: string) {
        return JSON.stringify({ key, raw: localStorage.getItem(key),
            recipes: key === original ? localStorage.getItem(recipes) : undefined });
    }

    // The raw download includes even unsupported fields and unreadable JSON, without auth storage.
    backup(source: Source) {
        this.reset();
        this.selected = source;
        try {
            this.raw = this.snapshot(source.key);
            const url = URL.createObjectURL(new Blob([this.raw], { type: 'application/json' }));
            const link = document.createElement('a');
            link.href = url;
            link.download = 'recipehub-' + source.label + '-backup.json';
            link.click();
            setTimeout(() => URL.revokeObjectURL(url), 30000);
            this.status = 'backedUp';
        } catch { this.status = 'invalid'; }
    }

    reset() {
        this.agreed = false;
        this.operation = this.selected = undefined;
        this.rows = [];
        this.rejected = [];
        this.server = [];
        this.totals = [];
        this.status = '';
    }

    get ready() {
        return this.agreed && this.status === 'review' && this.rows.every(r => !!r.choice)
            && this.rows.some(r => r.choice === 'add') && !this.sync.pending;
    }

    private unchanged(key: string) {
        const owner = localStorage.getItem(this.marker(key));
        return (!owner || owner === this.sync.owner) && this.raw === this.snapshot(key);
    }

    async preview() {
        if (!this.selected || !this.agreed || this.sync.pending) return;
        this.status = 'checking';
        const key = this.selected.key;
        try {
            if (!this.unchanged(key)) throw Error();
            const parsed = JSON.parse(JSON.parse(this.raw).raw);
            const ingredients: Ingredient[] = key === original ? parsed : parsed.ingredients;
            if (!Array.isArray(ingredients)) throw Error();
            const items: Line[] = [];
            this.rejected = [];
            ingredients.forEach((ingredient, i) => {
                if (!supported(ingredient)) {
                    this.rejected.push(i + 1);
                } else items.push(line(ingredient));
            });
            if (!items.length) throw Error();
            const fingerprint = Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',
                new TextEncoder().encode(this.raw))), n => n.toString(16).padStart(2, '0')).join('');
            const identityKey = 'recipehub-snapshot:' + this.sync.owner + ':' + fingerprint;
            const snapshotId = localStorage.getItem(identityKey) || crypto.randomUUID();
            localStorage.setItem(identityKey, snapshotId);
            const op: Change = { kind: 'import', items, snapshotId, operationId: crypto.randomUUID() };
            // Only request a server preview after backup and explicit ownership acknowledgement.
            const result = await this.sync.preview(op);
            if (!this.unchanged(key)) throw Error();
            this.operation = { ...op, digest: result.digest };
            this.version = result.server.version;
            this.server = result.server.items;
            this.rows = items.map((item, index) => {
                const matches = [...this.server, ...items.slice(0, index)].filter(x => overlaps(x, item));
                return { item, overlap: !!matches.length,
                    incompatible: matches.some(x => convertAmount(x.amount, x.amountType, item.amountType) == null),
                    choice: matches.length ? '' : 'add' };
            });
            this.status = result.receipt ? 'already' : 'review';
            this.updateTotals();
        } catch { this.status = 'invalid'; }
    }

    updateTotals() {
        const selected = this.rows.filter(row => row.choice === 'add').map(row => row.item);
        this.totals = consolidate([...this.server, ...selected]);
    }

    confirm() {
        if (!this.ready || !this.operation || !this.selected) return;
        try {
            const key = this.selected.key;
            if (!this.unchanged(key) || this.version !== this.sync.snapshot?.version) throw Error();
            localStorage.setItem(this.marker(key), this.sync.owner);
            const accepted = this.rows.flatMap((r, i) => r.choice === 'add' ? [i] : []);
            if (!this.sync.enqueue({ ...this.operation, accepted, confirmed: true })) throw Error();
            this.status = 'verifying';
        } catch { this.status = 'invalid'; }
    }

    get message() {
        if (this.status === 'verifying' && this.sync.verified.some(r => r.snapshotId === this.operation?.snapshotId)) return 'verified';
        return this.status;
    }
}
