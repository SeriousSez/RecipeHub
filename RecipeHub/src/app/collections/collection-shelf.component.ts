import { Component, Input, inject } from '@angular/core';
import { CollectionService, CollectionSummary } from './collection.service';

@Component({
  selector: 'app-collection-shelf',
  standalone: false,
  template: `
    @for (book of books; track book.id) {
      <a [routerLink]="['/@' + book.owner, 'collections', book.slug]">
        <div class="binding"><app-recipe-image [src]="api.cover(book)" [alt]="book.title" /></div>
        <small>{{ book.recipeCount }} {{ (book.recipeCount === 1 ? 'books.one' : 'books.many') | translate }}</small>
        <h3>{{ book.title }}</h3>
        <p>{{ book.description }}</p>
      </a>
    }
  `,
  styles: [`
    :host { display:grid; grid-template-columns:repeat(auto-fit,minmax(min(100%,260px),1fr)); gap:1.6rem; margin-top:1.25rem; }
    a { text-decoration:none; color:inherit; overflow-wrap:anywhere; }
    .binding { position:relative; overflow:hidden; aspect-ratio:1.62; border-radius:.3rem .9rem .9rem .3rem;
      background:#ceddd0; box-shadow:0 3px 0 #f7f3e8,0 4px 0 #9c9d87,0 9px 18px #3a392117; }
    .binding::after { content:''; position:absolute; inset:0; background:linear-gradient(90deg,#181c1236,transparent 1%,#14161135 2.8%,#fff4 3.2%,transparent 4%); }
    small { display:block; font-size:.69rem; text-transform:uppercase; font-weight:750; letter-spacing:.12em; margin:1.2rem 0 .4rem; }
    h3 { font: bold 1.65rem/1.14 Georgia,serif; color:inherit; margin:0; }
    p { margin:.5rem 0 0; opacity:.84; line-height:1.5; font-size:.95rem; }
    a:hover h3 { text-decoration:underline; text-underline-offset:.2rem; }
  `]
})
export class CollectionShelfComponent {
  @Input() books: CollectionSummary[] = [];
  api = inject(CollectionService);
}
