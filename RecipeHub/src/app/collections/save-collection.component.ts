import { Component, Input, inject } from '@angular/core';
import { UserService } from '../shared/services/user.service';
import { CollectionService, CollectionSummary, collectionError } from './collection.service';

@Component({
  selector: 'app-save-collection',
  standalone: false,
  template: `
    @if (user.authStatus$ | async) {
      <button class="bookmark" type="button" [title]="'books.saveTo' | translate"
          [attr.aria-label]="('books.saveTo' | translate) + ' · ' + title"
          (click)="$event.stopPropagation(); open(picker)">
        <svg width="17" height="19" viewBox="0 0 18 21" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round" aria-hidden="true">
          <path d="M3 2h12v17l-6-4-6 4z"/>
        </svg>
      </button>
      <dialog #picker (click)="$event.stopPropagation()" [attr.aria-label]="'books.saveTo' | translate">
        <button type="button" class="bookmark close-picker" (click)="picker.close()" [attr.aria-label]="'books.close' | translate">×</button>
        <h2>{{ 'books.saveTo' | translate }}</h2>
        <p>{{ title }}</p>
        @if (loading) { <p role="status">{{ 'recipe.loading' | translate }}</p> }
        @for (book of books; track book.id) {
          <button type="button" class="choice" [disabled]="busy || saved.includes(book.id)" (click)="add(book)">
            <strong>{{ book.title }}</strong>
            <span>{{ (saved.includes(book.id) ? 'books.saved' : 'books.' + book.visibility) | translate }}</span>
          </button>
        }
        @if (message) { <p aria-live="polite">{{ message | translate }}</p> }
        <a [routerLink]="['/collections']" [queryParams]="{ recipe: recipeId }">{{ 'books.create' | translate }}</a>
      </dialog>
    }
  `,
  styles: [`
    .bookmark { display:inline-grid; place-items:center; width:2.4rem; height:2.4rem; border:1px solid #ccdcd8;
      background:#fffe; color:#155f55; border-radius:50%; font-size:1rem; padding:0; }
    .bookmark:hover,.bookmark:focus-visible { background:#12675b; color:white; }
    dialog { margin:auto; width:min(92vw,26rem); max-height:80dvh; padding:1.5rem; border:0; border-radius:1rem;
      background:var(--recipehub-page-bg,#fff); color:var(--recipehub-text,#172033); text-align:left; overflow-wrap:anywhere; }
    dialog::backdrop { background:#14253988; }
    .close-picker { float:right; font-size:1.5rem; }
    h2 { font-size:1.2rem; padding:.45rem 0; color:inherit; }
    p { margin:.65rem 0; font-size:.95rem; }
    .choice { width:100%; display:flex; align-items:center; justify-content:space-between; gap:1rem; text-align:left;
      padding:.85rem 0; color:inherit; background:none; border:none; border-top:1px solid #99a8bd66; }
    .choice:hover { text-decoration:underline; }
    .choice span { font-size:.85rem; }
  `]
})
export class SaveCollectionComponent {
  @Input({ required: true }) recipeId: string;
  @Input({ required: true }) title: string;
  user = inject(UserService);
  private api = inject(CollectionService);
  books: CollectionSummary[] = [];
  saved: string[] = [];
  message = '';
  busy = false;
  loading = false;

  open(dialog: HTMLDialogElement) {
    dialog.showModal();
    this.message = '';
    this.saved = [];
    this.books = [];
    this.loading = true;
    this.api.mine().subscribe({
      next: books => { this.books = books; this.loading = false; },
      error: () => { this.message = 'books.failed'; this.loading = false; }
    });
  }

  add(book: CollectionSummary) {
    this.busy = true;
    this.api.append(book.id, this.recipeId).subscribe({
      next: () => { this.saved.push(book.id); this.message = 'books.saved'; this.busy = false; },
      error: error => { this.message = collectionError(error); this.busy = false; }
    });
  }
}
