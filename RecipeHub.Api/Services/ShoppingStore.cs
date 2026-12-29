using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities.Grocery;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public sealed record MealOccurrence(Guid EntryId, string Date, decimal Servings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Quantity = null);

public sealed record ShoppingLine(Guid ItemId, string Name, decimal Amount, string AmountType,
    Guid? Id, string Category, string Description, DateTime? Created, string SourceWeek,
    Guid? SourceRecipeId, string SourceRecipeTitle, string SourceRecipeCreator, Guid? RecipeIngredientId,
    MealOccurrence[] Occurrences);

public sealed record ShoppingChange(Guid OperationId, string Kind, ShoppingLine[] Items, Guid[] Ids,
    string Week, Guid? SnapshotId, string Digest, int[] Accepted, bool Confirmed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string End = null);

public sealed class ShoppingError(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
}

// Invoked within the authenticated owner's transaction, including receipt lookup and pantry changes.
public sealed class ShoppingStore(RecipeHubContext db)
{
    public static string Hash(object value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static void Require(bool valid)
    {
        if (!valid) throw new ShoppingError(400, "invalid_grocery_change");
    }

    private static bool Label(string value, int limit) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= limit && !value.Any(char.IsControl);

    private static bool Date(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static void Validate(ShoppingChange change, bool planner = false)
    {
        Require(change != null && change.OperationId != Guid.Empty);
        var lines = change.Items ?? [];
        var ids = change.Ids ?? [];
        Require(lines.Length <= 1000 && ids.Length <= 5000 && !ids.Contains(Guid.Empty)
            && ids.Distinct().Count() == ids.Length);
        foreach (var line in lines)
        {
            Require(line != null && line.ItemId != Guid.Empty && Label(line.Name, 200) && Label(line.AmountType, 48)
                && line.Amount > 0 && line.Amount <= 1000000000m && decimal.Round(line.Amount, 12) == line.Amount
                && !(line.Category?.Length > 100 || line.Description?.Length > 4000 ||
                     line.SourceRecipeCreator?.Length > 256 || line.SourceRecipeTitle?.Length > 300)
                && (line.SourceWeek == null || Date(line.SourceWeek))
                && (line.Created == null || line.Created.Value.Year >= 1000)
                && (line.Occurrences == null || (line.Occurrences.Length <= 200 && line.Occurrences.All(o =>
                    o != null && o.EntryId != Guid.Empty && Date(o.Date) && o.Servings > 0))));
        }
        Require(lines.Select(l => l.ItemId).Distinct().Count() == lines.Length);
        Require(change.Kind switch
        {
            "remove" or "transfer" => ids.Length > 0 && lines.Length == 0,
            "edit" => lines.Length == 1 && ids.Length == 0,
            "add" => lines.Length > 0 && ids.Length == 0 && lines.All(l => l.SourceWeek == null),
            "planner" => planner && Date(change.Week) && lines.All(l => l.SourceWeek == change.Week),
            "week" => lines.Length > 0 && ids.Length == 0 && PlanningPeriod.Parse(change.Week, change.End, out var period)
                && lines.All(l => l.SourceWeek == change.Week && l.SourceRecipeId.HasValue &&
                    (l.Occurrences == null ? change.End == null : l.Occurrences.Length > 0 &&
                        l.Occurrences.All(o => period.Contains(o.Date) && o.Quantity == null))),
            "import" => lines.Length > 0 && ids.Length == 0 && change.SnapshotId.HasValue && change.SnapshotId != Guid.Empty,
            _ => false
        });
    }

    // Ignore device IDs, timestamps, order and decimal scale. Sorting retains identical occurrences.
    private static string Digest(ShoppingLine[] lines) => Hash(lines.Select(l => Hash(new {
        Name = l.Name.Trim().ToLowerInvariant(), Unit = l.AmountType.Trim().ToLowerInvariant(),
        Amount = l.Amount.ToString("G29", CultureInfo.InvariantCulture), l.SourceRecipeId, l.SourceWeek
    })).OrderBy(h => h, StringComparer.Ordinal).ToArray());

    public async Task<ShoppingList> Find(string owner) =>
        await db.ShoppingLists.SingleOrDefaultAsync(l => l.OwnerId == owner);

    private IQueryable<ShoppingContribution> Active(Guid listId) =>
        db.ShoppingContributions.Where(c => c.ListId == listId && c.DeletedUtc == null);

    public async Task<object> Read(ShoppingList list)
    {
        var rows = list == null ? [] : await Active(list.Id).AsNoTracking()
            .OrderBy(x => x.CreatedUtc).ThenBy(x => x.LineNumber).ThenBy(x => x.ItemId).ToListAsync();
        return new {
            listId = list?.Id, version = list?.Version ?? 0, list?.CreatedUtc, list?.ModifiedUtc,
            items = rows.Select(x => new {
                x.ItemId, id = x.IngredientId, x.Name, x.Amount, x.AmountType, x.Description, x.Category,
                created = x.OriginalCreated ?? x.CreatedUtc, x.CreatedUtc, x.ModifiedUtc,
                x.Source, x.SourceWeek, x.SourceRecipeId, x.SourceRecipeTitle, x.SourceRecipeCreator,
                x.RecipeIngredientId, x.SnapshotId, x.LineNumber, x.Stamp,
                occurrences = x.Occurrences == null ? null : JsonSerializer.Deserialize<MealOccurrence[]>(x.Occurrences)
            }).ToArray()
        };
    }

    private static object Result(ShoppingOperation op) => new {
        op.OperationId, op.Version, op.ListId, op.SnapshotId, op.Digest, op.CreatedUtc,
        accepted = op.AcceptedLines == null ? null : JsonSerializer.Deserialize<int[]>(op.AcceptedLines)
    };

    private async Task<ShoppingOperation> Receipt(Guid listId, Guid? snapshotId, string digest)
    {
        var prior = await db.ShoppingOperations.SingleOrDefaultAsync(op => op.ListId == listId && op.SnapshotId == snapshotId);
        if (prior != null && prior.Digest != digest) throw new ShoppingError(409, "snapshot_changed");
        return prior ?? await db.ShoppingOperations.SingleOrDefaultAsync(op => op.ListId == listId && op.Digest == digest);
    }

    public async Task<object> Preview(ShoppingList list, ShoppingChange change)
    {
        Validate(change);
        Require(change.Kind == "import");
        var digest = Digest(change.Items);
        var prior = list == null ? null : await Receipt(list.Id, change.SnapshotId, digest);
        return new { digest, receipt = prior == null ? null : Result(prior), server = await Read(list) };
    }

    public static string Tag(ShoppingList list) => list == null ? "\"0\"" : $"\"{list.Id}:{list.Version}\"";

    public async Task<object> Apply(string owner, ShoppingList list, string match, ShoppingChange change, string planHash = null,
        List<ContributionSlice> reviewed = null)
    {
        Validate(change, planHash != null);
        if (string.IsNullOrWhiteSpace(match)) throw new ShoppingError(428, "if_match_required");
        var hash = planHash ?? Hash(change);
        var now = DateTime.UtcNow;
        if (list != null)
        {
            var prior = await db.ShoppingOperations.FindAsync(list.Id, change.OperationId);
            if (prior != null)
            {
                if (prior.RequestHash != hash) throw new ShoppingError(409, "operation_reused");
                return Result(prior);
            }
        }

        var lines = change.Items ?? [];
        var import = change.Kind == "import";
        if (import)
        {
            Require(change.Confirmed && change.Digest == Digest(lines) && change.Accepted is { Length: > 0 }
                && change.Accepted.Distinct().Count() == change.Accepted.Length
                && change.Accepted.All(i => i >= 0 && i < lines.Length));
            var prior = list == null ? null : await Receipt(list.Id, change.SnapshotId, change.Digest);
            if (prior != null) return Result(prior);
        }
        if (match != Tag(list)) throw new ShoppingError(412, "stale_list");
        if (list == null)
        {
            list = new ShoppingList { OwnerId = owner, Id = Guid.NewGuid(), CreatedUtc = now };
            db.ShoppingLists.Add(list);
        }

        var ids = change.Ids ?? [];
        if (change.Kind == "week")
        {
            PlanningPeriod.Parse(change.Week, change.End, out var period);
            reviewed = await new WeeklyPlanner(db).Overlap(owner, list, period);
            if (reviewed.Any(s => s.Row.Source == "planner" || s.Protected) ||
                await db.WeeklyMeals.AnyAsync(m => m.OwnerId == owner && m.PlannedDate >= period.Start && m.PlannedDate <= period.End))
                throw new ShoppingError(409, "review_week_required");
        }
        foreach (var slice in reviewed ?? [])
        {
            if (slice.Protected) throw new ShoppingError(409, "review_week_required");
            if (slice.Keep.Length == 0) continue;
            // Keep the surviving quantity on its original line, with a new sync stamp.
            slice.Row.Amount -= slice.Remove;
            slice.Row.Occurrences = JsonSerializer.Serialize(slice.Keep);
            slice.Row.Stamp = change.OperationId;
        }
        var targets = change.Kind switch {
            "planner" or "week" => reviewed.Where(s => s.Keep.Length == 0).Select(s => s.Row).ToList(),
            "remove" or "transfer" => await Active(list.Id).Where(x => ids.Contains(x.ItemId)).ToListAsync(),
            _ => new List<ShoppingContribution>()
        };
        if (ids.Length != 0 && targets.Count != ids.Length) throw new ShoppingError(404, "item_missing");
        if (change.Kind == "transfer")
        {
            var pantry = await PantryDocument.Open(db, owner);
            pantry.Deposit(targets);
        }
        foreach (var row in targets)
        {
            row.DeletedUtc = row.ModifiedUtc = now;
            row.Stamp = change.OperationId;
        }

        if (change.Kind == "edit")
        {
            var line = lines.Single();
            var row = await Active(list.Id).SingleOrDefaultAsync(x => x.ItemId == line.ItemId)
                ?? throw new ShoppingError(404, "item_missing");
            row.Name = line.Name;
            row.IngredientId = line.Id;
            row.Amount = line.Amount;
            row.AmountType = line.AmountType;
            row.Category = line.Category;
            row.Stamp = change.OperationId;
            row.ModifiedUtc = now;
        }
        else if (lines.Length > 0)
        {
            var selected = import ? change.Accepted : Enumerable.Range(0, lines.Length).ToArray();
            if (await Active(list.Id).CountAsync() - targets.Count + selected.Length > 5000)
                throw new ShoppingError(409, "list_full");
            var keys = selected.Select(i => lines[i].ItemId).ToArray();
            if (await db.ShoppingContributions.AnyAsync(x => x.ListId == list.Id && keys.Contains(x.ItemId)))
                throw new ShoppingError(409, "item_exists");
            foreach (var i in selected)
            {
                var l = lines[i];
                db.ShoppingContributions.Add(new ShoppingContribution {
                    ListId = list.Id, ItemId = l.ItemId, IngredientId = l.Id, Name = l.Name,
                    Amount = l.Amount, AmountType = l.AmountType, Description = l.Description, Category = l.Category,
                    Source = planHash != null ? "planner" : l.SourceWeek != null ? "week" : l.SourceRecipeId != null || !string.IsNullOrWhiteSpace(l.SourceRecipeTitle) ? "recipe" : "manual",
                    SourceWeek = l.SourceWeek, SourceRecipeId = l.SourceRecipeId, RecipeIngredientId = l.RecipeIngredientId,
                    SourceRecipeTitle = l.SourceRecipeTitle, SourceRecipeCreator = l.SourceRecipeCreator,
                    Occurrences = l.Occurrences == null ? null : JsonSerializer.Serialize(l.Occurrences),
                    OriginalCreated = import ? l.Created : null, SnapshotId = import ? change.SnapshotId : null,
                    LineNumber = import ? i : null, Stamp = change.OperationId, CreatedUtc = now, ModifiedUtc = now
                });
            }
        }
        list.ModifiedUtc = now;
        var receipt = new ShoppingOperation {
            ListId = list.Id, OperationId = change.OperationId, Kind = change.Kind, RequestHash = hash,
            Version = ++list.Version, CreatedUtc = now, SnapshotId = import ? change.SnapshotId : null,
            Digest = import ? change.Digest : null, AcceptedLines = import ? JsonSerializer.Serialize(change.Accepted) : null
        };
        db.ShoppingOperations.Add(receipt);
        return Result(receipt);
    }
}
