import { SiteService } from '../studio/site.service';
import { Rendered } from '../studio/site';
import { Title, Meta } from '@angular/platform-browser';
import { TranslateService } from '@ngx-translate/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, combineLatest, forkJoin, of, startWith, switchMap, map } from 'rxjs';
import { CollectionService, CollectionSummary } from '../collections/collection.service';
import { Component, OnInit, DestroyRef, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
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
                return this.sites.publicSite(username).pipe(switchMap(website => {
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
                    if (page.schemaVersion !== 1) { this.error = 'books.notFound'; return; }
                    this.website = result.website;
                    this.title.setTitle(page.title + ' · @' + owner);
                    const description = page.blocks.find(b => b.body)?.body.slice(0,200) || page.title;
                    this.meta.addTag({name:'description', content:description});
                    this.meta.addTag({property:'og:title', content:page.title});
                    this.meta.addTag({property:'og:description', content:description});
                    const cover = page.blocks.find(b => b.kind === 'hero' && b.photoId);
                    if (cover) this.meta.addTag({property:'og:image', content:this.sites.url(owner) + '/photos/' + cover.photoId});
                    this.meta.addTag({property:'og:url', content:new URL('@' + encodeURIComponent(owner),document.baseURI).href});
                    return;
                }
                this.profile = result.legacy.profile;
                this.hasBooks = !!result.legacy.books.length;
                this.featured = result.legacy.books.filter(book => book.featuredPosition != null);
            });
    }

    private resetMetadata() {
        if (!this.website) return;
        this.title.setTitle(this.originalTitle);
        this.meta.removeTag('name="description"');
        for (const key of ['title','description','image','url']) this.meta.removeTag('property="og:' + key + '"');
    }

    recipeUrl(recipe: Recipe): string {
        return `/recipe/${this.utilityService.toRecipeKey(recipe.id, recipe.title)}`;
    }
}
