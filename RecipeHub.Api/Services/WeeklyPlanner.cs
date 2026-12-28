using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public record Portion(string Name, decimal Amount, string AmountType);
public record Dish(string Title, Guid? RecipeId, decimal Kcal, decimal Protein, int Minutes,
    string Instructions, bool Batch, Portion[] Items);
public record WeekProposal(Guid OperationId, DateTime Start, int Adults, Dish[][] Days,
    string PantryTag, bool Replace, bool Confirmed);

// Both calls run under ShoppingController's owner lock. Only confirmation stages writes.
public sealed class WeeklyPlanner(RecipeHubContext db)
{
    private static readonly string[] Slots = ["Breakfast", "Lunch", "Dinner", "Snack"];
    private static string Key(string value) => Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", " ");
    private static bool Label(string value, int max) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= max && !value.Any(char.IsControl);

    private static void Validate(WeekProposal p)
    {
        if (p == null || p.OperationId == Guid.Empty || p.Start.Year is < 1000 or > 9998 ||
            p.Start.DayOfWeek != DayOfWeek.Monday || p.Start != p.Start.Date || p.Adults is < 1 or > 10 ||
            p.Days?.Length != 7 || p.Days.Any(day => day?.Length != 4) ||
            p.Days.SelectMany(d => d).Any(d => d == null || !Label(d.Title, 300) ||
                d.RecipeId == Guid.Empty || d.Kcal is <= 0 or > 20000 || d.Protein is < 0 or > 2000 ||
                d.Minutes is < 0 or > 1440 || d.Instructions?.Length > 12000 ||
                d.Items?.Length is not (>= 1 and <= 100) || d.Items.Any(i => i == null ||
                    !Label(i.Name, 200) || !Label(i.AmountType, 48) || i.Amount is <= 0 or > 1000000)))
            throw new ShoppingError(400, "invalid_week");
    }

    private static (string Unit, decimal Factor) Unit(string unit) => Key(unit).TrimEnd('.') switch
    {
        "g" or "gram" or "grams" => ("Gram", 1),
        "kg" or "kilogram" or "kilograms" => ("Gram", 1000),
        "mg" or "milligram" or "milligrams" => ("Gram", .001m),
        "oz" or "ounce" or "ounces" => ("Gram", 28.349523125m),
        "lb" or "lbs" or "pound" or "pounds" => ("Gram", 453.59237m),
        "ml" or "milliliter" or "milliliters" or "millilitre" or "millilitres" => ("Milliliter", 1),
        "l" or "liter" or "liters" or "litre" or "litres" => ("Milliliter", 1000),
        "cl" or "centiliter" or "centiliters" => ("Milliliter", 10),
        "dl" or "deciliter" or "deciliters" => ("Milliliter", 100),
        "tsp" or "teaspoon" or "teaspoons" or "tsk" => ("Milliliter", 5),
        "tbsp" or "tablespoon" or "tablespoons" or "spsk" => ("Milliliter", 15),
        "piece" or "pieces" or "pcs" or "pc" or "stk" or "styk" or "stykker" => ("Piece", 1),
        _ => (Key(unit), 1)
    };

    private static Portion[] Needs(WeekProposal p, List<PantryItemViewModel> stock)
    {
        var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen").Date;
        var lines = p.Days.SelectMany(day => day).SelectMany(d => d.Items)
            .GroupBy(i => (Name: Key(i.Name), Unit: Unit(i.AmountType).Unit));
        var result = new List<Portion>();
        foreach (var group in lines)
        {
            var needed = p.Adults * group.Sum(i => i.Amount * Unit(i.AmountType).Factor);
            foreach (var lot in stock.Where(l => l.Amount > 0 && !(l.ExpirationDate?.Date < today)
                && Key(l.Name) == group.Key.Name && Unit(l.AmountType).Unit == group.Key.Unit))
                needed -= Math.Min(lot.Amount.Value, 1000000000m) * Unit(lot.AmountType).Factor;
            if (needed > .000000001m)
                result.Add(new(group.First().Name.Trim(), decimal.Round(needed, 12), group.Key.Unit));
        }
        if (result.Count > 1000 || result.Any(i => i.Amount > 1000000000))
            throw new ShoppingError(400, "week_too_large");
        return result.ToArray();
    }

    public async Task<object> Review(string owner, WeekProposal p, string match, bool usePantry = true)
    {
        Validate(p);
        var store = new ShoppingStore(db);
        var list = await store.Find(owner);
        var hash = ShoppingStore.Hash(p with { Confirmed = false });
        if (match != null)
        {
            if (!p.Confirmed || match == "") throw new ShoppingError(428, "confirmation_required");
            if (list != null && await db.ShoppingOperations.FindAsync(list.Id, p.OperationId) is { } prior)
            {
                if (prior.Kind != "planner" || prior.RequestHash != hash) throw new ShoppingError(409, "operation_reused");
                return new { prior.OperationId, prior.Version, replay = true };
            }
        }
        var pantry = await PantryDocument.Open(db, owner);
        if (p.PantryTag != pantry.Tag) throw new ShoppingError(412, "pantry_changed");
        var needs = Needs(p, usePantry ? pantry.Items : []);
        var week = p.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var end = p.Start.AddDays(7);
        var saved = await db.WeeklyMeals.Where(x => x.OwnerId == owner && x.PlannedDate >= p.Start && x.PlannedDate < end)
            .OrderBy(x => x.Id).ToListAsync();
        var existing = await db.PlannedRecipes.Include(x => x.Recipe)
            .Where(x => x.UserId == owner && x.PlannedDate < end &&
                (x.PlannedDate >= p.Start || x.RepeatWeekly && (x.RepeatUntil == null || x.RepeatUntil >= p.Start)))
            .OrderBy(x => x.Id).ToListAsync();
        var library = p.Days.SelectMany(day => day).Where(d => d.RecipeId.HasValue)
            .Select(d => d.RecipeId.Value).Distinct().ToList();
        if (library.Count > 0 && await db.Recipes.CountAsync(x => library.Contains(x.Id)) != library.Count)
            throw new ShoppingError(412, "recipe_missing");
        var old = list == null ? [] : await db.ShoppingContributions.Where(x =>
            x.ListId == list.Id && x.SourceWeek == week && x.DeletedUtc == null)
            .OrderBy(x => x.ItemId).Select(x => new { x.Name, x.Amount, x.AmountType }).ToArrayAsync();
        var current = existing.Select(x => new { x.Id, x.PlannedDate, x.MealSlot, x.Servings,
            x.RepeatWeekly, x.RepeatUntil, x.Notes, x.Position, x.RecipeId, x.Recipe.Title }).ToArray();
        var tag = "\"" + ShoppingStore.Hash(new { owner, hash, needs, current, saved, list = ShoppingStore.Tag(list),
            preferences = (await db.ShoppingPreferences.FindAsync(owner))?.Document }) + "\"";
        var blocked = !p.Replace && (saved.Count > 0 || old.Length > 0);
        if (match == null)
            return new { tag, needs, old, current, previous = saved.Select(Entry), blocked };
        if (match != tag) throw new ShoppingError(412, "review_changed");
        if (blocked) throw new ShoppingError(409, "week_already_imported");

        // Stage grocery changes and the durable operation receipt before the meal inserts.
        var items = needs.Select(i => new ShoppingLine(Guid.NewGuid(), i.Name, i.Amount, i.AmountType,
            null, null, null, null, week, null, null, null, null, null)).ToArray();
        var change = new ShoppingChange(p.OperationId, "planner", items, null, week, null, null, null, true);
        var receipt = await store.Apply(owner, list, ShoppingStore.Tag(list), change, hash);
        if (p.Replace)
        {
            db.PlannedRecipes.RemoveRange(existing.Where(x => !x.RepeatWeekly));
            db.WeeklyMeals.RemoveRange(saved);
            await db.SaveChangesAsync(); // release unique slots inside the same transaction
        }
        for (var day = 0; day < 7; day++)
        for (var slot = 0; slot < Slots.Length; slot++)
            db.WeeklyMeals.Add(new WeeklyMeal {
                Id = Guid.NewGuid(), OwnerId = owner, PlannedDate = p.Start.AddDays(day), MealSlot = Slots[slot],
                Document = JsonSerializer.Serialize(new Serving(p.Adults, p.Days[day][slot]))
            });
        return receipt;
    }

    private record Serving(int Adults, Dish Dish);
    public static FoodPlanEntryResponse Entry(WeeklyMeal row)
    {
        var (adults, dish) = JsonSerializer.Deserialize<Serving>(row.Document);
        return new FoodPlanEntryResponse {
            Id = row.Id, UserId = row.OwnerId, RecipeId = row.Id, PrivateMeal = true, LibraryRecipeId = dish.RecipeId,
            PlannedDate = row.PlannedDate, OccurrenceDate = row.PlannedDate, MealSlot = row.MealSlot,
            Servings = adults, Position = Array.IndexOf(Slots, row.MealSlot),
            Recipe = new RecipeResponse {
                Id = row.Id, Title = dish.Title, Portions = "1", Instructions = dish.Instructions,
                Calories = dish.Kcal, ProteinGrams = dish.Protein, PreparationMinutes = dish.Minutes,
                CanBeFrozen = dish.Batch, Ingredients = dish.Items.Select(i => new IngredientResponse {
                    Name = i.Name, Amount = i.Amount, AmountType = i.AmountType
                }).ToList()
            }
        };
    }
}
