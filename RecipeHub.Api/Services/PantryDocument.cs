using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Grocery;
using RecipeHub.Domain.Models;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public sealed class PantryDocument(RecipeHubContext db, string owner, UserSettings settings, List<PantryItemViewModel> items)
{
    public List<PantryItemViewModel> Items { get; private set; } = items;
    public string Tag => $"\"{ShoppingStore.Hash(Items)}\"";

    private static bool Valid(List<PantryItemViewModel> rows) =>
        rows != null && rows.All(r => r != null && r.Id != Guid.Empty && !string.IsNullOrWhiteSpace(r.Name)
            && !string.IsNullOrWhiteSpace(r.AmountType) && !(r.Amount < 0))
            && rows.Select(r => r.Id).Distinct().Count() == rows.Count;

    public static async Task<PantryDocument> Open(RecipeHubContext db, string owner)
    {
        var documents = await db.UserSettings.Where(s => s.UserId == owner).OrderBy(s => s.Id).ToListAsync();
        // Historical settings aren't unique per account. A single populated document
        // is unambiguous. Never choose between competing stocks or change other rows.
        var settings = documents.FirstOrDefault();
        List<PantryItemViewModel> rows = [];
        try
        {
            foreach (var document in documents)
            {
                var stock = JsonSerializer.Deserialize<List<PantryItemViewModel>>(document.PantryItems ?? "[]",
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (!Valid(stock)) throw new JsonException();
                if (stock.Count == 0) continue;
                if (rows.Count != 0) throw new ShoppingError(409, "pantry_ambiguous");
                settings = document;
                rows = stock;
            }
            return new PantryDocument(db, owner, settings, rows);
        }
        catch (JsonException) { throw new ShoppingError(409, "pantry_unreadable"); }
    }

    public void Save(List<PantryItemViewModel> rows)
    {
        if (!Valid(rows)) throw new ShoppingError(400, "invalid_pantry");
        if (settings == null)
        {
            settings = new UserSettings { UserId = owner, Theme = "Light", RecipesTheme = "Pretty", MyRecipesTheme = "Pretty" };
            db.UserSettings.Add(settings);
        }
        settings.PantryItems = JsonSerializer.Serialize(rows);
        Items = rows;
    }

    public void Deposit(IEnumerable<ShoppingContribution> purchased)
    {
        foreach (var row in purchased)
        {
            // Different units and dated lots stay separate. Never replace an unknown quantity.
            var stock = Items.FirstOrDefault(x => x.ExpirationDate == null && x.Amount.HasValue &&
                string.Equals(x.Name.Trim(), row.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.AmountType.Trim(), row.AmountType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (stock == null) Items.Add(new PantryItemViewModel {
                Id = Guid.NewGuid(), Name = row.Name, Amount = row.Amount, AmountType = row.AmountType
            });
            else stock.Amount += row.Amount;
        }
        Save(Items);
    }
}
