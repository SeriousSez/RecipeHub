import { Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslateModule } from '@ngx-translate/core';
import { CollectionService, CollectionSummary } from './collection.service';

@Component({
  selector: 'app-featured-editor',
  imports: [RouterLink, TranslateModule],
  template: `
    <h2>{{ 'books.featured' | translate }}</h2>
    <p>{{ 'books.featureHint' | translate }}</p>
    <fieldset [disabled]="busy" [attr.aria-label]="'books.featured' | translate">
    @for (book of ordered; track book.id; let i = $index) {
      <div>
        <label><input type="checkbox" checked (change)="toggle(book)"> {{ i + 1 }}. {{ book.title }}</label>
        <button type="button" class="btn btn-outline-secondary" (click)="move(i,-1)" [disabled]="$first"
          [attr.aria-label]="('books.up' | translate) + ' ' + book.title">↑</button>
        <button type="button" class="btn btn-outline-secondary" (click)="move(i,1)" [disabled]="$last"
          [attr.aria-label]="('books.down' | translate) + ' ' + book.title">↓</button>
      </div>
    }
    @for (book of books; track book.id) {
      @if (!ordered.includes(book)) {
        <div><label><input type="checkbox" (change)="toggle(book)"> {{ book.title }}</label></div>
      }
    }
    <div>
      @if (books.length) {
        <button type="button" class="btn btn-primary" [disabled]="busy" (click)="save()">{{ 'books.saveFeatured' | translate }}</button>
      }
      <a routerLink="/collections">{{ 'books.mine' | translate }}</a>
      @if (message) { <span role="status">{{ message | translate }}</span> }
    </div>
    </fieldset>
  `,
  styles: [`
    :host { display:block; margin-top:1rem; padding-top:1rem; border-top:1px solid #8795a744; }
    fieldset { border:none; margin:0; padding:0; min-width:0; }
    h2 { font-size:1.3rem; color:inherit; }
    button { background:var(--recipehub-page-bg,#fff); color:inherit; border:1px solid #8795a788; border-radius:.6rem; padding:.55rem .8rem; cursor:pointer; }
    button:disabled { opacity:.45; }
    .btn-primary { background:#12665b; color:white; }
    a { color:inherit; }
    div { display:flex; flex-wrap:wrap; align-items:center; gap:.6rem; padding:.55rem 0; }
    label { flex:1; margin:0; cursor:pointer; overflow-wrap:anywhere; }
    input { accent-color:#166859; width:1rem; height:1rem; vertical-align:middle; }
  `]
})
export class FeaturedEditorComponent implements OnInit {
  @Output() saved = new EventEmitter<void>();
  private api = inject(CollectionService);
  books: CollectionSummary[] = [];
  ordered: CollectionSummary[] = [];
  busy = false;
  message = '';

  ngOnInit() {
    this.api.mine().subscribe({
      next: all => {
        this.books = all.filter(book => book.visibility === 'public');
        this.ordered = this.books.filter(book => book.featuredPosition != null)
          .sort((a,b) => a.featuredPosition! - b.featuredPosition!);
      },
      error: () => this.message = 'books.failed'
    });
  }

  toggle(book: CollectionSummary) {
    this.message = '';
    if (this.ordered.includes(book)) this.ordered = this.ordered.filter(b => b !== book);
    else this.ordered.push(book);
  }

  move(index: number, step: number) {
    this.message = '';
    this.ordered.splice(index + step, 0, this.ordered.splice(index, 1)[0]);
  }

  save() {
    this.busy = true;
    this.api.feature(this.ordered.map(book => book.id)).subscribe({
      next: () => { this.message = 'books.saved'; this.busy = false; this.saved.emit(); },
      error: () => { this.message = 'books.failed'; this.busy = false; }
    });
  }
}
