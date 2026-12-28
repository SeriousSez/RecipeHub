import { HttpErrorResponse } from '@angular/common/http';
import { fakeAsync, tick } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { GrocerySync, line, Snapshot } from './grocery-sync';
import { LegacyGroceries } from './legacy-groceries';

describe('Authenticated grocery synchronization', () => {
    const oats = { itemId: crypto.randomUUID(), name: 'Breakfast oats', amount: 10.25, amountType: 'Gram',
        created: '2026-12-28', description: '', image: null, stamp: 'original' };
    const snapshot: Snapshot = { listId: 'list', version: 1, items: [oats] };
    const key = 'recipehub-grocery-v3:first';
    let http: { get: jasmine.Spy; post: jasmine.Spy };
    let owner: string;
    let sync: GrocerySync;
    const user = { getUserId: () => owner, isAuthenticated: () => true, groceryToken: (id: string) => id === owner ? 'fixture' : null };
    const open = () => new GrocerySync('first', http as any, '/grocery/list', user as any, () => {});
    const failure = (status: number) => throwError(() => new HttpErrorResponse({ status }));
    beforeEach(() => {
        // A randomized first spec can inherit another suite's guest import.
        localStorage.clear();
        owner = 'first';
        localStorage.setItem(key, JSON.stringify({ owner, snapshot, queue: [] }));
        http = { get: jasmine.createSpy().and.returnValue(of(snapshot)), post: jasmine.createSpy() };
        sync = open();
    });
    afterEach(() => { sync.close(); localStorage.clear(); });

    it('does not retry forbidden changes or apply an earlier login response for the same subject', fakeAsync(() => {
        http.post.and.returnValue(failure(403));
        sync.enqueue({kind:'remove',operationId:'forbidden',ids:[oats.itemId]});
        tick(60000);
        expect(sync.status).toBe('denied');
        expect(http.post.calls.count()).toBe(1);
        const pending = new Subject<any>();
        http.post.and.returnValue(pending);
        sync.refresh();
        localStorage.setItem('authToken','new-login');
        pending.next({operationId:'forbidden',version:2,listId:'list'});
        tick();
        expect(sync.pending).toBe(1);
        expect(http.get).not.toHaveBeenCalled();
    }));

    it('never replaces a readable list with a failed read, and bounds retries', fakeAsync(() => {
        http.get.and.returnValue(failure(503));
        sync.refresh();
        tick(60000);
        expect(http.get.calls.count()).toBe(4);
        expect(sync.status).toBe('failed');
        expect(sync.items).toEqual([oats]);
        http.get.and.returnValue(of({ version: 2, items: null }));
        sync.refresh();
        tick(60000);
        expect(sync.items).toEqual([oats]);
        expect(http.post).not.toHaveBeenCalled();
    }));

    it('does not send credentials or replace cached rows after an account switch', fakeAsync(() => {
        const late = new Subject<Snapshot>();
        http.get.and.returnValue(late);
        sync.refresh();
        owner = 'other';
        late.next({ ...snapshot, version: 3, items: [] });
        tick();
        expect(sync.enqueue({ kind: 'remove', operationId: 'wrong', ids: [oats.itemId] })).toBeFalse();
        expect(JSON.parse(localStorage.getItem(key)!).snapshot.version).toBe(1);
        expect(http.post).not.toHaveBeenCalled();
    }));

    it('keeps a queue across a 401 and never retries it under another login', fakeAsync(() => {
        http.post.and.returnValue(failure(401));
        sync.enqueue({ kind: 'remove', operationId: 'remove', ids: [oats.itemId] });
        tick(5000);
        expect(sync.status).toBe('login');
        sync.close();
        owner = 'other';
        sync = open();
        sync.refresh();
        tick();
        expect(http.post.calls.count()).toBe(1);
        expect(sync.pending).toBe(1);
        owner = 'first';
        http.post.and.returnValue(of({ listId: 'list', version: 2, operationId: 'remove' }));
        http.get.and.returnValue(of({ ...snapshot, version: 2, items: [] }));
        sync.refresh();
        tick();
        expect(sync.pending).toBe(0);
        expect(http.post.calls.mostRecent().args[1].operationId).toBe('remove');
    }));

    it('rejects a corrupt or wrongly scoped queue without modifying storage', () => {
        for (const raw of ['{', '{"owner":"other","queue":[]}', '{"owner":"first","queue":[{}]}']) {
            localStorage.setItem(key, raw);
            const broken = open();
            broken.refresh();
            expect(broken.storageError).toBeTrue();
            expect(localStorage.getItem(key)).toBe(raw);
        }
        expect(http.post).not.toHaveBeenCalled();
    });

    it('never sends photos, translated labels or client ownership in additions', () => {
        const row = line({ ...oats, displayName: 'Havregryn', image: { url: 'data:image/png;base64,abc' } as any });
        expect(row.image).toBeNull();
        expect(row.displayName).toBeUndefined();
        expect(Object.keys(row)).not.toContain('userId');
    });

    it('retains the exact operation after a missing acknowledgement and quota failure', fakeAsync(() => {
        const op = { kind: 'transfer' as const, ids: [oats.itemId], operationId: 'purchase' };
        http.post.and.returnValues(failure(0), of({ operationId: 'purchase', listId: 'list', version: 2 }));
        http.get.and.returnValue(of({ ...snapshot, version: 2, items: [] }));
        sync.enqueue(op);
        tick();
        expect(sync.items).toEqual([oats]);
        spyOn(Storage.prototype,'setItem').and.throwError('quota');
        tick(1000);
        expect(sync.storageError).toBeTrue();
        expect(JSON.parse(localStorage.getItem(key)!).queue[0].change).toEqual(op);
        expect(http.post.calls.allArgs().map(args => args[1])).toEqual([op, op]);
    }));

    it('requires an explicit choice for a stale edit and uses the latest version on retry', fakeAsync(() => {
        const edit = { kind: 'edit' as const, items: [{ ...oats, amount: 20 }], operationId: 'mine' };
        http.post.and.returnValues(failure(412), of({ operationId: 'mine', listId: 'list', version: 3 }));
        http.get.and.returnValues(of({ ...snapshot, version: 2, items: [{ ...oats, stamp: 'other', amount: 12 }] }),
            of({ ...snapshot, version: 3, items: [{ ...oats, stamp: 'mine', amount: 20 }] }));
        sync.enqueue(edit);
        tick();
        expect(sync.remote[0].amount).toBe(12);
        expect(sync.local[0].amount).toBe(20);
        expect(http.post.calls.count()).toBe(1);
        sync.resolve(true);
        tick();
        expect(http.post.calls.mostRecent().args[2].headers.get('If-Match')).toBe('"list:2"');
        expect(sync.status).toBe('saved');
        expect(sync.items[0].amount).toBe(20);
    }));

    it('rebases an offline addition over an assistant week without replacing either source', fakeAsync(() => {
        const planner = { ...oats, itemId:crypto.randomUUID(), stamp:'assistant', sourceWeek:'2027-01-04' };
        const manual = { ...oats, itemId:crypto.randomUUID(), stamp:'mine', name:'Manual' };
        http.post.and.returnValues(failure(412), of({ operationId:'mine', listId:'list', version:3 }));
        http.get.and.returnValues(of({ ...snapshot, version:2, items:[oats,planner] }),
            of({ ...snapshot, version:3, items:[oats,planner,manual] }));
        sync.enqueue({kind:'add', items:[manual], operationId:'mine'});
        tick();
        expect(http.post.calls.mostRecent().args[2].headers.get('If-Match')).toBe('"list:2"');
        expect(sync.pending).toBe(0);
        expect(sync.items.map(x => x.itemId)).toEqual([oats.itemId, planner.itemId, manual.itemId]);
    }));

    it('prefers a v2 receipt over the unowned list and never combines the guest snapshot', () => {
        localStorage.setItem('recipehub-grocery-ingredients', JSON.stringify([oats]));
        localStorage.setItem('recipehub-grocery-v2:first', JSON.stringify({ ingredients: [oats], migrated: true }));
        localStorage.setItem('recipehub-grocery-v2:guest', JSON.stringify({ ingredients: [oats] }));
        const review = new LegacyGroceries(sync, 'first');
        expect(review.sources.map(s => s.label)).toEqual(['account','guest']);
        expect(http.post).not.toHaveBeenCalled();
    });

    it('quarantines bad lines, requires an overlap decision and refuses changed originals', async () => {
        spyOn(HTMLAnchorElement.prototype,'click');
        const legacyKey = 'recipehub-grocery-ingredients';
        localStorage.setItem(legacyKey, JSON.stringify([{ ...oats, amountType: 'Liter' }, { amount: -1 }, { ...oats, name: 'Snack' }]));
        const review = new LegacyGroceries(sync, 'first');
        review.backup(review.sources.find(source => source.key === legacyKey)!);
        await review.preview();
        expect(http.post).not.toHaveBeenCalled();
        review.agreed = true;
        http.post.and.returnValue(of({ digest: 'digest', server: snapshot }));
        await review.preview();
        expect(review.rejected).toEqual([2]);
        expect(review.rows[0].incompatible).toBeTrue();
        expect(review.ready).toBeFalse();
        review.rows[0].choice = 'skip';
        expect(review.ready).toBeTrue();
        localStorage.setItem(legacyKey, JSON.stringify([oats]));
        review.confirm();
        expect(review.status).toBe('invalid');
        expect(http.post.calls.count()).toBe(1);
        expect(sync.pending).toBe(0);
    });
});
