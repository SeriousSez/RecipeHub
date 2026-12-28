import { HttpClient, HttpHeaders, HttpResponse } from '@angular/common/http';
import { of } from 'rxjs';
import { ConfigService } from '../shared/utils/config.service';
import { PantryItem } from './pantry-item.interface';
import { PantryService } from './pantry.service';

const response = (body: any[]) => of(new HttpResponse({ body, headers: new HttpHeaders({ ETag: '"pantry-version"' }) }));

describe('PantryService', () => {
    let http: jasmine.SpyObj<HttpClient>;
    let service: PantryService;

    beforeEach(() => {
        localStorage.clear();
        http = jasmine.createSpyObj<HttpClient>('HttpClient', ['get', 'post']);
        service = new PantryService(http, { getApiURI: () => '/api' } as ConfigService);
    });

    it('adds grocery items locally and updates matching quantities without losing expiry dates', () => {
        localStorage.setItem('recipehub-pantry-items', JSON.stringify([
            { id: 'milk-id', name: 'Milk', amount: 1, amountType: 'Liter', expirationDate: '2026-08-30' }
        ]));

        let result: PantryItem[] = [];
        service.addItems([
            { name: ' milk ', amount: 2, amountType: 'Liter' },
            { name: 'Eggs', amount: 6, amountType: 'Piece' }
        ]).subscribe(items => result = items);

        expect(result.length).toBe(2);
        expect(result.find(item => item.name === 'Milk')).toEqual({ id: 'milk-id', name: 'Milk', amount: 2, amountType: 'Liter', expirationDate: '2026-08-30' });
        expect(localStorage.getItem('recipehub-pantry-ingredients')).toBe('Eggs, Milk');
    });

    it('never sends a shared browser cache to an empty account pantry', () => {
        localStorage.setItem('recipehub-pantry-ingredients', 'Old pantry');
        http.get.and.returnValue(response([]));
        http.post.and.returnValue(response([{ name: 'Milk' }]));
        service.addItems([{ name: 'Milk', amount: 1, amountType: 'Liter' }], 'new').subscribe();
        expect((http.post.calls.mostRecent().args[1] as any).items.length).toBe(1);
        expect(localStorage.getItem('recipehub-pantry-ingredients')).toBe('Old pantry');
        expect(localStorage.getItem('recipehub-pantry-ingredients:new')).toBe('Milk');
    });

    it('merges authenticated additions with account pantry items before updating', () => {
        http.get.and.returnValue(response([
            { id: 'flour-id', name: 'Flour', amount: 1, amountType: 'Kilogram', expirationDate: null }
        ]));
        http.post.and.returnValue(response([]));

        service.addItems([{ name: 'Eggs', amount: 6, amountType: 'Piece' }], 'user-id').subscribe();

        const update = http.post.calls.mostRecent();
        expect((update.args[2]!.headers as HttpHeaders).get('If-Match')).toBe('"pantry-version"');
        expect(update.args[0]).toBe('/api/account/updatepantry');
        const updateBody = update.args[1] as { items: PantryItem[] };
        expect(updateBody.items.map(item => item.name)).toEqual(['Eggs', 'Flour']);
    });

    it('preserves legacy pantry names when adding the first structured item', () => {
        localStorage.setItem('recipehub-pantry-ingredients', 'Spinach, Tomatoes');

        service.addItems([{ name: 'Eggs', amount: 6, amountType: 'Piece' }]).subscribe();

        const storedItems = JSON.parse(localStorage.getItem('recipehub-pantry-items') ?? '[]') as PantryItem[];
        expect(storedItems.map(item => item.name)).toEqual(['Eggs', 'Spinach', 'Tomatoes']);
    });

    it('consumes matching local pantry quantities and removes depleted items', () => {
        localStorage.setItem('recipehub-pantry-items', JSON.stringify([
            { id: 'flour-id', name: 'Flour', amount: 500, amountType: 'Gram', expirationDate: null },
            { id: 'egg-id', name: 'Eggs', amount: 2, amountType: 'Piece', expirationDate: '2026-08-30' }
        ]));

        let result: PantryItem[] = [];
        service.consumeItems([
            { name: 'flour', amount: 200, amountType: 'Gram' },
            { name: 'Eggs', amount: 2, amountType: 'Piece' }
        ]).subscribe(items => result = items);

        expect(result).toEqual([{ id: 'flour-id', name: 'Flour', amount: 300, amountType: 'Gram', expirationDate: null }]);
        expect(localStorage.getItem('recipehub-pantry-ingredients')).toBe('Flour');
    });

    it('respects account stock, dates, unknown quantities and units across additions and consumption', () => {
        const lot = (id: string, amount: number | null, expirationDate: string | null = null, amountType = 'Gram') =>
            ({ id, name: 'Rice', amount, amountType, expirationDate });
        const stock = [lot('unknown', null), lot('old', 1, '2000-01-01'), lot('other', 3, null, 'Cup'),
            lot('loose', 20), lot('dated', 12, '2099-01-01')];
        http.get.and.returnValue(response(stock));
        http.post.and.returnValue(response([]));
        const amounts = () => (http.post.calls.mostRecent().args[1] as {items: PantryItem[]}).items.map(i => i.amount);
        service.addItems([lot('a', 5)], 'user-id').subscribe();
        expect(amounts()).toEqual([null, 1, 3, 25, 12]);
        service.consumeItems([lot('b', 15)], 'user-id').subscribe();
        expect(amounts()).toEqual([null, 1, 3, 22]);
    });

    it('consumes authenticated pantry items before updating the account pantry', () => {
        http.get.and.returnValue(response([
            { id: 'rice-id', name: 'Rice', amount: 1, amountType: 'Kilogram', expirationDate: null }
        ]));
        http.post.and.returnValue(response([]));

        service.consumeItems([{ name: 'Rice', amount: 250, amountType: 'Gram' }], 'user-id').subscribe();

        const update = http.post.calls.mostRecent();
        const updateBody = update.args[1] as { items: PantryItem[] };
        expect(updateBody.items).toEqual([{ id: 'rice-id', name: 'Rice', amount: 1, amountType: 'Kilogram', expirationDate: null }]);
    });
});
