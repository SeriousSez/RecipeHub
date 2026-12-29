import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { firstValueFrom, timeout } from 'rxjs';
import { Ingredient } from '../../recipe/models/ingredient.interface';
import { UserService } from './user.service';

export type Line = Ingredient & { itemId: string; source?:string };
export interface Snapshot { listId?: string; version: number; items: Line[]; }
export interface Change {
    kind: 'add' | 'week' | 'edit' | 'remove' | 'transfer' | 'import';
    operationId: string;
    items?: Line[];
    ids?: string[];
    week?: string;
    end?: string;
    snapshotId?: string;
    digest?: string;
    accepted?: number[];
    confirmed?: boolean;
}
interface Receipt {
    operationId: string; version: number; listId: string;
    snapshotId?: string; digest?: string; accepted?: number[];
}
interface Pending { change: Change; before: Line[]; }
interface Cache {
    owner: string;
    snapshot?: Snapshot;
    queue: Pending[];
    conflict?: boolean;
    rejected?: boolean;
    verified?: Receipt[];
}

export function validIngredient(i: Ingredient): boolean {
    return !!i && typeof i.name === 'string' && !!i.name.trim() && i.name.length <= 200 &&
        typeof i.amountType === 'string' && !!i.amountType.trim() && i.amountType.length <= 48 &&
        !/[\x00-\x1f]/.test(i.name + i.amountType) && Number.isFinite(i.amount) && i.amount > 0 && i.amount <= 1e9;
}

// Whitelist the wire representation. Never put photos, credentials or UI translations in the queue.
export function line(i: Ingredient, itemId = crypto.randomUUID() as string): Line {
    const { id, name, amount, amountType, description, category, sourceRecipeId, sourceRecipeTitle,
        sourceRecipeCreator, recipeIngredientId, sourceWeek, occurrences } = i;
    return { itemId, id, name, amount: +amount.toFixed(12), amountType, description: description ?? '', category,
        sourceRecipeId, sourceRecipeTitle, sourceRecipeCreator, recipeIngredientId, sourceWeek, occurrences,
        created: i.created || new Date().toISOString(), image: null };
}

function checkSnapshot(data: Snapshot): Snapshot {
    if (!Number.isSafeInteger(data?.version) || data.version < 0 || (data.version > 0 && !data.listId) ||
        (data.version === 0 && (data.listId || data.items?.length)) ||
        !Array.isArray(data.items) || data.items.some(x => !validIngredient(x) || !x.itemId || !x.stamp) ||
        new Set(data.items.map(x => x.itemId)).size !== data.items.length) throw Error('Invalid grocery response');
    return data;
}

function relevant(items: Line[], op: Change): Line[] {
    if (op.kind === 'week') return items.filter(i => op.end && i.occurrences?.length
        ? i.occurrences.some(o => o.date >= op.week! && o.date <= op.end!)
        : i.sourceWeek === op.week);
    if (op.kind === 'add') {
        const recipes = new Set(op.items?.map(i => i.sourceRecipeId).filter(Boolean));
        return items.filter(i => !i.sourceWeek && recipes.has(i.sourceRecipeId));
    }
    const ids = new Set(op.ids ?? op.items?.map(i => i.itemId));
    return items.filter(i => ids.has(i.itemId));
}

function sameRows(a: Line[], b: Line[]) {
    const stamps = new Map(a.map(i => [i.itemId, i.stamp]));
    return a.length === b.length && b.every(i => stamps.has(i.itemId) && stamps.get(i.itemId) === i.stamp);
}

function project(items: Line[], pending: Pending): Line[] {
    const op = pending.change;
    // Keep transfers visible until confirmed. A failed transfer must never look purchased.
    if (op.kind === 'transfer' || op.kind === 'import') return items;
    const additions = (op.items ?? []).map(i => ({ ...i, stamp: op.operationId }));
    if (op.kind === 'add') return [...items, ...additions];
    if (op.kind === 'edit') return items.map(i => i.itemId === additions[0].itemId ? additions[0] : i);
    // Until the server returns the exact split, show prorated manual imports and
    // leave protected planner lines intact. A stale snapshot still requires a rebase.
    if (op.kind === 'week' && op.end) {
        const kept = items.flatMap(i => {
            if (!pending.before.some(row => row.itemId === i.itemId)) return [i];
            if (i.source === 'planner') return [i];
            const dates = i.occurrences ?? [];
            const occurrences = dates.filter(o => o.date < op.week! || o.date > op.end!);
            if (!occurrences.length) return [];
            const servings = (rows:typeof dates) => rows.reduce((sum,o) => sum + o.servings,0);
            return [{...i,amount:i.amount * servings(occurrences) / servings(dates),occurrences}];
        });
        return [...kept,...additions];
    }
    const remove = new Set(pending.before.map(i => i.itemId));
    return [...items.filter(i => !remove.has(i.itemId)), ...additions];
}

export class GrocerySync {
    readonly key: string;
    private state: Cache;
    private readonly session = localStorage.getItem('authToken');
    private revision: string | null = null;
    private running = false;
    private resumed = false;
    private disposed = false;
    private retry?: ReturnType<typeof setTimeout>;
    private attempts = 0;
    status = 'syncing';
    storageError = false;

    constructor(readonly owner: string, private http: HttpClient, private url: string,
        private user: UserService, private notify: () => void) {
        this.key = 'recipehub-grocery-v3:' + owner;
        this.state = { owner, queue: [] };
        try {
            this.revision = localStorage.getItem(this.key);
            if (this.revision !== null) {
                const state: Cache = JSON.parse(this.revision);
                if (state.owner !== owner || !Array.isArray(state.queue) ||
                    !Array.isArray(state.verified ?? []) || (!state.snapshot && !state.queue.length)) throw Error();
                if (state.snapshot) checkSnapshot(state.snapshot);
                for (const { change, before } of state.queue) {
                    if (!change?.operationId || !Array.isArray(before) || before.some(i => !validIngredient(i)) ||
                        !['add','week','edit','remove','transfer','import'].includes(change.kind) ||
                        (change.items ?? []).some(i => !validIngredient(i) || !i.itemId) ||
                        (['add','week','edit','import'].includes(change.kind) && !change.items?.length) ||
                        (['transfer','remove'].includes(change.kind) &&
                            (!Array.isArray(change.ids) || !change.ids.length || change.ids.length !== before.length ||
                             before.some(i => !change.ids?.includes(i.itemId)))) ||
                        (change.kind === 'import' && (!change.confirmed || !change.accepted?.length || !change.snapshotId))) throw Error();
                }
                this.state = state;
            }
        } catch { this.storageError = true; }
        this.resumed = this.pending === 0;
    }

    get known() { return !!this.state.snapshot; }
    get snapshot() { return this.state.snapshot; }
    get pending() { return this.state.queue.length; }
    get items() { return this.state.queue.reduce(project, this.snapshot?.items ?? []); }
    get conflict() { return this.state.conflict ? this.state.queue[0]?.change : undefined; }
    get rejected() { return this.state.rejected ? this.state.queue[0]?.change : undefined; }
    get remote() { return this.conflict ? relevant(this.snapshot?.items ?? [], this.conflict) : []; }
    get local() { return this.conflict?.items ?? this.state.queue[0]?.before ?? []; }
    get transferring() { return this.state.queue.some(p => p.change.kind === 'transfer'); }
    get importing() { return this.state.queue.some(p => p.change.kind === 'import'); }
    get verified() { return this.state.verified ?? []; }
    get canApply() {
        return this.conflict && ['edit', 'remove', 'week', 'transfer'].includes(this.conflict.kind) &&
            (this.conflict.kind === 'week' || this.remote.length === this.state.queue[0].before.length);
    }

    close() { this.disposed = true; clearTimeout(this.retry); }
    private active() { return !this.disposed && this.session === localStorage.getItem('authToken') && this.owner === this.user.getUserId() && this.user.isAuthenticated?.() !== false; }
    private headers() {
        const token = this.user.groceryToken?.(this.owner);
        if (!this.active() || !token) throw new HttpErrorResponse({ status: 401 });
        return new HttpHeaders({ Authorization: 'Bearer ' + token });
    }

    private store(next: Cache) {
        if (!this.active() || this.storageError) return false;
        try {
            if (localStorage.getItem(this.key) !== this.revision) throw Error('Another tab changed the list');
            const value = JSON.stringify(next);
            localStorage.setItem(this.key, value);
            this.revision = value;
            this.state = next;
        } catch {
            this.storageError = true;
            return false;
        }
        this.notify();
        return true;
    }

    enqueue(change: Change) {
        if (this.conflict || this.rejected || this.importing || this.transferring && change.kind === 'transfer' ||
            (change.items ?? []).some(i => !validIngredient(i))) return false;
        const before = relevant(this.items, change);
        if (change.ids && change.ids.length !== before.length || change.kind === 'edit' && before.length !== 1) return false;
        if (!this.store({ ...this.state, queue: [...this.state.queue, { change, before }] })) return false;
        this.refresh();
        return true;
    }

    resolve(apply: boolean) {
        if (this.running) return;
        if ((!this.conflict && !this.rejected) || apply && !this.canApply) return;
        const queue = this.state.queue.slice(1);
        if (apply && this.conflict) queue.unshift({ change: this.conflict, before: this.remote });
        if (this.store({ ...this.state, conflict: false, rejected: false, queue })) this.refresh();
    }

    async preview(change: Change) {
        const result = await firstValueFrom(this.http.post<{ server: Snapshot; digest: string; receipt?: Receipt }>(
            this.url + '/preview', change, { headers: this.headers() }).pipe(timeout(15000)));
        if (!this.active() || this.pending || !result.digest || result.server.version < (this.snapshot?.version ?? 0)) throw Error('Preview expired');
        if (!this.store({ ...this.state, snapshot: checkSnapshot(result.server) })) throw Error('Storage unavailable');
        return result;
    }

    private async read(conditional = false) {
        let headers = this.headers();
        if (conditional && this.known) headers = headers.set('If-None-Match', this.tag());
        try {
            const data = checkSnapshot(await firstValueFrom(this.http.get<Snapshot>(this.url, { headers }).pipe(timeout(15000))));
            if (data.version < (this.snapshot?.version ?? 0)) throw Error('Stale response');
            return data;
        } catch (e) {
            if (conditional && e instanceof HttpErrorResponse && e.status === 304 && this.snapshot) return this.snapshot;
            throw e;
        }
    }

    private tag() {
        return this.snapshot?.listId ? '"' + this.snapshot.listId + ':' + this.snapshot.version + '"' : '"0"';
    }

    refresh = () => {
        this.attempts = 0;
        clearTimeout(this.retry);
        void this.flush();
    };

    private async flush() {
        if (this.running || !this.active() || this.storageError) return;
        if (this.rejected) { this.status = 'failed'; return; }
        if (this.conflict) { this.status = 'conflict'; return; }
        if (!navigator.onLine) { this.status = 'offline'; return; }
        this.running = true;
        this.status = 'syncing';
        try {
            if (!this.pending) {
                const snapshot = await this.read(true);
                if (!this.active()) return;
                if (snapshot !== this.snapshot && !this.store({ ...this.state, snapshot })) return;
            }
            // A restored queue may already have committed. Verify access before
            // replay, retaining its original tag so the receipt wins over a conflict.
            if (!this.resumed && this.pending) await this.read(true);
            this.resumed = true;
            let rebases = 0;
            while (this.active() && this.pending) {
                const { change, before } = this.state.queue[0];
                const live = relevant(this.snapshot?.items ?? [], change);
                if (!sameRows(before, live)) {
                    this.store({ ...this.state, conflict: true });
                    this.status = 'conflict';
                    return;
                }
                let receipt: Receipt;
                try {
                    const headers = this.headers().set('If-Match', this.tag());
                    receipt = await firstValueFrom(this.http.post<Receipt>(this.url + '/changes', change, { headers }).pipe(timeout(15000)));
                } catch (e) {
                    if (e instanceof HttpErrorResponse && ([400, 409, 413].includes(e.status) ||
                        e.status === 404 && e.error?.code === 'item_missing')) {
                        this.store({ ...this.state, rejected: true });
                    }
                    if (!(e instanceof HttpErrorResponse) || e.status !== 412 || ++rebases > 3) throw e;
                    const snapshot = await this.read();
                    const conflict = change.kind === 'import' || !sameRows(before, relevant(snapshot.items, change));
                    if (!this.store({ ...this.state, snapshot, conflict })) return;
                    if (conflict) { this.status = 'conflict'; return; }
                    continue;
                }
                // A receipt alone never replaces the acknowledged snapshot. If the read fails,
                // keep the exact operation and retry it, even after a reload or lost response.
                if (!this.active()) return;
                const snapshot = await this.read();
                if (receipt?.listId !== snapshot.listId || !Number.isSafeInteger(receipt.version) ||
                    receipt.version <= 0 || receipt.version > snapshot.version) throw Error('Invalid receipt');
                if (receipt.operationId !== change.operationId && change.kind !== 'import') throw Error('Invalid receipt');
                let verified = this.verified;
                if (change.kind === 'import') {
                    if (receipt.digest !== change.digest || receipt.snapshotId !== change.snapshotId ||
                        JSON.stringify(receipt.accepted) !== JSON.stringify(change.accepted) ||
                        !change.accepted!.every(index => {
                            const expected = change.items![index];
                            const row = snapshot.items.find(x => x.itemId === expected.itemId);
                            return row?.snapshotId === change.snapshotId && row?.lineNumber === index &&
                                row.name === expected.name && row.amount === expected.amount && row.amountType === expected.amountType;
                        })) {
                        // Another device may already have imported this content, or edited the
                        // accepted rows. Never replay as a fresh import or claim verification.
                        this.store({ ...this.state, snapshot, conflict: true });
                        this.status = 'conflict';
                        return;
                    }
                    verified = [...verified, receipt];
                }
                if (!this.store({ owner: this.owner, snapshot, verified, queue: this.state.queue.slice(1) })) return;
                rebases = 0;
            }
            this.status = 'saved';
        } catch (error) {
            if (!this.active()) return;
            const status = error instanceof HttpErrorResponse ? error.status : 0;
            if (status === 403) { this.status = 'denied'; return; }
            this.status = !navigator.onLine ? 'offline' : status === 401 ? 'login' : this.transferring ? 'transferFailed' : 'failed';
            if (navigator.onLine && (status === 0 || status >= 500 || status === 429) && this.attempts < 3) {
                this.retry = setTimeout(() => void this.flush(), 1000 * 2 ** this.attempts++);
            }
        } finally { this.running = false; }
    }
}
