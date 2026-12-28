import { Subscription, timeout } from 'rxjs';
import { consolidate, normalizedName } from '../../shared/utils/servings';
import { recipeUnit } from '../../recipe/models/recipe-format';
import { DatePipe } from '@angular/common';
import { Component, ElementRef, OnInit, ViewChild } from '@angular/core';
import { Router } from '@angular/router';
import { Ingredient } from 'src/app/recipe/models/ingredient.interface';
import { Recipe } from 'src/app/recipe/models/recipe.interface';
import { IngredientService } from 'src/app/recipe/services/ingredient.service';
import { RecipeService } from 'src/app/recipe/services/recipe.service';
import { GroceryService } from 'src/app/shared/services/grocery.service';
import { finalize } from 'rxjs/operators';
import { TranslateService } from '@ngx-translate/core';
import { PantryService } from 'src/app/pantry/pantry.service';
import { UserService } from 'src/app/shared/services/user.service';
import { GroceryCostEstimate, GroceryIngredientOffer, GroceryNearbyStore, GroceryOfferCategory, GroceryOfferGroup, GroceryOfferSearchResponse, GroceryShoppingPreference } from 'src/app/shared/models/grocery-offer-search.interface';
import { classifyIngredient } from 'src/app/recipe/models/ingredient-taxonomy';

interface GroceryIngredientGroup {
  recipeTitle: string;
  recipeId: string | null;
  isRecipeGroup: boolean;
  isCategoryGroup: boolean;
  ingredients: Ingredient[];
}

interface GroceryIngredientSummary extends Ingredient {
  sourceIngredients: Ingredient[];
}

@Component({
  selector: 'app-grocery',
  templateUrl: './grocery.component.html',
  styleUrls: ['./grocery.component.css'],
  standalone: false
})
export class GroceryComponent implements OnInit {
  @ViewChild('ingredientModal') private ingredientModal: ElementRef;
  @ViewChild('deleteButton') private deleteButton: ElementRef;
  @ViewChild('ingredientEditor') private ingredientEditor?: ElementRef;

  targetUrl: string = '/dashboard/createingredients';

  ingredients: Ingredient[] = [];
  consolidatedIngredients: GroceryIngredientSummary[] = [];
  viewMode: 'all' | 'recipe' | 'category' = 'all';
  loadingIngredientDetails: Set<string> = new Set<string>();
  loadedIngredientDetails: Set<string> = new Set<string>();

  selectedIngredients: Ingredient[] = [];
  addingToPantry: boolean = false;
  searchingNearbyOffers: boolean = false;
  nearbyOfferResults: GroceryOfferSearchResponse | null = null;
  nearbyOfferErrorKey: string = '';
  dealsCollapsed: boolean = false;
  offerSearchRadiusKm: number = 10;
  readonly offerRadiusOptions: string[] = ['5', '10', '25', '50'];
  offerShoppingPreference: GroceryShoppingPreference = 'balanced';
  readonly offerShoppingPreferences: GroceryShoppingPreference[] = ['balanced', 'budget', 'deals', 'organic', 'premium'];
  ingredientOfferCategories: Record<string, GroceryOfferCategory> = {};
  ratingOfferIngredients: Set<string> = new Set<string>();
  savingCategoryFeedback: Set<string> = new Set<string>();
  ratedOfferCategories: Set<string> = new Set<string>();
  retryingOfferIngredients: Set<string> = new Set<string>();
  collapsedOfferIngredients: Set<string> = new Set<string>();
  readonly offerCategories: GroceryOfferCategory[] = ['auto', 'produce', 'dairy', 'meat', 'bakery', 'pantry', 'candy', 'chocolate', 'beverages'];
  private lastOfferLocation: { latitude: number; longitude: number } | null = null;
  confirmClearList: boolean = false;
  showRecipeSelectionModal: boolean = false;
  loadingRecipes: boolean = false;
  addFailed = false;
  selectedRecipeId: string = '';
  recipes: Recipe[] = [];
  showAddIngredient: boolean = false;
  ingredientOptions: string[] = [];
  ingredientOptionLabels: Record<string, string> = {};
  private ingredientNameLabels: Record<string, string> = {};
  translatingLocalIngredients: boolean = false;
  draftIngredientName: string = '';
  draftIngredientAmount: number | null = null;
  draftIngredientUnit: string = 'Piece';
  editingIngredient: Ingredient | null = null;
  editIngredientName: string = '';
  editIngredientAmount: number | null = null;
  editIngredientUnit: string = 'Piece';
  readonly ingredientUnits: string[] = ['Piece', 'Milliliter', 'Liter', 'Teaspoon', 'Tablespoon', 'Cup', 'Gram', 'Kilogram', 'Ounce', 'Pound', 'Clove'];
  openedAccordion: string;
  clickedTableRow: string;

  public sortSetting: string = 'name';
  public ascending: boolean = true;

  recipesFailed = false;
  labelsFailed = false;
  private labelsRequest?: Subscription;
  private localRequest?: Subscription;
  private recipesRequest?: Subscription;
  private languageSubscription?: Subscription;
  private authSubscription?: Subscription;

  constructor(public groceryService: GroceryService, private ingredientService: IngredientService, private recipeService: RecipeService, private datepipe: DatePipe, private router: Router, private translateService: TranslateService, private pantryService: PantryService, private userService: UserService) { }

  ngOnInit() {
    this.authSubscription = this.userService.authStatus$.subscribe(() => {
      this.selectedIngredients = [];
      this.nearbyOfferResults = null;
      this.cancelEditingIngredient();
      this.getIngredients(false);
      this.loadIngredientTranslations();
    });
    this.loadRecipes();
    this.languageSubscription = this.translateService.onLangChange.subscribe(() => {
      this.loadIngredientTranslations();
      this.loadRecipes();
    });
  }

  ngOnDestroy() {
    this.authSubscription?.unsubscribe();
    this.languageSubscription?.unsubscribe();
    this.labelsRequest?.unsubscribe();
    this.localRequest?.unsubscribe();
    this.recipesRequest?.unsubscribe();
  }

  reloadList() {
    this.groceryService.reload();
    this.selectedIngredients = [];
    this.getIngredients(false);
    this.loadIngredientTranslations();
  }

  claimLegacyList() {
    this.groceryService.claimLegacyList();
    this.getIngredients();
  }

  getIngredients(refreshTranslations: boolean = true) {
    this.ingredients = this.groceryService.getIngredientList();
    this.consolidatedIngredients = consolidate(this.ingredients);
    if (refreshTranslations) this.translateLocalIngredients();
  }

  unitLabel(ingredient: Ingredient) {
    if (ingredient.amountType === 'Piece' && this.locale !== 'en') return this.translateService.instant('pantry.units.Piece');
    return recipeUnit(ingredient.amountType, this.translateService, ingredient.amount);
  }

  get locale() { return this.translateService.currentLang || 'en'; }

  private getRequestedLanguage(): string {
    const languageCode = this.translateService.currentLang || 'en';
    return { da: 'Danish', et: 'Estonian', tr: 'Turkish' }[languageCode] ?? 'English';
  }

  private translateLocalIngredients() {
    this.localRequest?.unsubscribe();
    const language = this.getRequestedLanguage();
    if (language === 'English' || this.ingredients.length === 0) {
      this.translatingLocalIngredients = false;
      return;
    }

    this.translatingLocalIngredients = true;
    const names = [...new Set(this.ingredients.map(ingredient => ingredient.name.trim())
      .filter(name => !this.ingredientNameLabels[normalizedName(name)]))];
    if (!names.length) {
      this.translatingLocalIngredients = false;
      return;
    }
    const contexts = this.getIngredientContexts(this.ingredients);
    this.localRequest = this.ingredientService.translate(names, language, contexts).pipe(timeout(15000)).subscribe({
      next: translations => {
        Object.entries(translations ?? {}).forEach(([name, displayName]) => {
          if (displayName?.trim()) this.ingredientNameLabels[normalizedName(name)] = displayName;
        });
        this.translatingLocalIngredients = false;
      },
      error: () => {
        this.labelsFailed = true;
        this.translatingLocalIngredients = false;
      }
    });
  }

  getIngredientDisplayName(ingredient: Ingredient): string {
    const lookupKey = ingredient.name?.trim();
    if (!lookupKey) return ingredient.name;
    return this.ingredientNameLabels[normalizedName(lookupKey)] ?? ingredient.name;
  }

  getIngredientDisplayNameByName(name: string): string {
    const lookupKey = name?.trim();
    if (!lookupKey) return name;
    const providerDisplayName = this.nearbyOfferResults?.ingredientDisplayNames?.[lookupKey.toLowerCase()];
    if (providerDisplayName) return providerDisplayName;
    return this.ingredientNameLabels[lookupKey.toLowerCase()] ?? name;
  }

  loadIngredientTranslations() {
    this.labelsRequest?.unsubscribe();
    this.localRequest?.unsubscribe();
    this.ingredientNameLabels = {};
    this.ingredientOptionLabels = {};
    this.labelsFailed = false;
    this.translatingLocalIngredients = true;
    const requestedLanguage = this.getRequestedLanguage();
    const languageCode = this.translateService.currentLang || 'en';

    this.labelsRequest = this.ingredientService.getIngredientsLite(requestedLanguage).pipe(timeout(15000)).subscribe({
      next: ingredients => {
        const collator = new Intl.Collator(languageCode, { sensitivity: 'base', numeric: true });
        const sortedIngredients = (ingredients ?? []).filter(i => i?.name?.trim()).sort((first, second) => collator.compare(
          first.displayName ?? first.name,
          second.displayName ?? second.name
        ));
        this.ingredientNameLabels = Object.fromEntries(sortedIngredients.map(ingredient => [normalizedName(ingredient.name), ingredient.displayName?.trim() || ingredient.name]));
        this.ingredientOptionLabels = Object.fromEntries(sortedIngredients.map(ingredient => [ingredient.name, ingredient.displayName?.trim() || ingredient.name]));
        this.ingredientOptions = sortedIngredients.map(ingredient => ingredient.name);
        this.translateLocalIngredients();
      },
      error: () => {
        this.ingredientNameLabels = {};
        this.ingredientOptionLabels = {};
        this.ingredientOptions = [];
        this.labelsFailed = true;
        this.translatingLocalIngredients = false;
      }
    });
  }

  openRecipeSelectionModal() {
    this.showRecipeSelectionModal = true;
    this.addFailed = false;
  }

  closeRecipeSelectionModal() {
    this.showRecipeSelectionModal = false;
    this.selectedRecipeId = '';
  }

  addRecipeToGroceryList(recipe: Recipe) {
    if (!recipe?.id) return;

    if (!this.groceryService.addRecipeToList(recipe)) {
      this.addFailed = true;
      this.closeRecipeSelectionModal();
      return;
    }
    this.getIngredients();
    this.closeRecipeSelectionModal();
  }

  loadRecipes() {
    this.recipesRequest?.unsubscribe();
    this.loadingRecipes = true;
    this.recipesFailed = false;
    this.recipesRequest = this.recipeService.getRecipesWithIngredients(this.getRequestedLanguage()).subscribe({
      next: recipes => {
        const collator = new Intl.Collator(this.translateService.currentLang || 'en', { sensitivity: 'base', numeric: true });
        this.recipes = recipes.slice().sort((a, b) => collator.compare(a.title ?? '', b.title ?? ''));
        this.loadingRecipes = false;
      },
      error: () => {
        this.loadingRecipes = false;
        this.recipesFailed = true;
      }
    });
  }

  get ingredientCount() {
    return this.consolidatedIngredients.length;
  }

  get selectedIngredientCount() {
    return this.selectedIngredients.length;
  }

  get hasIngredients() {
    return this.ingredientCount > 0;
  }

  get offerSearchIngredientCount() {
    return this.getOfferSearchIngredients().length;
  }

  get nearbyOfferGroups(): GroceryOfferGroup[] {
    if (!this.nearbyOfferResults) return [];

    const groups = new Map<string, GroceryOfferGroup>();
    this.nearbyOfferResults.offers.forEach(offer => {
      const key = offer.ingredientName.toLowerCase();
      const group = groups.get(key) ?? { ingredientName: offer.ingredientName, offers: [] };
      group.offers.push(offer);
      groups.set(key, group);
    });

    return Array.from(groups.values());
  }

  getOfferCategories(ingredientName: string): string[] {
    const group = this.nearbyOfferGroups.find(item => item.ingredientName.toLowerCase() === ingredientName.toLowerCase());
    const catalogCategories = this.nearbyOfferResults?.availableCategories ?? [];
    const providerCategories = group?.offers
      .map(offer => offer.productCategory?.trim())
      .filter((category): category is string => !!category)
      .filter((category, index, categories) => categories.findIndex(value => value.toLowerCase() === category.toLowerCase()) === index) ?? [];
    const selectedCategory = this.getOfferCategory(ingredientName);
    const categories = catalogCategories.length > 0 ? catalogCategories : providerCategories;
    return ['auto', ...categories.filter(category => category.toLowerCase() !== 'auto' && category.toLowerCase() !== selectedCategory.toLowerCase()), ...(selectedCategory !== 'auto' ? [selectedCategory] : [])];
  }

  get groupedIngredients(): GroceryIngredientGroup[] {
    const groups = new Map<string, GroceryIngredientGroup>();

    this.ingredients.forEach(ingredient => {
      const isCategoryMode = this.viewMode === 'category';
      const category = isCategoryMode
        ? (ingredient.category || classifyIngredient(ingredient.name).category)
        : null;
      const groupKey = isCategoryMode
        ? `category:${category}`
        : (ingredient.sourceRecipeId || ingredient.sourceRecipeTitle || 'manual');
      const group: GroceryIngredientGroup = groups.get(groupKey) ?? {
        recipeTitle: isCategoryMode
          ? this.translateService.instant(`grocery.categories.${category}`)
          : (ingredient.sourceRecipeTitle?.trim() || this.translateService.instant('grocery.manualIngredients')),
        recipeId: isCategoryMode ? null : (ingredient.sourceRecipeId ?? null),
        isRecipeGroup: !isCategoryMode && !!(ingredient.sourceRecipeId || ingredient.sourceRecipeTitle?.trim()),
        isCategoryGroup: isCategoryMode,
        ingredients: []
      };

      group.ingredients.push(ingredient);
      groups.set(groupKey, group);
    });

    return Array.from(groups.values())
      .sort((first, second) => first.recipeTitle.localeCompare(second.recipeTitle));
  }

  get nearbyStores(): GroceryNearbyStore[] {
    return this.nearbyOfferResults?.stores.slice(0, 8) ?? [];
  }

  get hasOldOfferData(): boolean {
    const cutoff = Date.now() - 90 * 24 * 60 * 60 * 1000;
    return this.nearbyOfferResults?.offers.some(offer => {
      const validFrom = offer.validFrom ? Date.parse(offer.validFrom) : NaN;
      return Number.isFinite(validFrom) && validFrom < cutoff;
    }) ?? false;
  }

  isOldOffer(offer: GroceryOfferGroup['offers'][number]): boolean {
    const validFrom = offer.validFrom ? Date.parse(offer.validFrom) : NaN;
    return Number.isFinite(validFrom) && validFrom < Date.now() - 90 * 24 * 60 * 60 * 1000;
  }

  get costEstimate(): GroceryCostEstimate | null {
    const offers = this.getEstimatedOffers();
    if (offers.length === 0 || this.getEstimateCurrencies(offers).length !== 1) return null;

    const total = offers.reduce((sum, offer) => sum + offer.price, 0);
    const originalTotal = offers.reduce((sum, offer) => sum + (offer.originalPrice && offer.originalPrice > offer.price ? offer.originalPrice : offer.price), 0);

    return {
      currency: offers[0].currency,
      total,
      originalTotal,
      savings: originalTotal - total,
      coveredCount: offers.length,
      totalCount: this.nearbyOfferGroups.length + (this.nearbyOfferResults?.unmatchedIngredients.length ?? 0),
      usesOldPrices: offers.some(offer => this.isOldOffer(offer))
    };
  }

  get hasMixedOfferCurrencies(): boolean {
    return this.getEstimateCurrencies(this.getEstimatedOffers()).length > 1;
  }

  private getEstimatedOffers(): GroceryIngredientOffer[] {
    if (!this.nearbyOfferResults) return [];

    return this.nearbyOfferGroups
      .map(group => this.selectEstimateOffer(group.offers))
      .filter((offer): offer is GroceryIngredientOffer => !!offer);
  }

  private selectEstimateOffer(offers: GroceryIngredientOffer[]): GroceryIngredientOffer | null {
    const pricedOffers = offers.filter(offer => Number.isFinite(offer.price) && offer.price > 0 && !!offer.currency?.trim());
    if (pricedOffers.length === 0) return null;

    if (this.offerShoppingPreference === 'budget' || this.offerShoppingPreference === 'deals') {
      return pricedOffers.reduce((cheapest, offer) => offer.price < cheapest.price ? offer : cheapest);
    }

    return pricedOffers[0];
  }

  private getEstimateCurrencies(offers: GroceryIngredientOffer[]): string[] {
    return Array.from(new Set(offers.map(offer => offer.currency.trim().toUpperCase())));
  }

  get sortLabel() {
    switch (this.sortSetting) {
      case 'amount':
        return this.translateService.instant('grocery.amountColumn');
      case 'created':
        return this.translateService.instant('grocery.createdColumn');
      default:
        return this.translateService.instant('grocery.ingredientColumn');
    }
  }

  get groceryListOverlayTitle() {
    return this.translateService.instant('grocery.addToGroceryListTitle');
  }

  addIngredientToList() {
    const name = this.draftIngredientName.trim().replace(/\s+/g, ' ');
    if (!name || this.draftIngredientAmount == null || this.draftIngredientAmount <= 0) return;

    const ingredient: Ingredient = {
      name,
      description: '',
      amount: this.draftIngredientAmount,
      amountType: this.draftIngredientUnit,
      created: new Date().toISOString(),
      image: null
    };

    if (!this.groceryService.addIngredientsToList([ingredient])) return;
    this.getIngredients();
    this.draftIngredientName = '';
    this.draftIngredientAmount = null;
    this.draftIngredientUnit = 'Piece';
    this.showAddIngredient = false;
  }

  openAddIngredient() {
    this.showAddIngredient = true;
    setTimeout(() => this.ingredientEditor?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'center' }));
  }

  startEditingIngredient(ingredient: Ingredient) {
    this.editingIngredient = ingredient;
    this.editIngredientName = ingredient.name;
    this.editIngredientAmount = ingredient.amount;
    this.editIngredientUnit = ingredient.amountType;
  }

  isEditingIngredient(ingredient: Ingredient) {
    return this.editingIngredient === ingredient;
  }

  cancelEditingIngredient() {
    this.editingIngredient = null;
  }

  saveIngredientEdit() {
    if (!this.editingIngredient || this.editIngredientAmount == null || this.editIngredientAmount <= 0) return;

    const name = this.editIngredientName.trim().replace(/\s+/g, ' ');
    if (!name) return;

    const originalIngredient = this.editingIngredient;
    const originalIngredientName = originalIngredient.name;
    const updatedIngredient: Ingredient = {
      ...originalIngredient,
      id: name === originalIngredient.name ? originalIngredient.id : undefined,
      name,
      amount: this.editIngredientAmount,
      amountType: this.editIngredientUnit
    };
    this.groceryService.updateIngredientInList(originalIngredient, updatedIngredient);

    delete this.ingredientOfferCategories[originalIngredientName];
    this.nearbyOfferResults = null;
    this.nearbyOfferErrorKey = '';
    this.editingIngredient = null;
    this.getIngredients();
  }

  removeSelectedFromIngredients() {
    [...this.selectedIngredients].forEach(ingredient => {
      this.getSourceIngredients(ingredient).forEach(sourceIngredient => {
        this.groceryService.removeIngredientFromList(sourceIngredient);
      });
    });
    this.selectedIngredients = [];
    this.getIngredients();
  }

  addSelectedToPantry() {
    if (this.selectedIngredients.length === 0 || this.addingToPantry) return;

    const userId = this.userService.isAuthenticated() ? this.userService.getUserId() : undefined;
    this.addingToPantry = true;
    this.pantryService.addItems(this.selectedIngredients.map(ingredient => ({
      name: ingredient.name,
      amount: ingredient.amount,
      amountType: ingredient.amountType
    })), userId || undefined).pipe(finalize(() => this.addingToPantry = false)).subscribe({});
  }

  findNearbyOffers() {
    if (this.searchingNearbyOffers || !this.hasIngredients) return;

    this.ratedOfferCategories.clear();

    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      this.nearbyOfferErrorKey = 'grocery.locationUnavailable';
      return;
    }

    this.searchingNearbyOffers = true;
    this.nearbyOfferErrorKey = '';

    navigator.geolocation.getCurrentPosition(position => {
      const ingredients = this.getOfferSearchIngredients();
      this.lastOfferLocation = { latitude: position.coords.latitude, longitude: position.coords.longitude };
      this.groceryService.findNearbyOffers({
        ingredientNames: ingredients.map(ingredient => ingredient.name),
        ingredientContexts: this.getIngredientContexts(ingredients),
        ingredientCategories: this.getCategoryOverrides(ingredients.map(ingredient => ingredient.name)),
        shoppingPreference: this.offerShoppingPreference,
        countryCode: this.getOfferCountryCode(position.coords.latitude, position.coords.longitude),
        latitude: position.coords.latitude,
        longitude: position.coords.longitude,
        radiusKm: this.offerSearchRadiusKm
      }).pipe(finalize(() => this.searchingNearbyOffers = false)).subscribe({
        next: result => {
          this.nearbyOfferResults = result;
          this.dealsCollapsed = false;
          this.collapsedOfferIngredients.clear();
        },
        error: error => this.setNearbyOfferError(error)
      });
    }, error => {
      this.searchingNearbyOffers = false;
      this.nearbyOfferErrorKey = error.code === 1 ? 'grocery.locationPermissionDenied' : 'grocery.locationUnavailable';
    }, {
      enableHighAccuracy: false,
      timeout: 10000,
      maximumAge: 0
    });
  }

  getOfferCategory(ingredientName: string): GroceryOfferCategory {
    return this.ingredientOfferCategories[ingredientName] ?? 'auto';
  }

  get offerRadiusLabels(): Record<string, string> {
    return this.offerRadiusOptions.reduce((labels, radius) => {
      labels[radius] = `${radius} km`;
      return labels;
    }, {} as Record<string, string>);
  }

  getOfferCategoryLabels(ingredientName: string): Record<string, string> {
    return this.getOfferCategories(ingredientName).reduce((labels, category) => {
      labels[category] = category === 'auto' ? this.translateService.instant('grocery.offerCategories.auto') : category;
      return labels;
    }, {} as Record<string, string>);
  }

  get offerCategoryLabels(): Record<string, string> {
    return this.offerCategories.reduce((labels, category) => {
      labels[category] = this.translateService.instant(`grocery.offerCategories.${category}`);
      return labels;
    }, {} as Record<string, string>);
  }

  get offerShoppingPreferenceLabels(): Record<string, string> {
    return this.offerShoppingPreferences.reduce((labels, preference) => {
      labels[preference] = this.translateService.instant(`grocery.offerShoppingPreferences.${preference}`);
      return labels;
    }, {} as Record<string, string>);
  }

  setOfferSearchRadius(radius: string) {
    this.offerSearchRadiusKm = Number(radius);
  }

  setOfferShoppingPreference(preference: GroceryShoppingPreference) {
    this.offerShoppingPreference = preference;
    if (this.nearbyOfferResults || this.nearbyOfferErrorKey) {
      this.findNearbyOffers();
    }
  }

  toggleDealsCollapsed() {
    this.dealsCollapsed = !this.dealsCollapsed;
  }

  isIngredientDealsCollapsed(ingredientName: string) {
    return this.collapsedOfferIngredients.has(ingredientName.toLowerCase());
  }

  toggleIngredientDealsCollapsed(ingredientName: string) {
    const ingredientKey = ingredientName.toLowerCase();
    if (this.collapsedOfferIngredients.has(ingredientKey)) {
      this.collapsedOfferIngredients.delete(ingredientKey);
    } else {
      this.collapsedOfferIngredients.add(ingredientKey);
    }
  }

  setOfferCategory(ingredientName: string, category: string) {
    this.ingredientOfferCategories[ingredientName] = category;
  }

  toggleOfferRating(ingredientName: string) {
    if (this.ratingOfferIngredients.has(ingredientName)) this.ratingOfferIngredients.delete(ingredientName);
    else this.ratingOfferIngredients.add(ingredientName);
  }

  isOfferRatingOpen(ingredientName: string) {
    return this.ratingOfferIngredients.has(ingredientName);
  }

  rateOfferCategory(ingredientName: string, category: string, rating: 1 | -1) {
    const key = `${ingredientName}|${category}`;
    if (this.savingCategoryFeedback.has(key)) return;

    this.savingCategoryFeedback.add(key);
    this.groceryService.saveCategoryFeedback(ingredientName, category, rating).subscribe({
      next: () => {
        this.ratedOfferCategories.add(key);
        this.retryIngredientOffers(ingredientName);
      },
      error: () => this.savingCategoryFeedback.delete(key),
      complete: () => this.savingCategoryFeedback.delete(key)
    });
  }

  isOfferCategoryRatingVisible(ingredientName: string, category: string) {
    return !this.ratedOfferCategories.has(`${ingredientName}|${category}`);
  }

  isRetryingIngredient(ingredientName: string) {
    return this.retryingOfferIngredients.has(ingredientName);
  }

  retryIngredientOffers(ingredientName: string) {
    if (!this.lastOfferLocation || this.isRetryingIngredient(ingredientName)) return;

    this.retryingOfferIngredients.add(ingredientName);
    this.nearbyOfferErrorKey = '';
    this.groceryService.findNearbyOffers({
      ingredientNames: [ingredientName],
      ingredientContexts: this.getIngredientContexts(this.getOfferSearchIngredients().filter(ingredient => ingredient.name === ingredientName)),
      ingredientCategories: this.getCategoryOverrides([ingredientName]),
      shoppingPreference: this.offerShoppingPreference,
      countryCode: this.getOfferCountryCode(this.lastOfferLocation.latitude, this.lastOfferLocation.longitude),
      forceRefresh: true,
      latitude: this.lastOfferLocation.latitude,
      longitude: this.lastOfferLocation.longitude,
      radiusKm: this.offerSearchRadiusKm
    }).pipe(finalize(() => this.retryingOfferIngredients.delete(ingredientName))).subscribe({
      next: result => this.mergeIngredientOfferResult(ingredientName, result),
      error: error => this.setNearbyOfferError(error)
    });
  }

  getStoreMapUrl(store: GroceryNearbyStore) {
    return `https://www.google.com/maps/search/?api=1&query=${store.latitude},${store.longitude}`;
  }

  private getOfferSearchIngredients() {
    return this.selectedIngredientCount > 0 ? this.selectedIngredients : this.ingredients;
  }

  private getIngredientContexts(ingredients: Ingredient[]) {
    return ingredients.reduce((contexts, ingredient) => {
      const details = [ingredient.description, ingredient.sourceRecipeTitle, ingredient.amountType]
        .filter(value => !!value?.trim())
        .join('; ');
      if (details) contexts[ingredient.name] = details;
      return contexts;
    }, {} as Record<string, string>);
  }

  private getOfferCountryCode(latitude?: number, longitude?: number): 'DK' | 'EE' | 'TR' {
    if (latitude !== undefined && longitude !== undefined) {
      if (latitude >= 54.5 && latitude <= 57.8 && longitude >= 8.0 && longitude <= 15.2) return 'DK';
      if (latitude >= 57.5 && latitude <= 59.8 && longitude >= 21.5 && longitude <= 28.3) return 'EE';
      if (latitude >= 35.8 && latitude <= 42.2 && longitude >= 25.5 && longitude <= 45.1) return 'TR';
    }

    return 'DK';
  }

  private getCategoryOverrides(ingredientNames: string[]) {
    return ingredientNames.reduce((categories, ingredientName) => {
      categories[ingredientName] = this.getOfferCategory(ingredientName);
      return categories;
    }, {} as Record<string, GroceryOfferCategory>);
  }

  private mergeIngredientOfferResult(ingredientName: string, result: GroceryOfferSearchResponse) {
    this.collapsedOfferIngredients.delete(ingredientName.toLowerCase());
    if (!this.nearbyOfferResults) {
      this.nearbyOfferResults = result;
      return;
    }

    const ingredientKey = ingredientName.toLowerCase();
    const existingOffers = this.nearbyOfferResults.offers;
    const originalPosition = existingOffers.findIndex(offer => offer.ingredientName.toLowerCase() === ingredientKey);
    const offersWithoutIngredient = existingOffers.filter(offer => offer.ingredientName.toLowerCase() !== ingredientKey);
    const mergedOffers = offersWithoutIngredient.slice();
    if (originalPosition >= 0) {
      mergedOffers.splice(Math.min(originalPosition, offersWithoutIngredient.length), 0, ...result.offers);
    } else {
      mergedOffers.push(...result.offers);
    }

    this.nearbyOfferResults = {
      ...this.nearbyOfferResults,
      stores: result.stores.length > 0 ? result.stores : this.nearbyOfferResults.stores,
      offers: mergedOffers,
      ingredientDisplayNames: {
        ...(this.nearbyOfferResults.ingredientDisplayNames ?? {}),
        ...(result.ingredientDisplayNames ?? {})
      },
      unmatchedIngredients: [
        ...this.nearbyOfferResults.unmatchedIngredients.filter(name => name.toLowerCase() !== ingredientKey),
        ...result.unmatchedIngredients
      ],
      generatedAtUtc: result.generatedAtUtc
    };
  }

  private setNearbyOfferError(error: any) {
    const code = error?.error?.code;
    const isProviderNotConfigured = code === 'grocery_provider_not_configured' || code === 'shelfatlas_not_configured';
    const isRateLimited = error?.status === 429 || code === 'grocery_provider_rate_limited' || code === 'shelfatlas_rate_limited';

    this.nearbyOfferErrorKey = isProviderNotConfigured
      ? 'grocery.offerSearchNotConfigured'
      : isRateLimited
        ? 'grocery.offerSearchRateLimited'
        : 'grocery.offerSearchFailed';
  }

  removeIngredient(ingredient: Ingredient) {
    if (this.editingIngredient === ingredient) this.cancelEditingIngredient();
    this.getSourceIngredients(ingredient).forEach(sourceIngredient => {
      this.groceryService.removeIngredientFromList(sourceIngredient);
    });
    this.selectedIngredients = this.selectedIngredients.filter(item => item !== ingredient);
    this.getIngredients();
  }

  clearGroceryList() {
    this.groceryService.clearRecipeList();
    this.selectedIngredients = [];
    this.confirmClearList = false;
    this.nearbyOfferResults = null;
    this.nearbyOfferErrorKey = '';
    this.getIngredients();
  }

  toggleIngredientSelected(ingredient: Ingredient) {
    var index = this.selectedIngredients.indexOf(ingredient, 0);
    if (index > -1) {
      this.selectedIngredients.splice(index, 1);
    } else {
      this.selectedIngredients.push(ingredient);
    }
  }

  toggleIngredientGroupSelected(group: GroceryIngredientGroup) {
    if (this.isIngredientGroupSelected(group)) {
      this.selectedIngredients = this.selectedIngredients.filter(selectedIngredient =>
        !group.ingredients.some(ingredient => selectedIngredient === ingredient || this.getSourceIngredients(selectedIngredient).includes(ingredient)));
      return;
    }

    group.ingredients.forEach(ingredient => {
      if (!this.isIngredientSelected(ingredient)) {
        this.selectedIngredients.push(ingredient);
      }
    });
  }

  isIngredientSelected(ingredient: Ingredient) {
    return this.selectedIngredients.some(selectedIngredient => selectedIngredient === ingredient || this.getSourceIngredients(selectedIngredient).includes(ingredient));
  }

  isIngredientGroupSelected(group: GroceryIngredientGroup) {
    return group.ingredients.length > 0 && group.ingredients.every(ingredient => this.isIngredientSelected(ingredient));
  }

  isIngredientGroupPartiallySelected(group: GroceryIngredientGroup) {
    return group.ingredients.some(ingredient => this.isIngredientSelected(ingredient)) && !this.isIngredientGroupSelected(group);
  }

  private getSourceIngredients(ingredient: Ingredient) {
    const summary = ingredient as Partial<GroceryIngredientSummary>;
    return summary.sourceIngredients ?? [ingredient];
  }

  clearSelection() {
    this.selectedIngredients = [];
  }

  removeIngredientFromList(ingredient: Ingredient) {
    var index = this.ingredients.indexOf(ingredient, 0);
    if (index > -1) {
      this.ingredients.splice(index, 1);
    } else {
      this.ingredients.push(ingredient);
    }

    this.getIngredients();
  }

  displayDateOnly(created: string) {
    return !created || Number.isNaN(Date.parse(created)) ? '' : this.datepipe.transform(created, 'dd-MM-yyyy');
  }

  sort(sortSetting: string) {
    this.toggleAccordion(this.openedAccordion, this.clickedTableRow);
    if (this.sortSetting != sortSetting) this.ascending = true;
    this.sortSetting = sortSetting;

    const ingredients = this.viewMode === 'all' ? this.consolidatedIngredients : this.ingredients;

    switch (sortSetting) {
      case 'name':
        ingredients.sort((a, b) => this.ascending == true ? a.name.localeCompare(b.name) : -(a.name.localeCompare(b.name)));
        this.ascending = !this.ascending;
        return;
      case 'amount':
        ingredients.sort((a, b) => this.ascending == true
          ? (a.amount - b.amount) || a.name.localeCompare(b.name)
          : (b.amount - a.amount) || b.name.localeCompare(a.name));
        this.ascending = !this.ascending;
        return;
      case 'created':
        ingredients.sort((a, b) => this.ascending == true ? a.created.localeCompare(b.created) : -a.created.localeCompare(b.created));
        this.ascending = !this.ascending;
        return;
    }
  }

  public closeIngredientModal(ingredient: Ingredient) {
    this.ingredients.push(ingredient);
    this.ingredientModal.nativeElement.click();
  }

  public closeDeleteModal() {
    this.deleteButton.nativeElement.click();
  }

  toggleAccordion(id: string, tableRowId: string) {
    this.toggleTableRowClass(tableRowId);

    var accordion = document.getElementById(id);
    if (accordion == null) return;

    this.handleAccordionStyle(accordion, id, tableRowId);
  }

  handleAccordionStyle(accordion: HTMLElement, id: string, tableRowId: string) {
    if (accordion.style.display == 'table-cell') {
      accordion.style.display = 'none';
      this.openedAccordion = '';
      this.clickedTableRow = '';
    } else {
      this.toggleAccordion(this.openedAccordion, this.clickedTableRow);
      accordion.style.display = 'table-cell';
      this.openedAccordion = id;
      this.clickedTableRow = tableRowId;
    }
  }

  toggleTableRowClass(tableRowId: string) {
    if (tableRowId != '') {
      var tableRow = document.getElementById(tableRowId);
      if (tableRow?.classList.contains("collapsed")) {
        tableRow?.classList.remove("collapsed");
      } else {
        tableRow?.classList.add("collapsed");
      }
    }
  }

  toggleAccordionAndLoad(ingredient: Ingredient, id: string, tableRowId: string) {
    this.loadIngredientDetailsIfNeeded(ingredient);
    this.toggleAccordion(id, tableRowId);
  }

  handleIngredientClick(ingredient: Ingredient, id: string, tableRowId: string) {
    if (this.isMobileViewport()) {
      this.toggleIngredientSelected(ingredient);
      return;
    }

    this.toggleAccordionAndLoad(ingredient, id, tableRowId);
  }

  isIngredientDetailsLoading(ingredient: Ingredient) {
    return this.loadingIngredientDetails.has(this.getIngredientKey(ingredient));
  }

  private loadIngredientDetailsIfNeeded(ingredient: Ingredient) {
    const key = this.getIngredientKey(ingredient);
    if (key == '' || this.loadingIngredientDetails.has(key) || this.loadedIngredientDetails.has(key)) {
      return;
    }

    this.loadingIngredientDetails.add(key);
    this.ingredientService.getIngredientByName(ingredient.name)
      .pipe(finalize(() => this.loadingIngredientDetails.delete(key)))
      .subscribe((result: Ingredient) => {
        if (!result) {
          return;
        }

        ingredient.image = result.image;
        ingredient.description = result.description;
        this.loadedIngredientDetails.add(key);
      },
        error => {
          //this.notificationService.printErrorMessage(error);
        });
  }

  private getIngredientKey(ingredient: Ingredient) {
    return ingredient?.name?.trim().toLowerCase() ?? '';
  }

  private isMobileViewport() {
    return typeof window !== 'undefined' && window.innerWidth <= 600;
  }
}
