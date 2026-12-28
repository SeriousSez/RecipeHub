import { CollectionService, CollectionSummary } from '../../collections/collection.service';
import { Subscription } from 'rxjs';
import { Component, EventEmitter, Input, Output, SimpleChanges, inject } from '@angular/core';
import { Recipe } from 'src/app/recipe/models/recipe.interface';
import { getTaxonomyValueLabel } from 'src/app/recipe/models/recipe-taxonomy';
import { TranslateService } from '@ngx-translate/core';

@Component({
    selector: 'app-recipe-selection-modal',
    templateUrl: './recipe-selection-modal.component.html',
    styleUrls: ['./recipe-selection-modal.component.css'],
    standalone: false
})
export class RecipeSelectionModalComponent {
    @Input() allowCollections = false;
    private api = inject(CollectionService);
    private listRequest?: Subscription;
    private bookRequest?: Subscription;
    books: CollectionSummary[] = [];
    collectionId = '';
    sourceIds: string[] = [];
    sourceFailed = false;
    sourceLoading = false;

    ngOnChanges(changes: SimpleChanges) {
        if (!changes['visible'] || !this.allowCollections) return;
        this.listRequest?.unsubscribe();
        this.changeSource('');
        this.books = [];
        if (this.visible) {
            this.listRequest = this.api.mine().subscribe({
                next: books => this.books = books, error: () => this.sourceFailed = true
            });
        }
    }

    ngOnDestroy() {
        this.listRequest?.unsubscribe();
        this.bookRequest?.unsubscribe();
    }

    changeSource(id: string) {
        this.bookRequest?.unsubscribe();
        this.collectionId = id;
        this.sourceIds = [];
        this.sourceFailed = false;
        this.sourceLoading = !!id;
        if (!id) return;
        this.bookRequest = this.api.recipeIds(id).subscribe({
            next: ids => {
                this.sourceIds = ids;
                this.sourceLoading = false;
            },
            error: () => { this.sourceFailed = true; this.sourceLoading = false; }
        });
    }

    @Input() visible = false;
    @Input() recipes: Recipe[] = [];
    @Input() selectedRecipeId = '';
    @Input() loading = false;
    @Input() failed = false;
    @Output() retry = new EventEmitter<void>();

    @Output() selected = new EventEmitter<Recipe>();
    @Output() closed = new EventEmitter<void>();

    public searchTerm = '';

    constructor(private translateService: TranslateService) { }

    public get filteredRecipes(): Recipe[] {
        const query = this.searchTerm.trim().toLowerCase();
        let source = this.recipes;
        if (this.collectionId) {
            // Keep the planner's full localized recipe objects and batch yields.
            const byId = new Map(this.recipes.map(recipe => [recipe.id, recipe]));
            source = this.sourceIds.map(id => byId.get(id)).filter((r): r is Recipe => !!r);
        }
        if (!query) return source;
        return source.filter(recipe =>
            [recipe.title, recipe.description, recipe.creator]
                .some(value => value?.toLowerCase().includes(query)));
    }

    public close(): void {
        this.closed.emit();
    }

    public chooseRecipe(recipe: Recipe): void {
        if (this.loading) return;
        this.selected.emit(recipe);
    }

    public getRecipeBadges(recipe: Recipe): string[] {
        return [...(recipe.categories ?? []), ...(recipe.tags ?? [])]
            .map(value => value?.trim())
            .filter(Boolean)
            .map(value => getTaxonomyValueLabel(value, this.translateService))
            .slice(0, 4);
    }

    public getTotalMinutes(recipe: Recipe): number {
        return [
            recipe.preparationMinutes,
            recipe.cookingMinutes,
            recipe.proofingMinutes,
            recipe.chillingMinutes,
            recipe.coolingMinutes,
            recipe.restingMinutes
        ].reduce<number>((total, minutes) => total + (minutes ?? 0), 0);
    }

    public formatTotalTime(recipe: Recipe): string {
        const minutes = this.getTotalMinutes(recipe);
        if (minutes <= 0) return '';
        if (minutes < 60) return `${minutes} min`;

        const hours = Math.floor(minutes / 60);
        const remainingMinutes = minutes % 60;
        return remainingMinutes > 0 ? `${hours} hr ${remainingMinutes} min` : `${hours} hr`;
    }

    public trackRecipe(_: number, recipe: Recipe): string {
        return recipe.id;
    }
}