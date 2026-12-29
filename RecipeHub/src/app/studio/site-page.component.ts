import { CreatorCreditComponent } from '../shared/creator-credit.component';
import { Component, Directive, ElementRef, EventEmitter, HostListener, Input, Output, inject } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { FormsModule } from '@angular/forms';
import { MenuLink } from './site';
import { RouterLink } from '@angular/router';
import { TranslateModule } from '@ngx-translate/core';
import { CollectionCard, CollectionService } from '../collections/collection.service';
import { UtilityService } from '../shared/utils/utility.service';
import { Block, Book, fonts, Kind, Rendered, Site } from './site';
import { SiteService } from './site.service';

@Directive({ selector: '[plain]', host: { '[attr.contenteditable]': 'editable ? "plaintext-only" : null' } })
export class PlainText {
  private node: HTMLElement = inject(ElementRef).nativeElement;
  @Input() editable = false;
  @Input() set plain(value: string) {
    // Don't reset the caret while the parent reflects a keystroke back into the preview.
    if (this.node.textContent !== value) this.node.textContent = value;
  }
  @Output() plainChange = new EventEmitter<string>();
  @HostListener('input') input() { if (this.editable) this.plainChange.emit(this.node.innerText); }
}

@Component({
  selector:'app-site-page', imports:[CreatorCreditComponent, RouterLink,FormsModule, TranslateModule, PlainText],
  templateUrl:'./site-page.component.html', styleUrl:'./site-page.component.css'
})
export class SitePageComponent {
  @Input({ required:true }) page: Site;
  @Input({ required:true }) view: Rendered;
  @Input() editing = false;
  @Input() privatePreview = false;
  @Input() selected = '';
  @Input() photos: Record<string,string> = {};
  @Output() navigate=new EventEmitter<MenuLink>();
  @Output() selectBlock = new EventEmitter<string>();
  @Output() revise = new EventEmitter<{id:string; patch:Partial<Block>}>();
  private element: HTMLElement = inject(ElementRef).nativeElement;
  private sites = inject(SiteService);
  private utility = inject(UtilityService);
  api = inject(CollectionService);
  fonts = fonts;
  copied = false;
  manual = '';
  menuOpen=false;
  expanded?:MenuLink;
  queries:Record<string,string>={};
  private sanitizer=inject(DomSanitizer);
  videos:Record<string,SafeResourceUrl>={};

  get canonical(){return '@'+encodeURIComponent(this.owner)+(this.view.page?.slug?'/'+this.view.page.slug:'');}
  leaveHeader(event:FocusEvent){
    const header=event.currentTarget as HTMLElement;
    if(event.relatedTarget && !header.contains(event.relatedTarget as Node)){
      this.expanded=undefined;
      this.menuOpen=false;
    }
  }
  home(){
    this.menuOpen=false;
    if(this.privatePreview){
      this.navigate.emit({pageId:this.page.homeId,label:'',url:''});
    } else if(this.view.page?.slug) window.location.assign(this.anchor);
    else this.go();
  }
  follow(e:MouseEvent,item:MenuLink){
    this.menuOpen=false;
    this.expanded=undefined;
    if(this.privatePreview){
      e.preventDefault();
      if(item.pageId)this.navigate.emit(item);
    }else if(item.pageId && item.pageId===this.view.page?.id){
      e.preventDefault();this.go(item.sectionId);
    }
  }
  escape(){
    if(this.expanded){
      this.element.querySelector<HTMLButtonElement>('.group button[aria-expanded=true]')?.focus();
      this.expanded=undefined;
    }else if(this.menuOpen){
      this.element.querySelector<HTMLButtonElement>('.toggle')?.focus();
      this.menuOpen=false;
    }
  }
  source(id:string){
    return this.privatePreview ? this.photos[id] : this.sites.url(this.owner)+'/photos/'+id;
  }
  position(b:Block){
    return b.x!=null || b.y!=null ? (b.x??50)+'% '+(b.y??50)+'%' : b.position;
  }
  filter(b:Block,cards:CollectionCard[]){
    const q=(this.queries[b.id]||'').trim().toLowerCase();
    return q ? cards.filter(r=>b.kind==='categories'?r.categories?.some(c=>c.toLowerCase()===q):r.title.toLowerCase().includes(q)):cards;
  }
  categories(cards:CollectionCard[]){return [...new Set(cards.flatMap(c=>c.categories||[]))].sort();}
  slide(id:string,delta:number){
    const row=this.element.querySelector<HTMLElement>('[data-block="'+id+'"] .tiles');
    if(row)row.scrollBy({left:delta*(row.clientWidth*.86),behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth'});
  }
  play(b:Block){
    if(this.editing || !b.video)return;
    const yt=/^https:\/\/(?:(?:www\.)?youtube\.com\/watch\?v=|youtu\.be\/)([A-Za-z0-9_-]{11})$/.exec(b.video);
    const vimeo=/^https:\/\/vimeo\.com\/([0-9]{6,12})$/.exec(b.video);
    // Construct player origins only from constants and narrowly constrained IDs after consent.
    const src=yt?'https://www.youtube-nocookie.com/embed/'+yt[1]:vimeo?'https://player.vimeo.com/video/'+vimeo[1]+'?dnt=1':'';
    if(src)this.videos[b.video]=this.sanitizer.bypassSecurityTrustResourceUrl(src);
  }

  get style() { return this.page.style; }
  get owner() { return this.view.owner; }
  get anchor() { return '/@' + this.owner; }
  get blocks() { return this.page.blocks.filter(b => !b.hidden); }
  first(kind: Kind) {
    return this.blocks.find(b => b.kind === kind || (kind === 'recipes' && b.kind === 'featured'))?.id;
  }
  go(id?: string) {
    if(this.menuOpen)this.escape();
    this.element.querySelector(id ? '[data-block="' + id + '"]' : 'header')?.scrollIntoView({ block:'start' });
  }
  click(event: MouseEvent, block: Block) {
    if (this.editing) { event.preventDefault(); this.selectBlock.emit(block.id); return; }
    const href = (event.target as HTMLElement).closest('a')?.getAttribute('href');
    if (href?.startsWith('#')) {
      event.preventDefault();
      this.go(this.first(href.slice(1) as Kind));
    }
  }
  change(id:string, field:'heading'|'body'|'subtitle', value:string) {
    this.revise.emit({id, patch:{ [field]:value }});
  }
  photo(b: Block) {
    if (!b.photoId) return '';
    return this.source(b.photoId);
  }
  cover(book: Book) {
    // A hidden profile may still preview its own public cookbooks through their existing links.
    if (this.privatePreview && book.hasCover) return this.api.bookPhoto(this.owner,book.slug);
    return book.hasCover ? this.sites.url(this.owner) + '/books/' + book.id : this.api.photo(book.firstPhoto);
  }
  recipe(r: CollectionCard) { return '/recipe/' + this.utility.toRecipeKey(r.id,r.title); }
  formatted(text: string) {
    return text.split(/(\*\*[^*\n]+\*\*|_[^_\n]+_)/g).map((part,i) =>
      i % 2 === 0 ? {type:'plain', text:part} : part.startsWith('**')
        ? {type:'bold', text:part.slice(2,-2)} : {type:'italic', text:part.slice(1,-1)});
  }
  async share() {
    const url = new URL(this.canonical, document.baseURI).href;
    try {
      if (navigator.share) await navigator.share({ title:this.page.title, url });
      else { await navigator.clipboard.writeText(url); this.copied = true; }
    } catch (e) { if ((e as Error).name !== 'AbortError') this.manual = url; }
  }
}
