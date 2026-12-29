import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { TranslateService } from '@ngx-translate/core';
import { Subscription, finalize } from 'rxjs';
import { SharedModule } from '../shared/modules/shared.module';
import { UserService } from '../shared/services/user.service';
import { RecipeService } from '../recipe/services/recipe.service';
import { CollectionCard, CollectionEdit, CollectionPage, CollectionService, CollectionSummary,
  collectionError, collectionSlug } from './collection.service';

@Component({
  selector: 'app-collections',
  imports: [DatePipe, FormsModule, RouterLink, SharedModule],
  templateUrl: './workspace.component.html',
  styleUrl: './workspace.component.css'
})
export class WorkspaceComponent implements OnInit, OnDestroy {
  api = inject(CollectionService);
  private recipeApi = inject(RecipeService);
  private translate = inject(TranslateService);
  private route = inject(ActivatedRoute);
  private users = inject(UserService);
  private router = inject(Router);
  owner = this.users.getUserName();

  constructor() {
    this.users.authStatus$.pipe(takeUntilDestroyed()).subscribe(active => {
      if (!active) {
        this.reset();
        this.books = [];
        this.router.navigate(['/login']);
      }
    });
  }
  books: CollectionSummary[] = [];
  editing?: CollectionSummary;
  draft?: CollectionEdit;
  preview = '';
  ordered: CollectionCard[] = [];
  selected = new Map<string, CollectionCard>();
  results: CollectionCard[] = [];
  search = '';
  scope = 'all';
  busy = false;
  finding = false;
  reading = false;
  more = false;
  confirming = false;
  error = '';
  message = '';
  dragged = -1;
  customSlug = false;
  private searchRequest?: Subscription;
  private timer?: ReturnType<typeof setTimeout>;
  private upload?: FileReader;

  ngOnInit() {
    this.refresh();
    const recipe = this.route.snapshot.queryParamMap.get('recipe');
    if (recipe) {
      this.create();
      const draft = this.draft;
      this.recipeApi.getRecipes().subscribe({
        next: all => {
          if (draft !== this.draft) return;
          const item = all.find(r => r.id === recipe);
          if (!item) { this.error = 'books.unavailable'; return; }
          if (this.draft && !this.contains(item.id))
            this.ordered.push({ id: item.id, title: item.title, creator: item.creator, creatorPublic: item.creatorPublic, hasPhoto: !!item.image?.url });
        },
        error: () => this.error = 'books.failed'
      });
    }
  }

  ngOnDestroy() { this.cancelPending(); }

  private cancelPending() {
    clearTimeout(this.timer);
    this.searchRequest?.unsubscribe();
    this.upload?.abort();
    this.reading = this.finding = false;
  }

  refresh() {
    this.busy = true;
    this.api.mine().pipe(finalize(() => this.busy = false)).subscribe({
      next: books => this.books = books, error: () => this.error = 'books.failed'
    });
  }

  reset() {
    this.cancelPending();
    this.editing = this.draft = undefined;
    this.ordered = this.results = [];
    this.selected.clear();
    this.customSlug = this.confirming = false;
    this.scope = 'all';
    this.search = this.preview = this.message = this.error = '';
    window.scrollTo(0, 0);
  }

  create() {
    this.reset();
    this.draft = { title: '', slug: '', visibility: 'private', description: '', introduction: '', recipeIds: [] };
    this.find();
  }

  open(book: CollectionSummary, copy = false) {
    this.busy = true;
    this.api.get(book.id).pipe(finalize(() => this.busy = false)).subscribe({
      next: page => this.populate(page, copy), error: () => this.error = 'books.failed'
    });
  }

  private populate(page: CollectionPage, copy: boolean) {
    this.reset();
    const book = page.collection;
    this.editing = copy ? undefined : book;
    this.customSlug = !copy;
    const suffix = this.translate.instant('books.copySuffix');
    const title = copy ? book.title.slice(0, 94) + ' ' + suffix : book.title;
    this.draft = { title, slug: copy ? collectionSlug(title) : book.slug, description: book.description,
      visibility: copy ? 'private' : book.visibility, introduction: page.introduction, recipeIds: [],
      version: this.editing?.version, cover: copy ? page.cover : undefined };
    this.ordered = page.blocks[0].recipes;
    if (page.cover) this.preview = 'data:image/jpeg;base64,' + page.cover;
    this.find();
  }

  updateTitle(value: string) {
    if (!this.customSlug) this.draft!.slug = collectionSlug(value);
  }

  changeCover(file?: File) {
    if (!file) return;
    this.error = '';
    if (file.size > 3 * 1024 * 1024 || !['image/png', 'image/jpeg'].includes(file.type)) {
      this.error = 'books.image';
      return;
    }
    const reader = this.upload = new FileReader();
    this.reading = true;
    reader.onload = () => {
      this.preview = String(reader.result);
      this.draft!.cover = this.preview.split(',')[1];
      this.draft!.removeCover = false;
      this.reading = false;
    };
    reader.onerror = () => { this.reading = false; this.error = 'books.image'; };
    reader.readAsDataURL(file);
  }

  clearCover() {
    this.preview = '';
    this.draft!.cover = undefined;
    this.draft!.removeCover = true;
  }

  find(append = false) {
    clearTimeout(this.timer);
    this.searchRequest?.unsubscribe();
    if (!append) this.results = [];
    this.finding = true;
    this.timer = setTimeout(() => {
      this.searchRequest = this.api.search(this.search.trim(), this.scope, this.results.length)
        .pipe(finalize(() => this.finding = false)).subscribe({
          next: rows => { this.results = [...this.results, ...rows]; this.more = rows.length === 24; },
          error: () => this.error = 'books.failed'
        });
    }, 200);
  }

  contains(id: string) { return this.ordered.some(r => r.id === id); }
  toggle(item: CollectionCard) {
    if (this.selected.has(item.id)) this.selected.delete(item.id);
    else this.selected.set(item.id, item);
  }
  add() { this.ordered.push(...this.selected.values()); this.selected.clear(); }
  move(from: number, to: number) {
    if (from < 0 || from === to || to < 0 || to >= this.ordered.length) return;
    this.ordered.splice(to, 0, this.ordered.splice(from, 1)[0]);
    this.dragged = -1;
  }

  save() {
    if (!this.draft || this.busy || this.reading) return;
    this.busy = true;
    this.error = '';
    const edit = { ...this.draft, recipeIds: this.ordered.map(r => r.id) };
    this.api.save(edit, this.editing?.id).subscribe({
      next: () => { this.reset(); this.message = 'books.saved'; this.refresh(); },
      error: error => { this.busy = false; this.error = collectionError(error); }
    });
  }

  remove() {
    if (!this.editing || this.busy || !this.confirming) return;
    this.busy = true;
    this.api.delete(this.editing).subscribe({
      next: () => { this.reset(); this.message = 'books.deleted'; this.refresh(); },
      error: error => { this.busy = false; this.error = collectionError(error); }
    });
  }
}
