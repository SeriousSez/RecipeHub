import { Component, Directive, ElementRef, EventEmitter, HostListener, Input, Output, inject } from '@angular/core';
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
  selector:'app-site-page', imports:[RouterLink, TranslateModule, PlainText],
  templateUrl:'./site-page.component.html', styleUrl:'./site-page.component.css'
})
export class SitePageComponent {
  @Input({ required:true }) page: Site;
  @Input({ required:true }) view: Rendered;
  @Input() editing = false;
  @Input() privatePreview = false;
  @Input() selected = '';
  @Input() photos: Record<string,string> = {};
  @Output() selectBlock = new EventEmitter<string>();
  @Output() revise = new EventEmitter<{id:string; patch:Partial<Block>}>();
  private element: HTMLElement = inject(ElementRef).nativeElement;
  private sites = inject(SiteService);
  private utility = inject(UtilityService);
  api = inject(CollectionService);
  fonts = fonts;
  copied = false;
  manual = '';

  get style() { return this.page.style; }
  get owner() { return this.view.owner; }
  get anchor() { return '/@' + this.owner; }
  get blocks() { return this.page.blocks.filter(b => !b.hidden); }
  first(kind: Kind) {
    return this.blocks.find(b => b.kind === kind || (kind === 'recipes' && b.kind === 'featured'))?.id;
  }
  go(id?: string) {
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
    return this.privatePreview ? this.photos[b.photoId] : this.sites.url(this.owner) + '/photos/' + b.photoId;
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
    const url = new URL('@' + encodeURIComponent(this.owner), document.baseURI).href;
    try {
      if (navigator.share) await navigator.share({ title:this.page.title, url });
      else { await navigator.clipboard.writeText(url); this.copied = true; }
    } catch (e) { if ((e as Error).name !== 'AbortError') this.manual = url; }
  }
}
