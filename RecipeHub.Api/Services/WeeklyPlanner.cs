using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Grocery;
using RecipeHub.Domain.Models;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public record Portion(string Name, decimal Amount, string AmountType);
public record Dish(string Title, Guid? RecipeId, decimal Kcal, decimal Protein, int Minutes,
    string Instructions, bool Batch, Portion[] Items);
public record WeekProposal(Guid OperationId, DateTime Start, int Adults, Dish[][] Days,
    string PantryTag, bool Replace, bool Confirmed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? UsePantry = null);
public sealed record ContributionSlice(ShoppingContribution Row, decimal Remove, MealOccurrence[] Keep, bool Protected);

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
            p.Start.Kind != DateTimeKind.Unspecified || p.Start != p.Start.Date || p.Adults is < 1 or > 10 ||
            p.Days?.Length is not (>= 1 and <= 14) || p.Start.AddDays(p.Days.Length - 1).Year > 9998 || p.Days.Any(day => day?.Length != 4) ||
            p.Days.SelectMany(d => d).Any(d => d == null || !Label(d.Title, 300) ||
                d.RecipeId == Guid.Empty || d.Kcal is <= 0 or > 20000 || d.Protein is < 0 or > 2000 ||
                d.Minutes is < 0 or > 1440 || d.Instructions?.Length > 12000 ||
                d.RecipeId == null && string.IsNullOrWhiteSpace(d.Instructions) ||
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

    private static (string Name, string Unit) Identity(Portion i) => (Key(i.Name), Unit(i.AmountType).Unit);
    private static decimal BaseAmount(Portion i) => i.Amount * Unit(i.AmountType).Factor;
    private static Serving Read(WeeklyMeal m) => JsonSerializer.Deserialize<Serving>(m.Document);

    // Allocate stock once, in date/slot order. Reservations live on private meals,
    // so replacing a period releases just those portions, including fully stocked meals.
    public async Task<List<PantryItemViewModel>> Available(string owner, PlanningPeriod period,
        List<PantryItemViewModel> pantry, DateTime today)
    {
        if (pantry.Count == 0) return [];
        var firstUse = period.Start > today ? period.Start : today;
        var stock = pantry.Where(x => x.Amount > 0 && !(x.ExpirationDate?.Date < today))
            .OrderBy(x => x.ExpirationDate ?? DateTime.MaxValue).Select(x =>
            new PantryItemViewModel { Id = x.Id, Name = x.Name, AmountType = Unit(x.AmountType).Unit,
                Amount = Math.Min(x.Amount.Value, 1000000000m) * Unit(x.AmountType).Factor,
                ExpirationDate = x.ExpirationDate }).ToList();
        var outside = await db.WeeklyMeals.AsNoTracking().Where(m => m.OwnerId == owner &&
            m.PlannedDate >= today && (m.PlannedDate < period.Start || m.PlannedDate > period.End)).ToArrayAsync();
        foreach (var meal in outside.OrderBy(m => m.PlannedDate))
            foreach (var used in Read(meal).Reserved ?? [])
                Take(stock, used, meal.PlannedDate);
        return stock.Where(l => l.Amount > 0 && !(l.ExpirationDate?.Date < firstUse)).ToList();
    }

    private static decimal Take(List<PantryItemViewModel> stock, Portion requested, DateTime useDate)
    {
        var left = requested.Amount;
        foreach (var lot in stock.Where(l => l.Amount > 0 && !(l.ExpirationDate?.Date < useDate) && Key(l.Name) == Key(requested.Name)
            && l.AmountType == requested.AmountType))
        {
            var amount = Math.Min(lot.Amount.Value, left);
            lot.Amount -= amount;
            left -= amount;
            if (left == 0) break;
        }
        return requested.Amount - left;
    }

    private static (WeeklyMeal[] Meals, ShoppingLine[] Lines) Allocate(string owner, WeekProposal p,
        PlanningPeriod period, List<PantryItemViewModel> stock)
    {
        var meals = new List<WeeklyMeal>();
        var rows = new List<(Portion Item, MealOccurrence Usage)>();
        for (var day = 0; day < period.Days; day++)
        for (var slot = 0; slot < Slots.Length; slot++)
        {
            var dish = p.Days[day][slot];
            var id = Guid.NewGuid();
            var date = p.Start.AddDays(day);
            var reserved = new List<Portion>();
            foreach (var group in dish.Items.GroupBy(Identity))
            {
                var total = new Portion(group.First().Name.Trim(), decimal.Round(p.Adults * group.Sum(BaseAmount), 12), group.Key.Unit);
                var used = Take(stock, total, date);
                if (used > 0) reserved.Add(total with { Amount = used });
                var buy = decimal.Round(total.Amount - used, 12);
                if (buy > 0) rows.Add((total, new(id, PlanningPeriod.Iso(date), p.Adults, buy)));
            }
            meals.Add(new WeeklyMeal { Id = id, OwnerId = owner, PlannedDate = date, MealSlot = Slots[slot],
                Document = JsonSerializer.Serialize(new Serving(p.Adults, dish, reserved.ToArray())) });
        }
        var lines = rows.GroupBy(r => Identity(r.Item)).Select(g => new ShoppingLine(Guid.NewGuid(),
            g.First().Item.Name, g.Sum(r => r.Usage.Quantity.Value), g.Key.Unit, null, null, null, null,
            period.First, null, null, null, null, g.Select(r => r.Usage).ToArray())).ToArray();
        if (lines.Length > 1000 || lines.Any(i => i.Amount > 1000000000)) throw new ShoppingError(400, "week_too_large");
        return (meals.ToArray(), lines);
    }

    public async Task<List<ContributionSlice>> Overlap(string owner, ShoppingList list, PlanningPeriod period, HashSet<Guid> retained = null)
    {
        var slices = new List<ContributionSlice>();
        if (list == null) return slices;
        var rows = await db.ShoppingContributions.Where(x => x.ListId == list.Id && x.DeletedUtc == null &&
            x.SourceWeek != null && (x.Source == "planner" || x.Source == "week")).OrderBy(x => x.ItemId).ToArrayAsync();
        var legacy = new Dictionary<DateTime, WeeklyMeal[]>();
        foreach (var row in rows)
        {
            if (!PlanningPeriod.Parse(row.SourceWeek, null, out var original)) continue;
            var uses = row.Occurrences == null ? [] : JsonSerializer.Deserialize<MealOccurrence[]>(row.Occurrences);
            var protect = row.ModifiedUtc != row.CreatedUtc;
            if (uses.Length == 0)
            {
                if (original.End < period.Start || original.Start > period.End) continue;
                if (original.Start >= period.Start && original.End <= period.End)
                {
                    slices.Add(new(row, row.Amount, [], protect));
                    continue;
                }
                // Legacy planner rows aggregated a Monday week after pantry deduction.
                // Reconstruct from the private snapshots, allocating stock to earliest uses.
                if (row.Source == "planner")
                {
                    if (!legacy.TryGetValue(original.Start, out var meals))
                        legacy[original.Start] = meals = await db.WeeklyMeals.AsNoTracking().Where(m => m.OwnerId == owner &&
                            m.PlannedDate >= original.Start && m.PlannedDate <= original.End).ToArrayAsync();
                    var left = row.Amount;
                    var allocations = new List<MealOccurrence>();
                    foreach (var meal in meals.OrderByDescending(m => m.PlannedDate).ThenByDescending(m => m.MealSlot))
                    {
                        var serving = Read(meal);
                        var amount = Math.Min(left, serving.Adults * serving.Dish.Items
                            .Where(i => Identity(i) == (Key(row.Name), row.AmountType)).Sum(BaseAmount));
                        if (amount > 0) allocations.Add(new(meal.Id, PlanningPeriod.Iso(meal.PlannedDate), serving.Adults, amount));
                        left -= amount;
                    }
                    if (left == 0 && meals.Length == 28) uses = allocations.ToArray();
                }
                if (uses.Length == 0) { slices.Add(new(row, row.Amount, [], true)); continue; }
            }
            var keep = uses.Where(o => !period.Contains(o.Date) || retained?.Contains(o.EntryId) == true).ToArray();
            if (keep.Length == uses.Length) continue;
            var removed = keep.Length == 0 ? row.Amount : row.Source == "planner"
                ? row.Amount - keep.Sum(o => o.Quantity.Value)
                : decimal.Round(row.Amount * (1 - keep.Sum(o => o.Servings) / uses.Sum(o => o.Servings)), 12);
            slices.Add(new(row, removed, keep, protect || removed <= 0 || keep.Length > 0 && removed >= row.Amount));
        }
        return slices;
    }

    public async Task<object> Review(string owner, WeekProposal p, string match, bool? usePantry = null, DateTime? today = null)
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
        var period = new PlanningPeriod(p.Start, p.Start.AddDays(p.Days.Length - 1));
        var end = period.End.AddDays(1);
        var stock = (usePantry ?? p.UsePantry ?? true) ? await Available(owner, period, pantry.Items,
            today ?? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen").Date) : [];
        var (meals, items) = Allocate(owner, p, period, stock);
        var needs = items.Select(i => new Portion(i.Name, i.Amount, i.AmountType)).ToArray();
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
        var slices = await Overlap(owner, list, period, existing.Where(x => x.RepeatWeekly).Select(x => x.Id).ToHashSet());
        var old = slices.Select(s => new Portion(s.Row.Name, s.Remove, s.Row.AmountType)).ToArray();
        var current = existing.SelectMany(x => Enumerable.Range(0, period.Days).Select(i => p.Start.AddDays(i))
            .Where(date => x.PlannedDate == date || x.RepeatWeekly && date > x.PlannedDate &&
                date.DayOfWeek == x.PlannedDate.DayOfWeek && !(date > x.RepeatUntil))
            .Select(date => new { x.Id, plannedDate = date, x.MealSlot, x.Servings, x.RepeatWeekly,
                x.RepeatUntil, x.Notes, x.Position, x.RecipeId, x.Recipe.Title })).ToArray();
        var tag = "\"" + ShoppingStore.Hash(new { owner, hash, needs, old, current, saved, list = ShoppingStore.Tag(list),
            preferences = (await db.ShoppingPreferences.FindAsync(owner))?.Document }) + "\"";
        var blocked = slices.Any(s => s.Protected) || !p.Replace && (saved.Count > 0 || old.Length > 0);
        if (match == null)
            return new { tag, needs, old, current, previous = saved.Select(Entry), blocked };
        if (match != tag) throw new ShoppingError(412, "review_changed");
        if (blocked) throw new ShoppingError(409, "week_already_imported");

        // Stage grocery changes and the durable operation receipt before the meal inserts.
        var change = new ShoppingChange(p.OperationId, "planner", items, null, period.First, null, null, null, true);
        var receipt = await store.Apply(owner, list, ShoppingStore.Tag(list), change, hash, slices);
        if (p.Replace)
        {
            db.PlannedRecipes.RemoveRange(existing.Where(x => !x.RepeatWeekly));
            db.WeeklyMeals.RemoveRange(saved);
            await db.SaveChangesAsync(); // release unique slots inside the same transaction
        }
        db.WeeklyMeals.AddRange(meals);
        return receipt;
    }

    private record Serving(int Adults, Dish Dish, Portion[] Reserved = null);
    public static FoodPlanEntryResponse Entry(WeeklyMeal row)
    {
        var (adults, dish, _) = Read(row);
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
