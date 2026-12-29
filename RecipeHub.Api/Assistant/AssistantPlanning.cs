using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Services;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Infrastructure;
using Location = RecipeHub.Api.Controllers.ShoppingController.Preferences;

namespace RecipeHub.Api.Assistant;

public sealed record PeriodRequest(Guid OperationId, string Start, string End, int? Budget, string Language, string[] Avoid = null);

public sealed class AssistantPlanning(RecipeHubContext db, AssistantAccess auth, AssistantOptions options,
    PlanningWorker worker, IGroceryOfferService offers, IFoodPlanService plans)
{
    private sealed record Generated(Dish[][] Days, JsonElement Report);
    private sealed record Snapshot(WeekProposal Proposal, string Inputs, string Tag, JsonElement Report,
        JsonElement Changes, bool Blocked, bool Replace, bool UsePantry, string Request);
    private static readonly JsonSerializerOptions Json = PlanningWorker.Json;
    private static ShoppingError Missing() => new(404, "not_found");
    private static ShoppingError Stale() => new(412, "review_changed");
    private DateTime LocalDay => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(auth.Now, "Europe/Copenhagen").Date;
    private string Today => PlanningPeriod.Iso(LocalDay);
    private static Guid Browser(string owner, string session) =>
        Guid.ParseExact(ShoppingStore.Hash(new { owner, session, purpose = "owner-review" })[..32], "N");

    private IQueryable<Recipe> Owned(string owner) => db.Recipes.AsNoTracking().Where(r => r.Creator.Id == owner);
    public async Task<object> List(string owner, int offset) => new {
        offset, recipes = await Owned(owner).OrderBy(r => r.Id).Skip(offset).Take(50)
            .Select(r => new { r.Id, r.Title, r.Portions, r.Calories, r.ProteinGrams, r.CanBeFrozen }).ToArrayAsync()
    };

    private static async Task<JsonElement[]> Recipes(IQueryable<Recipe> source, string owner)
    {
        var rows = await source.Select(r => new {
            owned = r.Creator.Id == owner, r.Id, r.Title, r.Description, r.Instructions, r.Portions, r.PreparationMinutes, r.CookingMinutes,
            r.Language, r.CanBeFrozen, r.Calories, r.ProteinGrams, r.CarbohydrateGrams, r.FatGrams,
            ingredients = r.RecipeIngredients.OrderBy(i => i.GroupOrder).ThenBy(i => i.IngredientOrder)
                .ThenBy(i => i.Id).Select(i => new {
                    i.Ingredient.Name, i.Ingredient.Description, i.Amount, i.AmountType
                }).ToList()
        }).ToArrayAsync();
        return rows.Select(r => JsonSerializer.SerializeToElement(r, Json)).ToArray();
    }
    public async Task<object> Recipe(string owner, Guid id) =>
        (await Recipes(Owned(owner).Where(r => r.Id == id), owner)).Cast<object>().SingleOrDefault() ?? throw Missing();

    public async Task<object> Week(string owner, PlanningPeriod period)
    {
        var (start, end) = period;
        var existing = await plans.Get(owner, start, end);
        var meals = await db.WeeklyMeals.AsNoTracking().Where(m => m.OwnerId == owner &&
            m.PlannedDate >= start && m.PlannedDate <= end).ToArrayAsync();
        return new { start = period.First, end = period.Last, dayCount = period.Days, entries = existing.Concat(meals.Select(WeeklyPlanner.Entry))
            .OrderBy(x => x.OccurrenceDate).ThenBy(x => x.Position).Select(x => new {
                occurrenceDate = PlanningPeriod.Iso(x.OccurrenceDate), x.MealSlot, x.Servings, x.RepeatWeekly, x.Recipe?.Title,
                x.Recipe?.Calories, x.Recipe?.ProteinGrams
            }).ToArray() };
    }
    public async Task<object> Groceries(string owner, int offset)
    {
        var list = await new ShoppingStore(db).Find(owner);
        var items = list == null ? [] : await db.ShoppingContributions.AsNoTracking()
            .Where(x => x.ListId == list.Id && x.DeletedUtc == null).OrderBy(x => x.ItemId)
            .Skip(offset).Take(100).Select(x => new { x.Name, x.Amount, x.AmountType, x.Source, x.SourceWeek }).ToArrayAsync();
        return new { version = list?.Version ?? 0, offset, items };
    }

    private async Task<(Targets Targets, Location Place)> Preferences(string owner)
    {
        var profile = await db.AssistantAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner);
        var saved = await db.ShoppingPreferences.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner);
        return (profile?.Preferences == null ? null : JsonSerializer.Deserialize<Targets>(profile.Preferences),
            saved == null ? null : JsonSerializer.Deserialize<Location>(saved.Document));
    }
    public async Task<object> Settings(string owner)
    {
        var (planning, p) = await Preferences(owner);
        return new { planning, hasLocation = p?.Latitude != null && p.Longitude != null, p?.RadiusKm,
            p?.PreferredChains, p?.ExcludedChains, p?.Memberships, p?.VisitCost, p?.MinimumSavings,
            today = Today, timezone = "Europe/Copenhagen" };
    }

    private async Task<GroceryOfferSearchResponse> Find(Location p, Targets targets, string[] names)
    {
        if (p?.Latitude == null || p.Longitude == null) throw new ShoppingError(409, "save_location_first");
        var query = new GroceryOfferSearchViewModel {
            Latitude = p.Latitude.Value, Longitude = p.Longitude.Value, RadiusKm = p.RadiusKm,
            PreferredChains = p.PreferredChains.ToList(), ExcludedChains = p.ExcludedChains.ToList(),
            Avoid = targets?.Avoid.ToList() ?? [], ShoppingPreference = targets?.Economy == true ? "budget" : "deals",
            SkipCampaigns = targets?.UseCampaigns == false, IngredientNames = names.Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 100).Take(16).ToList()
        };
        try
        {
            if (query.IngredientNames.Count > 0 && offers.IsConfigured(query))
                return await offers.FindNearbyOffersAsync(query);
        }
        catch (GroceryOfferProviderException e) { return Unavailable(e.StatusCode switch {
            429 => "limited", 408 or 504 => "timeout", _ => "unavailable"
        }); }
        catch (OperationCanceledException) { return Unavailable("timeout"); }
        catch (TimeoutException) { return Unavailable("timeout"); }
        catch (System.Net.Http.HttpRequestException) { return Unavailable("unavailable"); }
        return Unavailable("unconfigured");

        GroceryOfferSearchResponse Unavailable(string status) => new() {
            Providers = [new("catalogue", status, 0, 0, 0, 0)], UnmatchedIngredients = names.ToList(), GeneratedAtUtc = auth.Now
        };
    }

    public async Task<object> Search(string owner, string[] names)
    {
        var (targets, place) = await Preferences(owner);
        var result = await Find(place, targets, names);
        return new { result.Providers, result.UnmatchedIngredients, storesCovered = result.Stores.Count,
            result.GeneratedAtUtc, offers = result.Offers.Take(80).Select(x => new {
                x.IngredientName, x.ProductName, x.Price, x.Currency, x.PriceKind, x.PriceStatus, x.Provider,
                x.PackageSize, x.ChainName, x.StoreName, x.LocationUnknown, x.MatchQuality, x.MembershipRequired,
                x.BundleQuantity, x.MinimumQuantity, x.MaximumQuantity, x.ValidFrom, x.ValidTo
            }).ToArray() };
    }

    private async Task<(Targets Targets, Location Place, JsonElement[] Library, PantryDocument Pantry,
        List<PantryItemViewModel> Stock, string Fingerprint)> Inputs(string owner, PlanningPeriod period)
    {
        var (targets, place) = await Preferences(owner);
        if (targets == null) throw new ShoppingError(409, "save_targets_first");
        if (place == null) throw new ShoppingError(409, "save_location_first");
        var pantry = await PantryDocument.Open(db, owner);
        // Keep the EF publication filter, including for recipes with a private marker.
        var library = await Recipes(db.Recipes.AsNoTracking().Where(r => r.Calories > 0 && r.ProteinGrams > 0 &&
            r.PreparationMinutes != null && r.CookingMinutes != null && r.Instructions.Trim() != "" &&
            r.Instructions.Length <= 12000 && r.RecipeIngredients.Count >= 1 && r.RecipeIngredients.Count <= 100)
            .OrderByDescending(r => r.Creator.Id == owner).ThenBy(r => r.Id).Take(100), owner);
        var stock = targets.UsePantry ? await new WeeklyPlanner(db).Available(owner, period, pantry.Items, LocalDay) : [];
        return (targets, place, library, pantry, stock,
            ShoppingStore.Hash(new { targets, place, library, pantry.Tag, stock, Today }));
    }

    private async Task<AssistantDraft> Draft(string owner, Guid grant, Guid id)
    {
        var row = await db.AssistantDrafts.FindAsync(owner, id);
        return row == null || row.GrantId != grant || row.ExpiresUtc <= auth.Now ? throw Missing() : row;
    }
    private static Snapshot Data(AssistantDraft row) => JsonSerializer.Deserialize<Snapshot>(row.Document, Json);
    private object Present(AssistantDraft row)
    {
        var data = Data(row);
        var period = Period(data);
        return new { row.OperationId, row.Approved, expiresUtc = DateTime.SpecifyKind(row.ExpiresUtc, DateTimeKind.Utc),
            version = ShoppingStore.Hash(row.Document),
            reviewUrl = options.Web + "/assistant?draft=" + row.OperationId, start = period.First, end = period.Last,
            dayCount = period.Days, data.Proposal.Adults,
            data.Proposal.Days, data.Report, data.Changes, data.Replace, data.Blocked };
    }
    public async Task<object> Preview(string owner, Guid grant, Guid id) => Present(await Draft(owner, grant, id));

    private async Task CheckAccess(string token, Guid grant)
    {
        if ((await auth.Authenticate(token)).Grant?.Id != grant) throw new ShoppingError(401, "invalid_token");
    }

    private static PlanningPeriod Period(Snapshot data) =>
        new(data.Proposal.Start, data.Proposal.Start.AddDays(data.Proposal.Days.Length - 1));

    public async Task<IResult> PrepareForOwner(string owner, PeriodRequest body, CancellationToken stop)
    {
        if (body.OperationId == Guid.Empty || !PlanningPeriod.Parse(body.Start, body.End, out var period) ||
            body.Budget is < 1 or > 100000 || body.Language is not ("en" or "da" or null))
            throw new ShoppingError(400, "invalid_period");
        var user = await auth.Eligible(owner) ?? throw Missing();
        var grant = Browser(owner, RecipeHub.ApplicationService.Auth.JwtFactory.SessionVersion(user));
        return Results.Json(await Prepare(owner, grant, null, body.OperationId, period.Start,
            body.Language, body.Budget, stop, period.End, body.Avoid));
    }

    public async Task<object> Prepare(string owner, Guid grant, string token, Guid id, DateTime start,
        string language, int? budget, CancellationToken stop, DateTime? end = null, string[] avoid = null)
    {
        var period = new PlanningPeriod(start, end ?? start.AddDays(6));
        if (!period.Valid || grant == Guid.Empty && (period.Days != 7 || start.DayOfWeek != DayOfWeek.Monday))
            throw new ShoppingError(400, "invalid_period");
        if (avoid is { Length: > 30 }) throw new ShoppingError(400, "invalid_avoid");
        var request = ShoppingStore.Hash(new { start, period.End, language, budget, avoid });
        var prior = await db.AssistantDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner && x.OperationId == id);
        if (prior != null) return Repeat(prior);
        if (await Operation(owner, id) != null) throw new ShoppingError(409, "operation_reused");

        // No owner lock or database transaction while fetching prices or running the TS planner.
        var (targets, place, recipes, pantry, stock, fingerprint) = await Inputs(owner, period);
        if (grant == Guid.Empty && (!options.WeeklyEnabled || !targets.Weekly || targets.Language != language ||
            !await WeeklySchedule.Allowed(db, auth, owner, id))) throw Missing();
        if (avoid is { Length: > 0 })
        {
            // Extra Grocery Planner exclusions apply to this proposal only.
            targets = targets with { Avoid = targets.Avoid.Concat(avoid).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() };
            targets.Validate();
        }
        language ??= targets.Language;
        var day = Today;
        var shopping = new { place.PreferredChains, place.ExcludedChains, place.Memberships, place.VisitCost, place.MinimumSavings };
        var names = await worker.Run<string[]>(new { targets, recipes, stock, language, day, start = period.First, days = period.Days, budget }, stop);
        var prices = await Find(place, targets, names);
        var generated = await worker.Run<Generated>(new {
            targets, recipes, stock, language, day, start = period.First, days = period.Days, budget, prices, options = shopping
        }, stop) ?? throw new ShoppingError(409, "no_plan");
        if (generated.Days?.Length != period.Days) throw new ShoppingError(503, "worker_failed");
        var proposal = new WeekProposal(id, start, targets.Adults, generated.Days, pantry.Tag, true, false);

        db.ChangeTracker.Clear();
        await using var tx = await auth.Lock(owner);
        if (grant == Guid.Empty)
        {
            if (!await WeeklySchedule.Allowed(db, auth, owner, id) || WeeklySchedule.Monday(auth.Now) != start)
                throw Missing();
            var profile = await db.AssistantAccounts.FindAsync(owner);
            WeeklySchedule.Store(profile, targets, WeeklySchedule.Read(profile) with { Complete = true });
        }
        else if (token != null) await CheckAccess(token, grant);
        else if (await auth.Eligible(owner) is not { } user ||
            grant != Browser(owner, RecipeHub.ApplicationService.Auth.JwtFactory.SessionVersion(user))) throw Missing();
        if (await db.AssistantDrafts.FindAsync(owner, id) is { } race) return Repeat(race);
        if ((await Inputs(owner, period)).Fingerprint != fingerprint) throw Stale();
        if (await Operation(owner, id) != null) throw new ShoppingError(409, "operation_reused");
        var planner = new WeeklyPlanner(db);
        var review = JsonSerializer.SerializeToElement(await planner.Review(owner, proposal, null, targets.UsePantry, LocalDay), Json);
        var occurrences = review.GetProperty("current").EnumerateArray().Select(e => new {
            plannedDate = e.GetProperty("plannedDate"), mealSlot = e.GetProperty("mealSlot"),
            title = e.GetProperty("title"), servings = e.GetProperty("servings"),
            repeatWeekly = e.GetProperty("repeatWeekly").GetBoolean()
        }).ToArray();
        var previous = review.GetProperty("previous").EnumerateArray().Select(e => new {
            plannedDate = e.GetProperty("plannedDate"), mealSlot = e.GetProperty("mealSlot"),
            title = e.GetProperty("recipe").GetProperty("title"), servings = e.GetProperty("servings")
        }).ToArray();
        var old = review.GetProperty("old");
        var current = occurrences.Where(x => !x.repeatWeekly).ToArray();
        var retained = occurrences.Where(x => x.repeatWeekly).ToArray();
        var replace = current.Length + previous.Length + old.GetArrayLength() > 0;
        var blocked = review.GetProperty("blocked").GetBoolean();
        var changes = JsonSerializer.SerializeToElement(new {
            current, previous, retained, old, needs = review.GetProperty("needs"),
            additions = period.Days * 4, replacements = current.Length + previous.Length,
            retainedOutsideEstimates = retained.Length > 0
        }, Json);
        var data = new Snapshot(proposal, fingerprint, review.GetProperty("tag").GetString(),
            generated.Report, changes, blocked, replace, targets.UsePantry, request);
        var row = new AssistantDraft { OwnerId = owner, GrantId = grant, OperationId = id,
            Document = JsonSerializer.Serialize(data, Json), ExpiresUtc = grant == Guid.Empty
                ? WeeklySchedule.Midnight(start) : auth.Now.AddMinutes(30) };
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AssistantDrafts WHERE OwnerId = {owner} AND ExpiresUtc <= {auth.Now}");
        if (await db.AssistantDrafts.CountAsync(x => x.OwnerId == owner) >= 10)
            throw new ShoppingError(429, "too_many_drafts");
        db.Add(row);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Present(row);

        object Repeat(AssistantDraft existing) => existing.GrantId == grant && existing.ExpiresUtc > auth.Now &&
            Data(existing).Request == request ? Present(existing) : throw new ShoppingError(409, "operation_reused");
    }

    public async Task<IResult> OwnerReview(string owner, Guid id, ReviewDecision decision, bool save = false)
    {
        await using var tx = await auth.Lock(owner);
        if (save && decision?.Approve != true) throw new ShoppingError(400, "approval_required");
        var user = await auth.Eligible(owner) ?? throw Missing();
        if (save && await Operation(owner, id) != null) return Results.Json(await Receipt(owner, id));
        var account = await db.AssistantAccounts.FindAsync(owner);
        var row = await db.AssistantDrafts.FindAsync(owner, id) ?? throw Missing();
        var grant = auth.Grants(account).Values.SingleOrDefault(g => g.Id == row.GrantId && g.Generation > 0);
        if (row.ExpiresUtc <= auth.Now) throw Missing();
        if (row.GrantId == Guid.Empty)
        {
            if (!options.WeeklyEnabled || !await WeeklySchedule.Allowed(db, auth, owner, id)) throw Missing();
        }
        else if (row.GrantId != Browser(owner, RecipeHub.ApplicationService.Auth.JwtFactory.SessionVersion(user)) &&
            (grant?.Id != row.GrantId || grant.Session != RecipeHub.ApplicationService.Auth.JwtFactory.SessionVersion(user)))
            throw Missing();
        if (decision == null) return Results.Json(Present(row));
        if (decision.Approve == null || decision.Version != ShoppingStore.Hash(row.Document)) throw Stale();
        var data = Data(row);
        if (row.GrantId == Guid.Empty && (!decision.Approve.Value || save))
        {
            // Update the private status in the same transaction as the decision.
            WeeklySchedule.Store(account, WeeklySchedule.TargetsFor(account),
                WeeklySchedule.Read(account) with { Outcome = save ? "saved" : "discarded" });
        }
        if (!decision.Approve.Value) db.Remove(row);
        else
        {
            if (data.Blocked || data.Replace != decision.Replace) throw new ShoppingError(409, "replacement_blocked");
            // First-party bearer only. No write permission is granted to the MCP client.
            if (save)
            {
                var receipt = await Commit(row, data);
                await tx.CommitAsync();
                auth.Audit("review", owner, "saved", id);
                return Results.Json(receipt);
            }
            if (grant == null || !McpServer.CanSave(grant.Scopes))
                throw new ShoppingError(403, "insufficient_scope");
            await Validate(row, data);
            row.Approved = true;
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        auth.Audit("review", owner, row.Approved && decision.Approve.Value ? "approved" : "cancelled", id);
        return Results.Ok();
    }

    private async Task Validate(AssistantDraft row, Snapshot data)
    {
        if (data.Blocked || (await Inputs(row.OwnerId, Period(data))).Fingerprint != data.Inputs) throw Stale();
        var fresh = await new WeeklyPlanner(db).Review(row.OwnerId, data.Proposal, null, data.UsePantry, LocalDay);
        if (JsonSerializer.SerializeToElement(fresh, Json).GetProperty("tag").GetString() != data.Tag) throw Stale();
    }

    private async Task<Domain.Entities.Grocery.ShoppingOperation> Operation(string owner, Guid id) =>
        await (from op in db.ShoppingOperations.AsNoTracking()
               join list in db.ShoppingLists on op.ListId equals list.Id
               where list.OwnerId == owner && op.OperationId == id select op).SingleOrDefaultAsync();

    public async Task<object> Receipt(string owner, Guid id)
    {
        var op = await Operation(owner, id);
        if (op?.Kind != "planner") throw Missing();
        return new { op.OperationId, op.Version, createdUtc = DateTime.SpecifyKind(op.CreatedUtc, DateTimeKind.Utc), saved = true };
    }

    public async Task<object> Save(string owner, Guid grant, string token, Guid id)
    {
        await using var tx = await auth.Lock(owner);
        await CheckAccess(token, grant);
        if (await Operation(owner, id) != null) return await Receipt(owner, id);
        var row = await Draft(owner, grant, id);
        if (!row.Approved) throw new ShoppingError(428, "owner_approval_required");
        var receipt = await Commit(row, Data(row));
        await tx.CommitAsync();
        return receipt;
    }

    private async Task<object> Commit(AssistantDraft row, Snapshot data)
    {
        await Validate(row, data);
        await new WeeklyPlanner(db).Review(row.OwnerId, data.Proposal with { Confirmed = true }, data.Tag, data.UsePantry, LocalDay);
        db.Remove(row);
        await db.SaveChangesAsync();
        return await Receipt(row.OwnerId, row.OperationId);
    }
}
