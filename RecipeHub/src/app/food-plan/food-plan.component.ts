import { Component, OnDestroy, OnInit } from '@angular/core';
import { periodBudget } from '../shared/deals/planner';
import { dayInDenmark } from '../shared/deals/basket';
import { Period, duration, fromQuery, preset, shift } from '../shared/deals/period.component';
import { Router } from '@angular/router';
import { Subscription, timeout } from 'rxjs';
import { servingCount, ServingRequest, recipeYield } from '../shared/utils/servings';
import { finalize } from 'rxjs/operators';
import { TranslateService } from '@ngx-translate/core';
import { Recipe } from '../recipe/models/recipe.interface';
import { RecipeService } from '../recipe/services/recipe.service';
import { UserService } from '../shared/services/user.service';
import { UtilityService } from '../shared/utils/utility.service';
import { FoodPlanEntry, FoodPlanEntryRequest, FoodPlanNutritionTotals } from './food-plan-entry.interface';
import { FoodPlanService } from './food-plan.service';
import { LanguageService } from '../shared/services/language.service';
import { getTaxonomyValueLabel } from '../recipe/models/recipe-taxonomy';
import { GroceryService } from '../shared/services/grocery.service';
import { GroceryCostEstimate } from '../shared/models/grocery-offer-search.interface';
import { GroceryCostEstimatorService } from '../shared/services/grocery-cost-estimator.service';

@Component({
    selector: 'app-food-plan',
    templateUrl: './food-plan.component.html',
    styleUrls: ['./food-plan.component.css'],
    standalone: false
})
export class FoodPlanComponent implements OnInit, OnDestroy {
    public readonly mealSlots = ['Breakfast', 'Lunch', 'Dinner', 'Snack'];
    public recipes: Recipe[] = [];
    public entries: FoodPlanEntry[] = [];
    public weekDays: Date[] = [];
    public loading = true;
    public saving = false;
    public planFailed = false;
    public loadingRecipes = false;
    public recipesFailed = false;
    private entriesRequest?: Subscription;
    private recipesRequest?: Subscription;
    private priceRequest?: Subscription;
    private budgetRequest?: Subscription;
    private weeklyBudget?:number;
    get proportionalBudget() {
        return this.weeklyBudget && this.dayCount ? periodBudget(this.weeklyBudget,this.dayCount) : undefined;
    }
    public estimatingWeekCost = false;
    public weekCostEstimate: GroceryCostEstimate | null = null;
    public weekCostEstimateError = false;
    public error = '';
    public groceryFeedbackMessage = '';
    public groceryFeedbackType: 'success' | 'danger' = 'success';
    public showRecipeSelectionModal = false;
    public draft: FoodPlanEntryRequest;
    private languageSubscription?: Subscription;
    private identityChange?: Subscription;
    period:Period = preset('week');
    private weekStart = new Date(this.period.start + 'T12:00:00');
    private dayCount = 7;

    selectPeriod(value:Period) {
        this.period = value;
        this.dayCount = duration(value);
        this.entriesRequest?.unsubscribe();
        this.priceRequest?.unsubscribe();
        this.entries = [];
        this.weekDays = [];
        this.weekCostEstimate = null;
        this.loading = false;
        if (!this.dayCount) return;
        this.weekStart = new Date(value.start + 'T12:00:00');
        if (this.draft.plannedDate < value.start || this.draft.plannedDate > value.end) this.draft.plannedDate = value.start;
        this.setWeekDays();
        this.loadEntries();
    }

    constructor(private foodPlanService: FoodPlanService, private recipeService: RecipeService, private userService: UserService, private groceryService: GroceryService, private router: Router, private utilityService: UtilityService, private languageService: LanguageService, private translateService: TranslateService, private groceryCostEstimator: GroceryCostEstimatorService) {
        this.draft = this.createDraft();
    }

    public ngOnInit(): void {
        this.identityChange = this.userService.authStatus$?.subscribe(() => {
            this.entriesRequest?.unsubscribe();
            this.priceRequest?.unsubscribe();
            this.entries = [];
            this.budgetRequest?.unsubscribe();
            this.weeklyBudget = undefined;
            this.showRecipeSelectionModal = false;
            this.weekCostEstimate = null;
        });
        const owner = this.userService.groceryOwner();
        if (owner) this.budgetRequest = this.foodPlanService.planningBudget().pipe(timeout(8000)).subscribe({
            next: weekly => { if (owner === this.userService.groceryOwner()) this.weeklyBudget = weekly; },
            error: () => { /* Keep Food Plan available when the assistant is disabled. */ }
        });
        const params = new URLSearchParams(location.search);
        this.loadRecipes();
        this.selectPeriod(fromQuery(params.get('start'),params.get('end'),'week'));
        this.languageSubscription = this.translateService.onLangChange.subscribe(() => this.loadRecipes());
    }

    public ngOnDestroy(): void {
        this.identityChange?.unsubscribe();
        this.budgetRequest?.unsubscribe();
        this.languageSubscription?.unsubscribe();
        this.entriesRequest?.unsubscribe();
        this.recipesRequest?.unsubscribe();
        this.priceRequest?.unsubscribe();
    }

    public get locale() { return this.languageService.getCurrentLanguage(); }

    get pendingGroceries() { return this.groceryService.sync?.pending ? this.groceryService.sync.status : ''; }

    public get weekLabel(): string {
        if (!this.dayCount) return '—';
        if (this.dayCount === 1) return this.formatDisplayDate(this.weekStart);
        const end = new Date(this.weekStart);
        end.setDate(end.getDate() + this.dayCount - 1);
        return `${this.formatDisplayDate(this.weekStart)} - ${this.formatDisplayDate(end)}`;
    }

    public get plannedCount(): number {
        return this.entries.length;
    }

    public get weekNutritionTotals(): FoodPlanNutritionTotals {
        return this.getNutritionTotals(this.entries);
    }

    public getDayNutritionTotals(day: Date): FoodPlanNutritionTotals {
        return this.getNutritionTotals(this.entriesForDay(day));
    }

    private weekRequests(): ServingRequest[] {
        // An open tab can outlive its login. Never copy a previous account's meals.
        const userId = this.userService.getUserId();
        if (!userId || this.userService.isAuthenticated?.() === false || this.entries.some(e => e.userId !== userId)) return [];
        const totals = new Map<string, ServingRequest>();
        for (const entry of this.entries) {
            const recipe = entry.privateMeal ? entry.recipe : this.recipes.find(item => item.id === entry.recipeId);
            if (!recipe?.ingredients?.length) return [];
            const servings = (totals.get(recipe.id)?.servings ?? 0) + servingCount(entry.servings);
            const occurrences = totals.get(recipe.id)?.occurrences ?? [];
            occurrences.push({ entryId: entry.id, date: this.toDateOnly(entry.occurrenceDate), servings: servingCount(entry.servings) });
            totals.set(recipe.id, { recipe, servings, occurrences });
        }
        return Array.from(totals.values());
    }

    public get confirmedWeek() { return this.entries.some(e => e.privateMeal); }

    public get weekReady() {
        return !this.loading && !this.planFailed && !this.loadingRecipes && !this.recipesFailed && this.entries.length > 0;
    }

    public checkWeekPrices(): void {
        if (this.estimatingWeekCost || !this.weekReady) return;
        const requests = this.weekRequests();
        this.weekCostEstimate = null;
        this.weekCostEstimateError = requests.length === 0;
        if (!requests.length) return;
        this.estimatingWeekCost = true;
        this.priceRequest = this.groceryCostEstimator.estimateRecipes(requests).pipe(
            finalize(() => this.estimatingWeekCost = false)
        ).subscribe({
            next: estimate => {
                this.weekCostEstimate = estimate;
                this.weekCostEstimateError = !estimate;
            },
            error: () => this.weekCostEstimateError = true
        });
    }

    private getNutritionTotals(entries: FoodPlanEntry[]): FoodPlanNutritionTotals {
        return entries.reduce((totals, entry) => {
            const recipe = entry.recipe;
            if (!recipe) return totals;

            if (recipe.calories != null || recipe.proteinGrams != null || recipe.carbohydrateGrams != null || recipe.fatGrams != null) {
                totals.hasData = true;
            }

            // The API stores per-serving nutrients, unlike batch ingredient amounts.
            const servings = servingCount(entry.servings);
            totals.calories += (recipe.calories ?? 0) * servings;
            totals.proteinGrams += (recipe.proteinGrams ?? 0) * servings;
            totals.carbohydrateGrams += (recipe.carbohydrateGrams ?? 0) * servings;
            totals.fatGrams += (recipe.fatGrams ?? 0) * servings;
            return totals;
        }, { calories: 0, proteinGrams: 0, carbohydrateGrams: 0, fatGrams: 0, hasData: false } as FoodPlanNutritionTotals);
    }

    public get mealSlotLabels(): Record<string, string> {
        return Object.fromEntries(this.mealSlots.map(mealSlot => [mealSlot, getTaxonomyValueLabel(mealSlot, this.translateService)]));
    }

    private move(direction:number) {
        if (!this.dayCount) return;
        this.selectPeriod({start:shift(this.period.start, direction * this.dayCount),
            end:shift(this.period.end, direction * this.dayCount)});
    }
    public previousWeek() { this.move(-1); }
    public nextWeek() { this.move(1); }
    public currentWeek() { this.selectPeriod(preset('week')); }

    public addEntry(): void {
        if (!this.draft.recipeId || !this.draft.plannedDate || this.saving) return;
        this.saving = true;
        this.error = '';
        this.foodPlanService.create(this.draft).subscribe({
            next: () => {
                this.saving = false;
                this.draft = this.createDraft(this.draft.plannedDate, this.draft.recipeId);
                this.loadEntries();
            },
            error: () => {
                this.saving = false;
                this.error = 'reliability.saveFailed';
            }
        });
    }

    public addWeekToGroceries(): void {
        if (!this.weekReady || this.confirmedWeek) return;
        const requests = this.weekRequests();
        const saved = this.groceryService.importWeek(this.getWeekKey(), requests, shift(this.getWeekKey(),this.dayCount - 1));
        this.groceryFeedbackType = saved ? 'success' : 'danger';
        this.groceryFeedbackMessage = !saved ? 'foodPlan.addWeekToGroceriesError'
            : requests.some(item => !recipeYield(item.recipe.portions)) ? 'reliability.weekFallback' : 'reliability.weekAdded';
    }

    public get selectedRecipe(): Recipe | undefined {
        return this.recipes.find(recipe => recipe.id === this.draft.recipeId);
    }

    public openRecipeSelectionModal(): void {
        this.showRecipeSelectionModal = true;
    }

    public closeRecipeSelectionModal(): void {
        this.showRecipeSelectionModal = false;
    }

    public selectPlanRecipe(recipe: Recipe): void {
        this.draft.recipeId = recipe.id;
        this.closeRecipeSelectionModal();
    }

    public removeEntry(entry: FoodPlanEntry): void {
        this.foodPlanService.delete(entry.id, this.userService.getUserId()).subscribe({
            next: () => this.loadEntries(),
            error: () => this.error = 'reliability.removeFailed'
        });
    }

    public entriesForDay(day: Date): FoodPlanEntry[] {
        const date = this.toDateInputValue(day);
        return this.entries.filter(entry => this.toDateOnly(entry.occurrenceDate) === date);
    }

    public planForDay(day: Date): void {
        this.draft.plannedDate = this.toDateInputValue(day);
    }

    public isToday(day: Date): boolean {
        return this.toDateInputValue(day) === dayInDenmark();
    }

    public isSelectedDay(day: Date): boolean {
        return this.toDateInputValue(day) === this.draft.plannedDate;
    }

    public expandedMeal?: string;
    public openRecipe(entry: FoodPlanEntry): void {
        if (!entry.recipe) return;
        if (entry.privateMeal) {
            this.expandedMeal = this.expandedMeal === entry.id ? undefined : entry.id;
            return;
        }
        this.router.navigate([`recipe/${this.utilityService.toRecipeKey(entry.recipe.id, entry.recipe.title)}`]);
    }

    public formatDayName(day: Date): string {
        return day.toLocaleDateString(this.languageService.getCurrentLanguage(), { weekday: 'short' });
    }

    public formatDayNumber(day: Date): string {
        return day.toLocaleDateString(this.languageService.getCurrentLanguage(), { month: 'short', day: 'numeric' });
    }

    public trackEntry(_: number, entry: FoodPlanEntry): string {
        return `${entry.id}-${entry.occurrenceDate}`;
    }

    public loadRecipes(): void {
        this.recipesRequest?.unsubscribe();
        this.loadingRecipes = true;
        this.recipesFailed = false;
        this.recipesRequest = this.recipeService.getRecipesWithIngredients(this.getRecipeLanguage()).subscribe({
            next: recipes => {
                this.recipes = recipes.slice().sort((a, b) => (a.title ?? '').localeCompare(b.title ?? '', this.languageService.getCurrentLanguage()));
                this.applyTranslatedRecipesToEntries();
                this.loadingRecipes = false;
            },
            error: () => {
                this.loadingRecipes = false;
                this.recipesFailed = true;
            }
        });
    }

    public loadEntries(): void {
        this.entriesRequest?.unsubscribe();
        this.priceRequest?.unsubscribe();
        this.groceryFeedbackMessage = this.error = '';
        this.planFailed = this.weekCostEstimateError = false;
        this.weekCostEstimate = null;
        this.entries = [];
        const userId = this.userService.getUserId();
        if (!userId) {
            this.loading = false;
            this.planFailed = true;
            return;
        }

        const end = new Date(this.weekStart);
        end.setDate(end.getDate() + this.dayCount - 1);
        this.loading = true;
        this.entriesRequest = this.foodPlanService.getEntries(userId, this.toDateInputValue(this.weekStart), this.toDateInputValue(end)).pipe(timeout(20000)).subscribe({
            next: entries => {
                this.entries = entries;
                this.applyTranslatedRecipesToEntries();
                this.loading = false;
            },
            error: () => {
                this.planFailed = true;
                this.loading = false;
            }
        });
    }

    private setWeekDays(): void {
        this.weekDays = Array.from({ length: this.dayCount }, (_, index) => {
            const day = new Date(this.weekStart);
            day.setDate(day.getDate() + index);
            return day;
        });
    }

    private applyTranslatedRecipesToEntries(): void {
        if (this.recipes.length === 0 || this.entries.length === 0) return;

        this.entries = this.entries.map(entry => ({
            ...entry,
            recipe: this.recipes.find(recipe => recipe.id === entry.recipeId) ?? entry.recipe
        }));
    }

    private getRecipeLanguage(): string {
        return { da: 'Danish', et: 'Estonian', tr: 'Turkish' }[this.languageService.getCurrentLanguage()] ?? 'English';
    }

    private createDraft(plannedDate = dayInDenmark(), recipeId = ''): FoodPlanEntryRequest {
        return { userId: this.userService.getUserId(), recipeId, plannedDate, mealSlot: 'Dinner', servings: 1, notes: '', repeatWeekly: false, repeatUntil: null, position: 0 };
    }

    private getWeekKey(): string {
        return this.toDateInputValue(this.weekStart);
    }

    private toDateInputValue(date: Date): string {
        const year = date.getFullYear();
        const month = `${date.getMonth() + 1}`.padStart(2, '0');
        const day = `${date.getDate()}`.padStart(2, '0');
        return `${year}-${month}-${day}`;
    }

    private toDateOnly(value: string): string {
        return value.slice(0, 10);
    }

    private formatDisplayDate(date: Date): string {
        return date.toLocaleDateString(this.languageService.getCurrentLanguage(), { month: 'short', day: 'numeric' });
    }
}
