import { SiteService } from '../studio/site.service';
import { Rendered } from '../studio/site';
import { Title, Meta } from '@angular/platform-browser';
import { TranslateService } from '@ngx-translate/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, combineLatest, forkJoin, of, startWith, switchMap, map } from 'rxjs';
import { CollectionService, CollectionSummary } from '../collections/collection.service';
import { Component, OnInit, DestroyRef, inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { PublicProfile } from '../account/models/public-profile.interface';
import { UserService } from '../shared/services/user.service';
import { UtilityService } from '../shared/utils/utility.service';
import { Recipe } from '../recipe/models/recipe.interface';

@Component({
    selector: 'app-public-profile',
    templateUrl: './public-profile.component.html',
    styleUrls: ['./public-profile.component.css'],
    standalone: false
})
export class PublicProfileComponent implements OnInit {
    private api = inject(CollectionService);
    private destroyRef = inject(DestroyRef);
    private canonical?:HTMLLinkElement;
    private router=inject(Router);
    private sites = inject(SiteService);
    private title = inject(Title);
    private meta = inject(Meta);
    private originalTitle = this.title.getTitle();
    private language = inject(TranslateService);
    website?: Rendered;
    profile?: PublicProfile;
    featured: CollectionSummary[] = [];
    hasBooks = false;
    public error = '';

    constructor(private route: ActivatedRoute, private userService: UserService, public utilityService: UtilityService) { }

    ngOnInit(): void {
        this.destroyRef.onDestroy(() => this.resetMetadata());
        combineLatest([this.route.paramMap, this.language.onLangChange.pipe(startWith(null))])
            .pipe(switchMap(([params]) => {
                this.resetMetadata();
                this.error = '';
                this.profile = this.website = undefined;
                const username = params.get('username') ?? '';
                return this.sites.publicSite(username,params.get('slug')||'').pipe(switchMap(website => {
                    if (website) return of({ website, legacy: null });
                    return forkJoin({
                        profile: this.userService.getPublicProfile(username),
                        books: this.api.publicList(username).pipe(catchError(() => of([])))
                    }).pipe(map(legacy => ({ website: null, legacy })));
                }), catchError(() => of(null)));
            }), takeUntilDestroyed(this.destroyRef)).subscribe(result => {
                if (!result) { this.error = 'books.notFound'; return; }
                if (result.website) {
                    const { document: page, owner } = result.website;
                    if (![1,2].includes(page.schemaVersion)) { this.error = 'books.notFound'; return; }
                    this.website = result.website;
                    const metadata=result.website.page;
                    const title=metadata?.title||page.title;
                    const description=metadata?.description.slice(0,300)||title;
                    const slug=metadata?.slug||'';
                    const path='@'+encodeURIComponent(owner)+(slug?'/'+slug:'');
                    const url=new URL(path,document.baseURI).href;
                    const requested=this.route.snapshot.paramMap.get('slug');
                    if(requested && requested!==slug){
                        this.router.navigateByUrl('/'+path+location.hash,{replaceUrl:true});
                        return;
                    }
                    this.title.setTitle(title+' · @'+owner);
                    this.canonical=document.createElement('link');
                    this.canonical.rel='canonical';
                    this.canonical.href=url;
                    document.head.appendChild(this.canonical);
                    this.meta.addTag({name:'description', content:description});
                    this.meta.addTag({name:'robots',content:metadata?.noIndex?'noindex,nofollow':'index,follow'});
                    this.meta.addTag({property:'og:title', content:title});
                    this.meta.addTag({property:'og:description', content:description});
                    if (metadata?.shareId) this.meta.addTag({property:'og:image', content:this.sites.url(owner) + '/photos/' + metadata.shareId});
                    this.meta.addTag({property:'og:url', content:url});
                    const fragment=this.route.snapshot.fragment;
                    if(fragment?.startsWith('section-')) setTimeout(()=>document.getElementById(fragment)?.scrollIntoView());
                    return;
                }
                this.profile = result.legacy.profile;
                this.hasBooks = !!result.legacy.books.length;
                this.featured = result.legacy.books.filter(book => book.featuredPosition != null);
            });
    }

    private resetMetadata() {
        if (!this.website) return;
        this.canonical?.remove();
        this.meta.removeTag('name="robots"');
        this.title.setTitle(this.originalTitle);
        this.meta.removeTag('name="description"');
        for (const key of ['title','description','image','url']) this.meta.removeTag('property="og:' + key + '"');
    }

    recipeUrl(recipe: Recipe): string {
        return `/recipe/${this.utilityService.toRecipeKey(recipe.id, recipe.title)}`;
    }
}
