import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, forkJoin, of, switchMap } from 'rxjs';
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
    profile?: PublicProfile;
    featured: CollectionSummary[] = [];
    hasBooks = false;
    public error = '';

    constructor(private route: ActivatedRoute, private userService: UserService, public utilityService: UtilityService) { }

    ngOnInit(): void {
        this.route.paramMap.pipe(switchMap(params => {
            this.error = '';
            this.profile = undefined;
            const username = params.get('username') ?? '';
            return forkJoin({
                profile: this.userService.getPublicProfile(username),
                books: this.api.publicList(username).pipe(catchError(() => of([])))
            }).pipe(catchError(() => of(null)));
        }), takeUntilDestroyed(this.destroyRef)).subscribe(result => {
            if (!result) { this.error = 'books.notFound'; return; }
            this.profile = result.profile;
            this.hasBooks = !!result.books.length;
            this.featured = result.books.filter(book => book.featuredPosition != null);
        });
    }

    recipeUrl(recipe: Recipe): string {
        return `/recipe/${this.utilityService.toRecipeKey(recipe.id, recipe.title)}`;
    }
}
