import { Component, Input, OnDestroy, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { Subscription, finalize } from 'rxjs';
import { ConfigService } from '../shared/utils/config.service';
import { UserService } from '../shared/services/user.service';

interface Entry {id:string; title:string; isPublic:boolean}
interface Copy {
  id:string; title:string; instructions:string; description:string; image:string;
  ingredients:{name:string; amount:number; amountType:string; group:string}[];
}

@Component({
  selector:'app-visibility', imports:[TranslateModule],
  template:`
    @if(recipeId){
      @if(error){<p role="alert">{{'studio.failed'|translate}}</p>}
      @for(r of recipes;track r.id){
        @if (r.id===recipeId) {
          <div class="entry">
            <strong role="status">{{(r.isPublic?'studio.publicRecipe':'studio.privateRecipe')|translate}}</strong>
            <button type="button" class="change" [disabled]="saving" (click)="toggle(r)">{{(r.isPublic?'studio.withdraw':'studio.relist')|translate}}</button>
          </div>
          <p>{{(r.isPublic?'studio.impact':'studio.relistHint')|translate}}</p>
        }
      }
    } @else {
    <details open (toggle)="$any($event.target).open && load()">
      <summary>{{'studio.visibility'|translate}}</summary>
      <p>{{'studio.impact'|translate}}</p>
      @if(error){<p role="alert">{{'studio.failed'|translate}}</p>}
      @for(r of recipes;track r.id){
        <div class="entry">
          <button class="viewCopy" (click)="view(r)" [attr.aria-expanded]="copy?.id===r.id">{{r.title}}</button>
          <span>{{(r.isPublic?'studio.publicRecipe':'studio.privateRecipe')|translate}}</span>
          <button class="change" [disabled]="saving" (click)="toggle(r)">{{(r.isPublic?'studio.withdraw':'studio.relist')|translate}}</button>
        </div>
        @if(copy && copy.id===r.id){
          <article>
            @if(copy.image){<img [src]="copy.image" [alt]="r.title">}
            <p>{{copy.description}}</p>
            <ul>@for(line of copy.ingredients;track $index){<li>{{line.amount}} {{line.amountType}} {{line.name}}</li>}</ul>
            <p>{{copy.instructions}}</p>
          </article>
        }
      }
    </details>
    }
  `,
  styles:[`
    :host{display:block;max-width:860px;margin:2rem auto;padding:1rem}
    :host(.inEditor){max-width:none;margin:0;padding:0 0 .8rem}
    .change:focus-visible{outline:3px solid currentColor;outline-offset:3px}
    details{margin:1.5rem 0;border-top:1px solid #80998b55;padding:1rem 0}
    summary{cursor:pointer;font:600 1.6rem Georgia,serif}
    p{font-size:.92em;line-height:1.6;white-space:pre-line}
    .entry{display:flex;align-items:center;gap:12px;border-top:1px solid #80998b44;padding:.8rem 0;flex-wrap:wrap}
    button{color:inherit;background:transparent;border:0;text-align:left;font:inherit;padding:.45em 0;cursor:pointer}
    .viewCopy{flex:1;min-width:100px;overflow-wrap:anywhere;text-decoration:underline}
    .change{border:1px solid currentColor;border-radius:20px;padding:7px 12px;font-size:.88em}
    span{font-size:.85em}
    article{overflow-wrap:anywhere}
    img{max-width:260px;width:100%;border-radius:8px}
  `]
})
export class VisibilityComponent implements OnDestroy {
  private url=inject(ConfigService).getApiURI()+'/recipe/visibility';
  private accounts=inject(UserService);
  private account=this.accounts.getUserId();
  private http=inject(HttpClient);
  private i18n=inject(TranslateService);
  private requests=new Subscription();
  @Input() recipeId?:string;
  ngOnChanges(){if(this.recipeId)this.load();}
  recipes:Entry[]=[];
  copy?:Copy;
  saving=false;
  error=false;
  constructor(){
    this.requests.add(this.accounts.authStatus$.subscribe(active=>{
      if(!active || this.account!==this.accounts.getUserId())this.ngOnDestroy();
    }));
  }
  ngOnDestroy(){this.requests.unsubscribe();this.recipes=[];this.copy=undefined;}
  load(){
    if(this.requests.closed || this.saving)return;
    this.error=false;
    this.requests.add(this.http.get<Entry[]>(this.url).subscribe({next:rows=>this.recipes=rows,error:()=>this.error=true}));
  }
  view(r:Entry){
    if(this.copy?.id===r.id){this.copy=undefined;return;}
    this.requests.add(this.http.get<Copy>(this.url+'/'+r.id).subscribe({next:copy=>this.copy=copy,error:()=>this.error=true}));
  }
  toggle(r:Entry){
    if(this.account!==this.accounts.getUserId() || this.requests.closed || this.saving ||
        !confirm(r.title+'\n\n'+this.i18n.instant(r.isPublic?'studio.impact':'studio.relistHint')))return;
    this.saving=true;
    this.error=false;
    this.requests.add(this.http.put<Entry>(this.url+'/'+r.id,!r.isPublic).pipe(finalize(()=>this.saving=false))
      .subscribe({next:result=>{r.isPublic=result.isPublic;},error:()=>this.error=true}));
  }
}
