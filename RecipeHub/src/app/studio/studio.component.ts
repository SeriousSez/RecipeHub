import { ProfileSettingsComponent } from './profile-settings.component';
import { CreatorCreditComponent } from '../shared/creator-credit.component';
import { DatePipe } from '@angular/common';
import { PagesComponent } from './pages.component';
import { RecoveryStore } from './recovery';
import { Website, Page, Settings, Asset, Media, GalleryPhoto, Edition, website, contrast, photoIds, reorder } from './site';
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
  selector:'app-studio', imports:[ProfileSettingsComponent, CreatorCreditComponent, PagesComponent, DatePipe, FormsModule, RouterLink, TranslateModule, SitePageComponent],
  templateUrl:'./studio.component.html', styleUrl:'./studio.component.css'
})
export class StudioComponent implements OnDestroy {
  private api = inject(SiteService);
  private users = inject(UserService);
  private router = inject(Router);
  private i18n = inject(TranslateService);
  profileOpen = this.router.parseUrl(this.router.url).fragment === 'profile';
  private account = this.users.getUserId();
  private requests = new Subscription();
  private rendering?: Subscription;
  private searchRequest?: Subscription;
  private timer?: ReturnType<typeof setTimeout>;
  private previewTimer?: ReturnType<typeof setTimeout>;
  private findTimer?: ReturnType<typeof setTimeout>;
  private signature = '';
  private photoRequests = new Set<string>();
  private recovery = new RecoveryStore(this.account,localStorage);
  recoverable?:ReturnType<RecoveryStore['latest']>;
  localError=false;
  active='';
  edition?:Website;
  editionId='';
  private previousActive='';
  media?:Media;
  asset?:Asset;
  filter='';
  mediaOffset=0;
  target='';
  mediaOpen=false;
  contrast=contrast;
  readonly crops=['auto','landscape','square','portrait'];
  dragged = '';
  library = inject(CollectionService);
  meta?: Draft;
  history: Timeline;
  view: Rendered;
  photos: Record<string,string> = {};
  credits = new Map<string,CollectionCard>();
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
  previewPhoto(key:string){
    const id = this.page.blocks.find(b=>b.kind==='hero' && b.photoId)?.photoId;
    if(id && this.photos[id])return this.photos[id];
    const cards=Object.values(this.view.recipes).flat().filter(r=>r.hasPhoto);
    return cards.length ? this.library.photo(cards[this.templates.indexOf(key)%cards.length].id) : '';
  }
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

  get site() { return this.history.page as Website; }
  get showing() { return this.edition || this.site; }
  get current() { return this.showing.pages.find(p=>p.id===this.active) || this.showing.pages.find(p=>p.id===this.showing.homeId)!; }
  get page() { return {...this.showing,blocks:this.current.blocks}; }
  get settings(){return this.site.settings;}
  get assets(){
    const term=this.filter.trim().toLowerCase();
    return this.media?.photos.filter(p=>(p.alt+' '+p.caption+' '+p.id).toLowerCase().includes(term))||[];
  }
  get visibleAssets(){return this.assets.slice(this.mediaOffset,this.mediaOffset+12);}
  browse(filter:string,offset=0,selected?:string){
    this.filter=filter;
    this.mediaOffset=Math.max(0,offset);
    const photos=this.visibleAssets;
    this.asset=photos.find(p=>p.id===selected)||photos[0];
    this.fetchPhotos(photos.map(p=>p.id));
  }
  closeMedia(){
    this.mediaOpen=false;
    const keep=photoIds(this.site);
    for(const id of Object.keys(this.photos)){
      if(!keep.has(id)){URL.revokeObjectURL(this.photos[id]);delete this.photos[id];}
    }
  }
  get used(){return !!this.asset && (this.asset.usage.length>0 || photoIds(this.site).has(this.asset.id));}
  private asSite(doc:Site){
    const site=website(doc,this.i18n.instant('studio.home'));
    site.settings.social ||= [];
    if(doc.schemaVersion===1){
      for(const kind of ['recipes','books','about']){
        const section=doc.blocks.find(b=>b.kind===kind);
        if(section) site.navigation.push({id:crypto.randomUUID(),kind:'page',label:this.i18n.instant('studio.nav'+kind),pageId:site.homeId,sectionId:section.id});
      }
    }
    return site;
  }
  choose(id:string, sectionId?:string){
    this.active=id;
    this.selected=sectionId || this.current.blocks[0]?.id || '';
    if(!this.preview) this.panel='sections';
    this.refresh(true,sectionId);
    document.querySelector('.desk')?.scrollTo(0,0);
  }
  changeSite(site:Website) { this.history.change(site); this.changed(); }
  shared(patch:Partial<Settings>){this.changeSite({...this.site,settings:{...this.settings,...patch}});}
  social(i:number,field:'url'|'label',value:string){
    this.shared({social:this.settings.social.map((link,index)=>i===index?{...link,[field]:value}:link)});
  }
  addSocial(){this.shared({social:[...(this.settings.social||[]),{label:'',url:''}]});}
  clearSocial(i:number){this.shared({social:this.settings.social.filter((_,index)=>index!==i)});}
  setPage(patch:Partial<Page>){
    this.changeSite({...this.site,pages:this.site.pages.map(p=>p.id===this.current.id?{...p,...patch}:p)});
  }
  private persist(){
    try {
      if(this.dirty) this.recovery.write(this.meta!.version,this.site,this.active);
      else this.recovery.remove();
      this.localError=false;
    } catch {this.localError=true;}
  }
  recover(use:boolean){
    const entry=this.recoverable;
    if(!entry || !this.sameAccount())return;
    if(use && entry.value.version!==this.meta!.version && !this.ask('recoverConfirm'))return;
    if(use){
      this.active=entry.value.active;
      this.changeSite(entry.value.document);
      this.choose(this.current.id);
      if(this.localError)return;
    }
    if(!use || entry.key!==this.recovery.key)this.recovery.remove(entry.key);
    this.recoverable=undefined;
  }
  @HostListener('window:storage')
  accountChanged(){
    if(!this.sameAccount()){this.dirty=false;this.meta=undefined;this.dispose();this.router.navigate(['/login']);}
  }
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
        this.history = new Timeline(this.asSite(meta.document));
        this.active=this.site.homeId;
        this.edition=undefined;
        this.preview=false;
        try {this.recoverable=this.recovery.latest();}catch {this.localError=true;}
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
    this.active=this.current.id;
    this.dirty = true;
    this.persist();
    this.status = 'unsaved';
    if (!this.conflict) this.error = '';
    this.refresh();
    this.schedule();
  }
  private schedule() {
    clearTimeout(this.timer);
    if (!this.conflict) this.timer = setTimeout(() => this.save(), 1100);
  }
  private update(page:Site) {
    const ids=new Set(page.blocks.map(b=>b.id));
    const navigation=this.site.navigation.filter(n=>n.pageId!==this.current.id || !n.sectionId || ids.has(n.sectionId));
    this.changeSite({...this.site,title:page.title,style:page.style,navigation,
      pages:this.site.pages.map(p=>p.id===this.current.id?{...p,blocks:page.blocks}:p)});
  }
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
  carousel(kind:'recipes'|'books'){
    const n=this.page.blocks.length;
    this.add(kind);
    if(this.page.blocks.length>n)this.patch({layout:'carousel',source:kind==='recipes'?'latest':'shelf'});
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
    return this.books.find(b => b.id === id)?.title || this.i18n.instant('studio.unavailable');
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
    for (const card of cards) this.credits.set(card.id,card);
  }

  openMedia(dialog:HTMLDialogElement,target=''){
    this.mediaOpen=true;
    this.target=target;
    this.filter='';
    this.asset=undefined;
    this.media=undefined;
    dialog.showModal();
    this.loadMedia();
  }
  loadMedia(selected?:string){
    this.requests.add(this.api.media().subscribe({next:media=>{
      this.media=media;
      const index=media.photos.findIndex(p=>p.id===selected);
      this.browse('',Math.floor(index/12)*12,selected);
    },error:()=>this.error='loadFailed'}));
  }
  describe(){
    const asset=this.asset!;
    this.requests.add(this.api.describe(asset).subscribe({next:()=>{this.status='savedDetails';this.loadMedia(asset.id);},
      error:()=>this.error='invalid'}));
  }
  removeAsset(){
    if(!this.asset || this.used || !this.ask('deleteAsset'))return;
    const id=this.asset.id;
    this.requests.add(this.api.deletePhoto(id).subscribe({next:()=>{
      URL.revokeObjectURL(this.photos[id]);delete this.photos[id];
      this.history.past=this.history.past.filter(s=>!photoIds(s).has(id));
      this.history.future=this.history.future.filter(s=>!photoIds(s).has(id));
      this.loadMedia();
    },error:()=>{this.error='inUse';this.loadMedia(id);}}));
  }
  useAsset(){
    if(!this.asset)return;
    const {id,alt,caption}=this.asset;
    if(this.target==='logo')this.shared({logoId:id});
    else if(this.target==='share')this.setPage({shareId:id});
    else if(this.target==='gallery')this.patch({images:[...(this.block?.images||[]),{photoId:id,alt,caption,x:50,y:50,crop:'auto'}]});
    else this.patch({photoId:id,alt,...(this.block?.kind==='image' ? {body:caption}:{})});
  }
  gallery(i:number,patch?:Partial<GalleryPhoto>,delta=0){
    const images=this.block!.images!;
    this.patch({images:delta?reorder(images,i,i+delta):patch?images.map((p,j)=>i===j?{...p,...patch}:p):images.filter((_,j)=>i!==j)});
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
        .subscribe({ next: photo => {
          if(id==='library')this.loadMedia(photo.id);
          else if(id==='logo')this.shared({logoId:photo.id});
          else this.changeSite({...this.site,pages:this.site.pages.map(p=>({...p,
            blocks:p.blocks.map(b=>b.id===id?{...b,photoId:photo.id}:b)}))});
        },
          error: res => this.error = res.error?.code === 'limit' ? 'limit' : 'imageError' }));
    };
    reader.readAsDataURL(file);
  }

  private fetchPhotos(ids:Iterable<string>) {
    for (const photoId of ids) if (photoId && !this.photos[photoId] && !this.photoRequests.has(photoId)) {
      this.photoRequests.add(photoId);
      this.requests.add(this.api.photo(photoId).pipe(finalize(() => this.photoRequests.delete(photoId))).subscribe({
        next: blob => this.photos[photoId] = URL.createObjectURL(blob), error: () => this.error = 'imageError'
      }));
    }
  }
  private refresh(force = false, sectionId?:string) {
    this.fetchPhotos(photoIds({...this.showing,pages:[this.current]}));
    const signature = JSON.stringify([this.active,this.showing.navigation,this.showing.pages.map(p=>[p.slug,p.hidden]),
      this.page.blocks.map(b => [b.id,b.hidden,b.source,b.recipeIds,b.bookIds])]);
    if (!force && this.signature === signature && !this.previewError) return;
    this.signature = signature;
    this.rendering?.unsubscribe();
    clearTimeout(this.previewTimer);
    this.previewTimer = setTimeout(() => {
      if (!this.sameAccount()) return;
      this.rendering = this.api.preview(this.showing,this.current.id).subscribe({
        next: value => {
          this.view = value;
          if(sectionId) setTimeout(()=>document.getElementById('section-'+sectionId)?.scrollIntoView());
          this.previewError = false;
          Object.values(value.recipes).forEach(cards => this.remember(cards));
        }, error: () => this.previewError = true
      });
      this.requests.add(this.rendering);
    }, force ? 0 : 210);
  }
  review(edition:Edition){
    this.requests.add(this.api.revision(edition.id).subscribe({next:doc=>{
      this.previousActive=this.active;
      this.editionId=edition.id;
      this.edition=this.asSite(doc);
      this.preview=true;
      this.choose(this.edition.homeId);
    },error:()=>this.error='loadFailed'}));
  }
  togglePreview() {
    if(this.edition){
      this.edition=undefined;
      this.preview=false;
      this.choose(this.previousActive);
      return;
    }
    this.preview = !this.preview;
    if (this.preview) this.refresh(true);
  }

  save(publish=false, restore?:string) {
    if (!this.meta || !this.sameAccount() || this.saving || this.conflict || this.recoverable || this.edition && !restore) return;
    if ((publish && !this.ask(this.meta.visible ? 'publishConfirm' : 'publishHidden')) || (restore && !this.ask('restoreConfirm'))) return;
    clearTimeout(this.timer);
    const snapshot = this.site;
    this.saving = true;
    this.error = '';
    const request = restore ? this.api.restore(this.meta.version,restore) :
      this.api.store(snapshot,this.meta.version,publish);
    this.requests.add(request.pipe(finalize(() => this.saving = false)).subscribe({
      next: (revision:Revision) => {
        this.meta = { ...this.meta!, ...revision };
        this.dirty = this.site !== snapshot;
        if (restore && !this.dirty) {
          this.edition=undefined;
          this.preview=false;
          this.history.change(this.asSite(revision.document));
          this.active=this.site.homeId;
          this.selected = this.page.blocks[0]?.id ?? '';
          this.refresh(true);
        }
        this.persist();
        this.status = this.dirty ? 'unsaved' : publish ? 'live' : restore ? 'restored' : 'saved';
        if (this.dirty) this.schedule();
      }, error: res => {
        this.conflict = res.status === 409;
        this.error = this.conflict ? 'conflict' : res.status === 400 ? 'invalid' : res.status === 413 ? 'limit' : 'failed';
      }
    }));
  }

  profileSaved(visible:boolean) {
    if (!this.meta || !this.sameAccount()) return;
    this.meta.visible = visible;
    // Only regenerate the starter layout before a design has been saved or edited.
    if (this.meta.version === '00000000-0000-0000-0000-000000000000' &&
        !this.dirty && !this.recoverable && !this.saving && !this.uploading) this.load();
    else this.refresh(true);
  }

  unpublish() {
    if (!this.meta?.published || !this.sameAccount() || this.saving || this.dirty || this.uploading ||
        this.conflict || this.recoverable || !this.ask('unpublishConfirm')) return;
    this.saving = true;
    this.requests.add(this.api.unpublish(this.meta.version).pipe(finalize(() => this.saving = false)).subscribe({
      next: revision => {
        this.meta = { ...this.meta!, ...revision };
        this.status = 'unpublished';
        this.error = '';
      },
      error: res => {
        this.conflict = res.status === 409;
        this.error = this.conflict ? 'conflict' : 'unpublishFailed';
        this.profileOpen = false;
      }
    }));
  }

  exportDraft() {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([JSON.stringify(this.site,null,2)],{type:'application/json'}));
    link.download = 'recipehub-draft.json';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href),1000);
  }
}
