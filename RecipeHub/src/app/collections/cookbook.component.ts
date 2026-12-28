import { Component, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslateService } from '@ngx-translate/core';
import { Observable, catchError, combineLatest, map, of, startWith, switchMap } from 'rxjs';
import { SharedModule } from '../shared/modules/shared.module';
import { UtilityService } from '../shared/utils/utility.service';
import { CollectionPage, CollectionService, CollectionSummary } from './collection.service';

@Component({
  selector: 'app-cookbook',
  imports: [SharedModule, RouterLink],
  templateUrl: './cookbook.component.html',
  styleUrl: './cookbook.component.css'
})
export class CookbookComponent {
  api = inject(CollectionService);
  utility = inject(UtilityService);
  page?: CollectionPage;
  books?: CollectionSummary[];
  owner = '';
  list = false;
  failed = false;
  copied = false;
  manual = '';

  constructor() {
    combineLatest([inject(ActivatedRoute).paramMap, inject(TranslateService).onLangChange.pipe(startWith(null))])
      .pipe(switchMap(([params]) => {
        this.owner = params.get('username')!;
        this.failed = this.copied = false;
        this.manual = '';
        this.page = this.books = undefined;
        const slug = params.get('slug');
        const request: Observable<{ page?: CollectionPage; books?: CollectionSummary[] }> = slug
          ? this.api.read(this.owner, slug).pipe(map(page => ({ page, books: undefined })))
          : this.api.publicList(this.owner).pipe(map(books => ({ books, page: undefined })));
        return request.pipe(catchError(() => of(null)));
      }), takeUntilDestroyed())
      .subscribe(result => {
        if (!result || (result.page && (result.page.schemaVersion !== 1 ||
            result.page.blocks[0]?.type !== 'recipeGrid' || result.page.blocks[0]?.version !== 1))) {
          this.failed = true;
          return;
        }
        this.page = result.page;
        this.books = result.books;
      });
  }

  async share() {
    const url = location.origin + location.pathname;
    try {
      if (navigator.share) await navigator.share({ title: this.page?.collection.title, url });
      else { await navigator.clipboard.writeText(url); this.copied = true; }
    } catch (error) {
      if ((error as Error).name !== 'AbortError') this.manual = url;
    }
  }
}
