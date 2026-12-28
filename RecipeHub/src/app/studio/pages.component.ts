import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { CollectionSummary } from '../collections/collection.service';
import { Website, Nav, Page, newPage, reorder, slugAllowed } from './site';

@Component({
  selector:'app-site-pages', imports:[FormsModule,TranslateModule],
  templateUrl:'./pages.component.html', styleUrl:'./workspace.css'
})
export class PagesComponent {
  @Input({required:true}) site:Website;
  @Input({required:true}) active:string;
  @Input() books:CollectionSummary[]=[];
  @Output() changeSite=new EventEmitter<Website>();
  @Output() choose=new EventEmitter<string>();
  @Output() pickShare=new EventEmitter<void>();
  private tr=inject(TranslateService);
  navMode=false;
  get pages(){return this.site.pages;}
  get page(){return this.pages.find(p=>p.id===this.active) || this.pages[0];}
  get nav(){return this.site.navigation;}
  get ordered(){return this.children().flatMap(n=>[n,...this.children(n.id)]);}
  get groups(){return this.nav.filter(n=>n.kind==='group');}
  get valid(){return slugAllowed(this.page.slug,this.pages,this.page.id);}
  sections(id?:string){return this.pages.find(p=>p.id===id)?.blocks.filter(b=>!b.hidden) || [];}
  update(patch:Partial<Website>){this.changeSite.emit({...this.site,...patch});}
  patch(patch:Partial<Page>){
    const navigation=this.nav.map(n=>patch.title && n.pageId===this.page.id && !n.sectionId && n.label===this.page.title.slice(0,60)
      ? {...n,label:patch.title.slice(0,60)}:n);
    this.update({navigation,pages:this.pages.map(p=>p.id===this.page.id ? {...p,...patch}:p)});
  }
  home(){
    this.update({homeId:this.page.id,pages:this.pages.map(p=>p.id===this.page.id?{...p,published:true}:p)});
  }
  add(copy=false){
    const title=copy ? this.page.title+' · '+this.tr.instant('studio.copy') : this.tr.instant('studio.newPage');
    const page=newPage(title,this.pages,copy?this.page:undefined);
    this.update({pages:[...this.pages,page],navigation:[...this.nav,
      {id:crypto.randomUUID(),kind:'page',label:page.title.slice(0,60),pageId:page.id}]});
    this.choose.emit(page.id);
  }
  remove(){
    if(this.page.id===this.site.homeId || !confirm(this.tr.instant('studio.removePage'))) return;
    this.update({pages:this.pages.filter(p=>p.id!==this.page.id),navigation:this.nav.filter(n=>n.pageId!==this.page.id)});
    this.choose.emit(this.site.homeId);
  }
  move(index:number,by:number){this.update({pages:reorder(this.pages,index,index+by)});}
  addItem(kind:Nav['kind']){
    const item:Nav={id:crypto.randomUUID(),kind,label:this.tr.instant('studio.'+kind)};
    if(kind==='page'){item.pageId=this.page.id;item.label=this.page.title.slice(0,60);}
    if(kind==='book'){item.bookId=this.books[0].id;item.label=this.books[0].title.slice(0,60);}
    this.update({navigation:[...this.nav,item]});
  }
  item(id:string,patch:Partial<Nav>){
    this.update({navigation:this.nav.map(n=>n.id===id?{...n,...patch}:n)});
  }
  removeItem(id:string){this.update({navigation:this.nav.filter(n=>n.id!==id).map(n=>n.parentId===id?{...n,parentId:undefined}:n)});}
  children(parent?:string){return this.nav.filter(n=>n.parentId===parent);}
  moveItem(item:Nav,by:number){
    const peers=this.children(item.parentId);
    const other=peers[peers.indexOf(item)+by];
    if(other) this.update({navigation:reorder(this.nav,this.nav.indexOf(item),this.nav.indexOf(other))});
  }
}
