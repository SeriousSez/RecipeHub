import { HttpClient, HttpHeaders, HttpResponse } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, of } from 'rxjs';
import { map, switchMap, tap } from 'rxjs/operators';
import { ConfigService } from '../shared/utils/config.service';
import { PantryItem } from './pantry-item.interface';

export function pantryKey(type: 'items' | 'ingredients', userId?: string): string {
    return 'recipehub-pantry-' + type + (userId ? ':' + userId : '');
}

export type PantryItemInput = Pick<PantryItem, 'name' | 'amount' | 'amountType'>;

@Injectable({ providedIn: 'root' })
export class PantryService {
    private readonly baseUrl: string;
    private readonly pantryNamesStorageKey = 'recipehub-pantry-ingredients';
    private readonly pantryItemsStorageKey = 'recipehub-pantry-items';

    constructor(private http: HttpClient, configService: ConfigService) {
        this.baseUrl = configService.getApiURI();
    }

    public readDocument(userId: string) {
        return this.http.get<PantryItem[]>(`${this.baseUrl}/account/getpantry?userId=${encodeURIComponent(userId)}`,
            { ...this.httpOptions, observe: 'response' }).pipe(map(response => this.document(response)));
    }

    private document(response: HttpResponse<PantryItem[]>) {
        const tag = response.headers.get('ETag');
        if (!tag || !Array.isArray(response.body)) throw Error('Unreadable pantry response');
        return { items: response.body, tag };
    }

    public updateItems(userId: string, items: PantryItem[], tag: string) {
        return this.http.post<PantryItem[]>(`${this.baseUrl}/account/updatepantry`, { userId, items },
            { headers: this.httpOptions.headers.set('If-Match', tag), observe: 'response' })
            .pipe(map(response => this.document(response)));
    }

    public addItems(items: PantryItemInput[], userId?: string): Observable<PantryItem[]> {
        if (userId) {
            return this.readDocument(userId).pipe(switchMap(({ items: accountItems, tag }) => {
                const pantryItems = this.mergeItems(accountItems, items, true);
                return this.updateItems(userId, pantryItems, tag).pipe(map(doc => doc.items), tap(saved => this.persistLocalItems(saved, userId)));
            }));
        }

        const pantryItems = this.mergeItems(this.getLocalItems(), items);
        this.persistLocalItems(pantryItems);
        return of(pantryItems);
    }

    public consumeItems(items: PantryItemInput[], userId?: string): Observable<PantryItem[]> {
        if (userId) {
            return this.readDocument(userId).pipe(switchMap(({ items: accountItems, tag }) => {
                const pantryItems = this.decrementItems(accountItems, items, true);
                return this.updateItems(userId, pantryItems, tag).pipe(map(doc => doc.items), tap(saved => this.persistLocalItems(saved, userId)));
            }));
        }

        const pantryItems = this.decrementItems(this.getLocalItems(), items);
        this.persistLocalItems(pantryItems);
        return of(pantryItems);
    }

    private mergeItems(pantryItems: PantryItem[], items: PantryItemInput[], account = false): PantryItem[] {
        items.forEach(item => {
            const name = item.name.trim().replace(/\s+/g, ' ');
            if (!name) return;

            // Preserve guest quantity edits. Account additions only combine known, undated lots.
            const existing = pantryItems.find(candidate => candidate.name.toLowerCase() === name.toLowerCase()
                && candidate.amountType.toLowerCase() === item.amountType.toLowerCase()
                && (!account || (!candidate.expirationDate && candidate.amount != null && item.amount != null)));
            if (existing) {
                existing.amount = account ? existing.amount! + item.amount! : item.amount;
            } else {
                pantryItems.push({ id: this.createId(), name, amount: item.amount, amountType: item.amountType, expirationDate: null });
            }
        });

        pantryItems.sort((first, second) => first.name.localeCompare(second.name));
        return pantryItems;
    }

    private decrementItems(pantryItems: PantryItem[], items: PantryItemInput[], account = false): PantryItem[] {
        const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Copenhagen' });
        items.forEach(item => {
            const name = item.name.trim().replace(/\s+/g, ' ');
            const amount = item.amount ?? 0;
            if (!name || amount <= 0) return;

            let remaining = amount;
            const lots = pantryItems.filter(candidate =>
                candidate.name.toLowerCase() === name.toLowerCase() &&
                candidate.amountType.toLowerCase() === item.amountType.toLowerCase() &&
                candidate.amount != null && candidate.amount > 0 &&
                (!account || !candidate.expirationDate || candidate.expirationDate.slice(0, 10) >= today))
                .sort((a, b) => (a.expirationDate || '9999-12-31').localeCompare(b.expirationDate || '9999-12-31'));
            for (const lot of lots) {
                const used = Math.min(remaining, lot.amount!);
                lot.amount = lot.amount! - used;
                remaining -= used;
                if (lot.amount === 0) pantryItems.splice(pantryItems.indexOf(lot), 1);
                if (remaining <= 0) break;
            }
        });

        pantryItems.sort((first, second) => first.name.localeCompare(second.name));
        return pantryItems;
    }

    guestStock(): PantryItem[] {
        try {
            const items = JSON.parse(localStorage.getItem(this.pantryItemsStorageKey) ?? '[]');
            return Array.isArray(items) ? items.filter(p => p && typeof p.name === 'string' && typeof p.amountType === 'string') : [];
        } catch { return []; }
    }

    private getLocalItems(): PantryItem[] {
        const storedItems = localStorage.getItem(this.pantryItemsStorageKey);
        if (storedItems) {
            try { return JSON.parse(storedItems) as PantryItem[]; }
            catch { localStorage.removeItem(this.pantryItemsStorageKey); }
        }

        return (localStorage.getItem(this.pantryNamesStorageKey) ?? '')
            .split(',')
            .map(name => name.trim().replace(/\s+/g, ' '))
            .filter(Boolean)
            .map(name => ({ id: this.createId(), name, amount: null, amountType: 'Piece', expirationDate: null }));
    }

    private persistLocalItems(items: PantryItem[], userId?: string): void {
        const namesKey = pantryKey('ingredients', userId);
        localStorage.setItem(pantryKey('items', userId), JSON.stringify(items));
        const names = items.map(item => item.name).join(', ');
        if (names) localStorage.setItem(namesKey, names);
        else localStorage.removeItem(namesKey);
    }

    private createId(): string {
        return typeof crypto !== 'undefined' && crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
    }

    private get httpOptions(): { headers: HttpHeaders } {
        return { headers: new HttpHeaders({ 'Content-Type': 'application/json', 'Authorization': `Bearer ${localStorage.getItem('authToken') ?? ''}` }) };
    }
}
