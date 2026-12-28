using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Fridge;
using RecipeHub.Domain.Entities.Grocery;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RecipeHub.ApplicationService.Services;

// Only map fields used by the service contracts. Do not follow inverse EF navigation
// properties. Ownership, access, roles and recipe joins stay in their services.
internal static class DtoMapping
{
    public static User Entity(RegistrationViewModel x) => new()
    {
        UserName = x.Username, Firstname = x.FirstName, Lastname = x.LastName, Email = x.Email
    };

    public static UserResponse Response(User x) => x == null ? null : new()
    {
        Id = Guid.Parse(x.Id), UserName = x.UserName, FirstName = x.Firstname, LastName = x.Lastname, Email = x.Email
    };

    public static UserSettingsResponse Response(UserSettings x) => x == null ? null : new()
    {
        PreferredLanguage = x.PreferredLanguage, Theme = x.Theme, RecipesTheme = x.RecipesTheme,
        MyRecipesTheme = x.MyRecipesTheme
    };

    public static Image Entity(ImageViewModel x) => x == null ? null : new() { Url = x.Url, Caption = x.Caption };

    public static Image Entity(ImageResponse x) => new() { Id = x.Id, Url = x.Url, Caption = x.Caption };

    public static ImageResponse Response(Image x) => x == null ? null : new()
    {
        Id = x.Id, Url = x.Url, Caption = x.Caption
    };

    public static Ingredient Entity(IngredientViewModel x) => new()
    {
        Name = x.Name, Description = x.Description, Language = x.Language, Image = Entity(x.Image)
    };

    private static IngredientResponse IngredientFields(BaseIngredient x, Image image) => new()
    {
        Id = x.Id, Name = x.Name, Description = x.Description, Language = x.Language, Created = x.Created,
        CanonicalName = x.CanonicalName, Category = x.Category, Subcategory = x.Subcategory,
        OpenFoodFactsId = x.OpenFoodFactsId, Image = Response(image)
    };

    public static IngredientResponse Response(Ingredient x) => x == null ? null : IngredientFields(x, x.Image);

    private static IngredientResponse Response(GroceryIngredient x)
    {
        var row = IngredientFields(x, x.Image);
        row.Amount = x.Amount;
        row.AmountType = x.AmountType;
        return row;
    }

    public static Recipe Entity(RecipeViewModel x) => new()
    {
        Title = x.Title, Description = x.Description, Instructions = x.Instructions,
        Language = x.Language, Portions = x.Portions, Image = Entity(x.Image),
        Categories = x.Categories?.ToList() ?? new(), Tags = x.Tags?.ToList() ?? new(),
        PreparationMinutes = x.PreparationMinutes, CookingMinutes = x.CookingMinutes,
        ProofingMinutes = x.ProofingMinutes, ChillingMinutes = x.ChillingMinutes,
        CoolingMinutes = x.CoolingMinutes, RestingMinutes = x.RestingMinutes,
        ShelfLifeDays = x.ShelfLifeDays, CanBeFrozen = x.CanBeFrozen, Calories = x.Calories,
        ProteinGrams = x.ProteinGrams, CarbohydrateGrams = x.CarbohydrateGrams, FatGrams = x.FatGrams,
        FiberGrams = x.FiberGrams, SugarGrams = x.SugarGrams, SodiumMilligrams = x.SodiumMilligrams
    };

    public static RecipeResponse Response(Recipe x) => x == null ? null : new()
    {
        Id = x.Id, Creator = x.Creator?.UserName, Created = x.Created, LastUpdated = x.LastUpdated,
        Title = x.Title, Description = x.Description, Instructions = x.Instructions,
        Language = x.Language, Portions = x.Portions, Image = Response(x.Image),
        Categories = x.Categories?.ToList() ?? new(), Tags = x.Tags?.ToList() ?? new(),
        PreparationMinutes = x.PreparationMinutes, CookingMinutes = x.CookingMinutes,
        ProofingMinutes = x.ProofingMinutes, ChillingMinutes = x.ChillingMinutes,
        CoolingMinutes = x.CoolingMinutes, RestingMinutes = x.RestingMinutes,
        ShelfLifeDays = x.ShelfLifeDays, CanBeFrozen = x.CanBeFrozen, Calories = x.Calories,
        ProteinGrams = x.ProteinGrams, CarbohydrateGrams = x.CarbohydrateGrams, FatGrams = x.FatGrams,
        FiberGrams = x.FiberGrams, SugarGrams = x.SugarGrams, SodiumMilligrams = x.SodiumMilligrams
    };

    public static FoodPlanEntryResponse Response(PlannedRecipe x) => new()
    {
        Id = x.Id, UserId = x.UserId, RecipeId = x.RecipeId, Recipe = Response(x.Recipe),
        PlannedDate = x.PlannedDate, MealSlot = x.MealSlot, Servings = x.Servings,
        Notes = x.Notes, RepeatWeekly = x.RepeatWeekly, RepeatUntil = x.RepeatUntil, Position = x.Position
    };

    public static FavoritesResponse Response(Favorites x) => x == null ? null : new()
    {
        User = Response(x.User), Recipes = x.Recipes?.Select(Response).ToList() ?? new(),
        Ingredients = x.Ingredients?.Select(Response).ToList() ?? new()
    };

    public static GroceryListResponse Response(GroceryList x) => x == null ? null : new()
    {
        UserId = x.User == null ? Guid.Empty : Guid.Parse(x.User.Id),
        Ingredients = x.Ingredients?.Select(Response).ToList() ?? new()
    };

    public static Fridge Entity(FridgeModel x) => new() { Name = x.Name, Purchased = x.Purchased, Retired = x.Retired };

    public static List<FridgeResponse> Response(IEnumerable<Fridge> rows) =>
        rows.Select(x => new FridgeResponse
        {
            Id = x.Id, Name = x.Name, Purchased = x.Purchased, Retired = x.Retired,
            AmountOfGroceries = x.Groceries?.Count ?? 0
        }).ToList();

    public static FridgeGrocery Entity(FridgeGroceryModel x) => new()
    {
        Name = x.Name, Description = x.Description, Amount = x.Amount, AmountType = x.AmountType,
        PurchaseDate = x.PurchaseDate, ExpirationDate = x.ExpirationDate, FridgeId = x.FridgeId,
        Image = Entity(x.Image)
    };

    public static List<FridgeGroceryResponse> Response(IEnumerable<FridgeGrocery> rows) =>
        rows.Select(x => new FridgeGroceryResponse
        {
            Id = x.Id, Name = x.Name, Description = x.Description, Amount = x.Amount, AmountType = x.AmountType,
            PurchaseDate = x.PurchaseDate, ExpirationDate = x.ExpirationDate, FridgeId = x.FridgeId,
            Image = Response(x.Image)
        }).ToList();
}
