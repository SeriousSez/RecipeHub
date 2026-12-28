import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { Subscription, finalize } from 'rxjs';
import { CollectionCard, CollectionService, CollectionSummary } from '../collections/collection.service';
import { UserService } from '../shared/services/user.service';
import { SitePageComponent } from './site-page.component';
import { SiteService } from './site.service';
import { Block, Draft, Kind, Rendered, Revision, Site, Style, Timeline, applyTheme, colors, createBlock,
  fonts, icons, kinds, layouts, sizes, styleOptions, themes } from './site';

@Component({
  selector:'app-studio', imports:[FormsModule, RouterLink, TranslateModule, SitePageComponent],
  templateUrl:'./studio.component.html', styleUrl:'./studio.component.css'
})
export class StudioComponent implements OnDestroy {
  private api = inject(SiteService);
  private users = inject(UserService);
  private router = inject(Router);
  private i18n = inject(TranslateService);
  private account = this.users.getUserId();
  private requests = new Subscription();
  private rendering?: Subscription;
  private searchRequest?: Subscription;
  private timer?: ReturnType<typeof setTimeout>;
  private previewTimer?: ReturnType<typeof setTimeout>;
  private findTimer?: ReturnType<typeof setTimeout>;
  private signature = '';
  private photoRequests = new Set<string>();
  dragged = '';
  library = inject(CollectionService);
  meta?: Draft;
  history: Timeline;
  view: Rendered;
  photos: Record<string,string> = {};
  titles = new Map<string,string>();
  books: CollectionSummary[] = [];
  results: CollectionCard[] = [];
  selected = '';
  panel: 'sections'|'properties'|'design'|'templates' = 'sections';
  preview = false;
  mobile = window.matchMedia('(max-width:760px)').matches;
  dirty = false;
  saving = false;
  uploading = false;
  conflict = false;
  loading = false;
  status = 'private';
  error = '';
  previewError = false;
  search = '';
  scope = 'all';
  more = false;
  finding = false;
  readonly icons = icons;
  readonly kinds = kinds;
  readonly sizes = sizes;
  readonly colors = colors;
  readonly layouts = layouts;
  readonly styleOptions = styleOptions;
  readonly controls = Object.keys(styleOptions) as (keyof typeof styleOptions)[];
  readonly templates = Object.keys(themes);
  readonly themes = themes;
  readonly fonts = fonts;

  constructor() {
    this.users.authStatus$.pipe(takeUntilDestroyed()).subscribe(active => {
      if (!active || this.account !== this.users.getUserId()) {
        this.dirty = false;
        this.meta = undefined;
        this.dispose();
        this.router.navigate(['/login']);
      }
    });
    this.load();
  }

  get page() { return this.history.page; }
  get block() { return this.page.blocks.find(b => b.id === this.selected); }
  get index() { return this.page.blocks.findIndex(b => b.id === this.selected); }
  private sameAccount() { return this.account && this.account === this.users.getUserId() && !this.requests.closed; }
  private ask(key:string) { return window.confirm(this.i18n.instant('studio.' + key)); }

  load() {
    if (!this.sameAccount() || this.loading || (this.dirty && !this.ask('reloadConfirm'))) return;
    clearTimeout(this.timer);
    this.loading = true;
    this.requests.add(this.api.draft().pipe(finalize(() => this.loading = false)).subscribe({
      next: meta => {
        this.meta = meta;
        this.history = new Timeline(meta.document);
        this.dirty = this.conflict = false;
        this.error = '';
        this.status = 'private';
        this.selected = this.page.blocks[0]?.id || '';
        this.view = { document:this.page, owner:meta.owner, recipes:{}, books:{} };
        this.refresh(true);
        this.requests.add(this.library.mine().subscribe({
          next: books => this.books = books.filter(b => b.visibility === 'public'),
          error: () => this.error = 'loadFailed'
        }));
        this.find();
      }, error: () => this.error = 'loadFailed'
    }));
  }

  private dispose() {
    clearTimeout(this.timer);
    clearTimeout(this.previewTimer);
    clearTimeout(this.findTimer);
    this.requests.unsubscribe();
    Object.values(this.photos).forEach(url => URL.revokeObjectURL(url));
  }
  ngOnDestroy() { this.dispose(); }
  @HostListener('window:beforeunload', ['$event'])
  unload(event: BeforeUnloadEvent) { if (this.dirty || this.uploading) event.preventDefault(); }
  leave() { return (!this.dirty && !this.uploading) || this.ask('leave'); }

  select(id: string, scroll = false) {
    this.selected = id;
    this.panel = 'properties';
    if (scroll) setTimeout(() => document.querySelector('[data-block="' + id + '"]')?.scrollIntoView({block:'nearest'}));
  }
  private changed() {
    if (!this.block) this.selected = this.page.blocks[0]?.id ?? '';
    this.dirty = true;
    this.status = 'unsaved';
    if (!this.conflict) this.error = '';
    this.refresh();
    this.schedule();
  }
  private schedule() {
    clearTimeout(this.timer);
    if (!this.conflict) this.timer = setTimeout(() => this.save(), 1100);
  }
  private update(page: Site) { this.history.change(page); this.changed(); }
  undo() { this.history.undo(); this.changed(); }
  redo() { this.history.redo(); this.changed(); }
  setTitle(title:string) { this.update({ ...this.page, title }); }
  style(key:keyof Style, value:string) { this.update({ ...this.page, style:{ ...this.page.style, [key]:value } }); }
  patch(patch:Partial<Block>, id = this.selected) {
    this.update({ ...this.page, blocks:this.page.blocks.map(b => b.id === id ? { ...b, ...patch } : b) });
  }
  apply(key: string) {
    const page = applyTheme(key, this.page);
    if (page.blocks.length > 32) { this.error = 'limit'; return; }
    if (!this.ask('replace')) return;
    this.update(page);
    this.select(page.blocks[0].id, true);
  }
  add(kind: Kind, duplicate?: Block) {
    if (this.page.blocks.length >= 32) { this.error = 'limit'; return; }
    const heading = kind === 'hero' ? this.page.title : ['recipes','books','text','about'].includes(kind)
      ? this.i18n.instant('studio.' + kind) : '';
    const b = duplicate ? { ...structuredClone(duplicate), id:crypto.randomUUID() } : createBlock(kind, heading);
    const blocks = [...this.page.blocks];
    blocks.splice(duplicate ? this.index + 1 : blocks.length, 0, b);
    this.update({ ...this.page, blocks });
    this.select(b.id,true);
  }
  remove() { this.update({ ...this.page, blocks:this.page.blocks.filter(b => b.id !== this.selected) }); }
  move(index:number, to:number) {
    const blocks = [...this.page.blocks];
    if (index < 0 || to < 0 || to >= blocks.length || index === to) return;
    blocks.splice(to,0,blocks.splice(index,1)[0]);
    this.update({ ...this.page, blocks });
  }
  start(event:DragEvent, id:string) { this.dragged = id; event.dataTransfer?.setData('text/plain',id); }
  drop(event:DragEvent, to:number) {
    event.preventDefault();
    this.move(this.page.blocks.findIndex(b => b.id === this.dragged),to);
    this.dragged = '';
  }
  editLink(index:number, field:'label'|'url', value:string) {
    this.patch({ links:this.block!.links!.map((link,i) => i === index ? {...link,[field]:value} : link) });
  }
  addLink() { this.patch({links:[...(this.block?.links || []), {label:'',url:''}]}); }
  removeLink(index:number) { this.patch({ links:this.block!.links!.filter((_,i) => i !== index) }); }
  toggle(key:'recipeIds'|'bookIds', id:string, single=false) {
    const ids = this.block?.[key] || [];
    if (!single && !ids.includes(id) && ids.length >= (key === 'recipeIds' ? 24 : 250)) { this.error='limit'; return; }
    this.patch({ [key]:ids.includes(id) ? ids.filter(x => x !== id) : single ? [id] : [...ids,id] });
  }
  order(key:'recipeIds'|'bookIds',index:number,to:number) {
    const ids = [...this.block![key]!];
    ids.splice(to,0,ids.splice(index,1)[0]);
    this.patch({ [key]:ids });
  }
  titleFor(id:string) {
    return this.books.find(b => b.id === id)?.title || this.titles.get(id) || this.i18n.instant('studio.unavailable');
  }

  find(append = false) {
    clearTimeout(this.findTimer);
    this.searchRequest?.unsubscribe();
    if (!append) this.results = [];
    this.finding = true;
    this.findTimer = setTimeout(() => {
      this.searchRequest = this.library.search(this.search,this.scope,this.results.length)
        .pipe(finalize(() => this.finding = false)).subscribe({
          next: cards => {
            this.more = cards.length === 24;
            this.results = [...this.results,...cards];
            this.remember(cards);
          }, error: () => this.error = 'loadFailed'
        });
      this.requests.add(this.searchRequest);
    }, 220);
  }
  private remember(cards: CollectionCard[]) {
    for (const card of cards) this.titles.set(card.id,card.title + ' · @' + card.creator);
  }

  upload(input:HTMLInputElement, id:string) {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.size > 3145728 || !['image/jpeg','image/png'].includes(file.type)) { this.error = 'imageError'; return; }
    this.uploading = true;
    const reader = new FileReader();
    reader.onerror = () => { this.uploading = false; this.error = 'imageError'; };
    reader.onload = () => {
      if (!this.sameAccount()) return;
      this.requests.add(this.api.upload(String(reader.result).split(',')[1]).pipe(finalize(() => this.uploading = false))
        .subscribe({ next: photo => this.patch({ photoId:photo.id },id),
          error: res => this.error = res.error?.code === 'limit' ? 'limit' : 'imageError' }));
    };
    reader.readAsDataURL(file);
  }

  private refresh(force = false) {
    for (const {photoId} of this.page.blocks) if (photoId && !this.photos[photoId] && !this.photoRequests.has(photoId)) {
      this.photoRequests.add(photoId);
      this.requests.add(this.api.photo(photoId).pipe(finalize(() => this.photoRequests.delete(photoId))).subscribe({
        next: blob => this.photos[photoId] = URL.createObjectURL(blob), error: () => this.error = 'imageError'
      }));
    }
    const signature = JSON.stringify(this.page.blocks.map(b => [b.id,b.hidden,b.source,b.recipeIds,b.bookIds]));
    if (!force && this.signature === signature && !this.previewError) return;
    this.signature = signature;
    this.rendering?.unsubscribe();
    clearTimeout(this.previewTimer);
    this.previewTimer = setTimeout(() => {
      if (!this.sameAccount()) return;
      this.rendering = this.api.preview(this.page).subscribe({
        next: value => {
          this.view = value;
          this.previewError = false;
          Object.values(value.recipes).forEach(cards => this.remember(cards));
        }, error: () => this.previewError = true
      });
      this.requests.add(this.rendering);
    }, force ? 0 : 210);
  }
  togglePreview() {
    this.preview = !this.preview;
    if (this.preview) this.refresh(true);
  }

  save(publish=false, restore?:'previous'|'published') {
    if (!this.meta || !this.sameAccount() || this.saving || this.conflict) return;
    if ((publish && !this.ask('publishConfirm')) || (restore && !this.ask('restoreConfirm'))) return;
    clearTimeout(this.timer);
    const snapshot = this.page;
    this.saving = true;
    this.error = '';
    const request = restore ? this.api.restore(this.meta.version,restore) :
      this.api.store(snapshot,this.meta.version,publish);
    this.requests.add(request.pipe(finalize(() => this.saving = false)).subscribe({
      next: (revision:Revision) => {
        this.meta = { ...this.meta!, ...revision };
        if (restore && snapshot === this.page) {
          this.history.change(revision.document);
          this.selected = this.page.blocks[0]?.id ?? '';
          this.refresh(true);
        }
        this.dirty = this.page !== (restore ? revision.document : snapshot);
        this.status = this.dirty ? 'unsaved' : publish ? 'live' : restore ? 'restored' : 'saved';
        if (this.dirty) this.schedule();
      }, error: res => {
        this.conflict = res.status === 409;
        this.error = this.conflict ? 'conflict' : res.status === 400 ? 'invalid' : res.status === 413 ? 'limit' : 'failed';
      }
    }));
  }

  exportDraft() {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([JSON.stringify(this.page,null,2)],{type:'application/json'}));
    link.download = 'recipehub-draft.json';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href),1000);
  }
}
