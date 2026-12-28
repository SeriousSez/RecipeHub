using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RecipeHub.Domain.Models;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public class GroceryOfferProviderException(int statusCode) : Exception
{
    public int StatusCode { get; } = statusCode;
}

public sealed class MadprisGroceryOfferService(DealRequests reads, IHttpContextAccessor http,
    RecipeHubContext db, ILogger<MadprisGroceryOfferService> logger) : IGroceryProvider
{
    public string CountryCode => "DK";
    public bool IsConfigured => true; // Madpris is public, even if the store directory is down.
    private static readonly TimeZoneInfo Denmark = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    public async Task<GroceryOfferSearchResponse> FindNearbyOffersAsync(GroceryOfferSearchViewModel model)
    {
        var aborted = http.HttpContext?.RequestAborted ?? CancellationToken.None;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(50));
        var geo = FormattableString.Invariant($"lat={model.Latitude:F4}&lng={model.Longitude:F4}&radius_km={model.RadiusKm}");
        var names = model.IngredientNames.Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var terms = names.Select(DealMatch.Query).Where(q => q.Length >= 2).Distinct().ToArray();
        async Task<DealRequests.Result> Read(string provider, string path, int minutes, bool refresh)
        {
            try { return await reads.Get(provider, path, TimeSpan.FromMinutes(minutes), deadline.Token, refresh); }
            catch (OperationCanceledException) when (!aborted.IsCancellationRequested) { return new(default, "timeout"); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("Catalogue {Provider} failed ({Type})", provider, e.GetType().Name);
                return new(default, "unavailable");
            }
        }

        var diagnostics = new List<ProviderStatus>();
        async Task<Dictionary<string, JsonElement>> Fetch(string source, string[] queries, Func<string, string> path, int minutes)
        {
            var clock = Stopwatch.StartNew();
            var provider = source == "Stores" ? "ShelfAtlas" : source;
            var results = await Task.WhenAll(queries.Select(q => Read(provider, path(Uri.EscapeDataString(q)), minutes,
                model.ForceRefresh && source != "Stores")));
            var count = results.Count(x => x.Status == "ok");
            var status = results.Length == 0 ? "empty" : count == results.Length ? "ok" : count > 0 ? "partial" : results[0].Status;
            lock (diagnostics)
                diagnostics.Add(new(source, status, count, results.Length, clock.ElapsedMilliseconds, results.Count(x => x.Cached)));
            return queries.Zip(results).ToDictionary(x => x.First, x => x.Second.Data);
        }

        var directory = Fetch("Stores", new[] { "local" }, _ => $"stores?{geo}&limit=500", 30);
        var campaigns = Fetch("ShelfAtlas", model.SkipCampaigns ? [] : terms, q => $"offers/search?q={q}&order=relevance&{geo}", 30);
        var catalogue = Fetch("Madpris", terms.Select(DealMatch.CatalogueQuery).Distinct().ToArray(),
            q => $"api/merged-products?q={q}&page=1", 60);
        var feedback = new Dictionary<(string, string), int>();
        try
        {
            var normalized = names.Select(x => x.ToLowerInvariant()).ToArray();
            foreach (var row in await db.GroceryCategoryFeedback.AsNoTracking()
                .Where(x => normalized.Contains(x.IngredientName)).ToListAsync(aborted))
                feedback[(row.IngredientName, row.Category)] = row.ApprovalCount - row.RejectionCount;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Category feedback unavailable ({Type})", e.GetType().Name);
        }
        await Task.WhenAll(directory, campaigns, catalogue);
        var excluded = model.ExcludedChains.Select(DealMatch.Chain).ToHashSet();
        var preferred = model.PreferredChains.Select(DealMatch.Chain).ToHashSet();
        var stores = (await directory)["local"].Rows("data").Select(s => Store(s, model))
            .Where(s => s != null && !excluded.Contains(DealMatch.Chain(s.ChainName)))
            .OrderBy(s => s.DistanceKm).ToList();
        var result = new GroceryOfferSearchResponse { Stores = stores, Providers = diagnostics, GeneratedAtUtc = DateTime.UtcNow };
        var today = TimeZoneInfo.ConvertTimeFromUtc(result.GeneratedAtUtc, Denmark).Date;
        var atlas = await campaigns;
        var mad = await catalogue;
        foreach (var name in names)
        {
            aborted.ThrowIfCancellationRequested();
            var term = DealMatch.Query(name);
            var category = model.IngredientCategories?.GetValueOrDefault(name);
            var candidates = new List<GroceryIngredientOfferViewModel>();
            void Add(GroceryIngredientOfferViewModel offer, string details)
            {
                var chain = DealMatch.Chain(offer.ChainName);
                if (chain == "" || excluded.Contains(chain) || offer.Price <= 0 ||
                    string.IsNullOrWhiteSpace(offer.ProductName) || offer.ProductName.Length > 500) return;
                var store = stores.FirstOrDefault(s => DealMatch.Chain(s.ChainName) == chain);
                if (store == null && (stores.Count > 0 || diagnostics.Any(d => d.Provider == "Stores" && d.Status == "ok"))) return;
                if (store != null)
                {
                    offer.StoreId = store.Id;
                    offer.StoreName = store.Name;
                    offer.ChainName = store.ChainName;
                    offer.StoreAddress = store.Address;
                    offer.StorePostalCode = store.PostalCode;
                    offer.StoreCity = store.City;
                    offer.DistanceKm = store.DistanceKm;
                }
                else if (offer.StoreId == null || offer.DistanceKm > model.RadiusKm) offer.LocationUnknown = true;
                var text = offer.ProductName.ToLowerInvariant();
                if (model.ShoppingPreference == "organic" && !Regex.IsMatch(text, @"\b(øko|økologisk\w*|organic)\b")) return;
                if (!string.IsNullOrEmpty(category) && category != "auto" &&
                    !string.Equals(offer.ProductCategory, category, StringComparison.OrdinalIgnoreCase) &&
                    !MatchesCategory(category, offer.ProductCategory)) return;
                offer.MatchQuality = DealMatch.Quality(name, text, offer.ProductCategory, details, model.Avoid);
                if (offer.MatchQuality == null) return;
                if (term == "havregryn" && Regex.IsMatch(offer.PackageSize ?? "", @"^\d{1,2}\s*g$") ||
                    term == "mælk" && Regex.IsMatch(offer.PackageSize ?? "", @"^\d{1,2}\s*ml$") ||
                    term == "bananer" && Regex.IsMatch(offer.PackageSize ?? "", @"^\d{2,}\s*kg$"))
                    offer.MatchQuality = "uncertain";
                var conditions = $"{text} {details}".ToLowerInvariant();
                offer.MembershipRequired |= Regex.IsMatch(conditions, @"medlem|pluspris|lidl plus|netto\+|føtex plus|app.pris|member");
                var drained = Regex.Match($"{text} {details}", @"(?:drænet|drained|afdryppet)(?: vægt| weight)?\s*:?\s*(\d+(?:[.,]\d+)?\s*(?:kg|g))\b", RegexOptions.IgnoreCase);
                if (drained.Success) offer.DrainedSize = drained.Groups[1].Value;
                // Don't assume an advertised '3 for' is the price for one.
                offer.BundleQuantity ??= DealMatch.Bundle(conditions, offer.Price);
                if (Regex.IsMatch(conditions, @"\d+\s*(?:stk\.?\s*)?(?:for|til)\s*\d|flerstyks|mix & match") && offer.BundleQuantity == null)
                    offer.MatchQuality = "uncertain";
                offer.MaximumQuantity ??= Limit(conditions, @"(?:maks\.?|max\.?)\s*(\d+)\s*(?:stk|pak|pr)");
                offer.MinimumQuantity ??= Limit(conditions, @"(?:mindst|min\.?)\s*(\d+)\s*(?:stk|pak)");
                offer.IngredientName = name;
                offer.Currency = "DKK";
                offer.OfferId = $"{name}|{offer.Provider}|{chain}|{offer.ProductId}";
                candidates.Add(offer);
            }
            foreach (var group in atlas.GetValueOrDefault(term).Field("data").Rows("groups"))
            foreach (var row in group.Rows("offers"))
            {
                var from = Day(row.Text("valid_from"));
                var to = Day(row.Text("valid_to"));
                var nearest = row.Field("nearest_store");
                var size = group.Text("item_key")?.Split('|').LastOrDefault();
                var kind = row.Text("price_kind");
                Add(new()
                {
                    Provider = "ShelfAtlas", ProductId = row.Text("offer_id"), ProductName = row.Text("title"),
                    PackageSize = size, ChainName = row.Text("chain_name"),
                    StoreId = nearest.Text("store_id"), StoreName = nearest.Text("name"), StoreCity = nearest.Text("city"),
                    DistanceKm = (double)(nearest.Number("distance_km") ?? 999),
                    Price = (row.Number("price_cents") ?? 0) / 100, OriginalPrice = row.Number("normal_price_cents") / 100,
                    ValidFrom = from, ValidTo = to, PriceKind = kind == "campaign" ? "campaign" : "regular",
                    PriceStatus = to < today ? "expired" : from > today ? "future" :
                        from <= today && to >= today && kind == "campaign" && (to - from)?.TotalDays <= 60 ? "verified" : "unverified",
                    MembershipRequired = kind == "member" || row.Field("member_only").ValueKind == JsonValueKind.True,
                    MinimumQuantity = Count(row, "min_quantity"), MaximumQuantity = Count(row, "max_quantity"),
                    BundleQuantity = Count(row, "bundle_quantity")
                }, "");
            }
            foreach (var group in mad.GetValueOrDefault(DealMatch.CatalogueQuery(term)).Rows("products"))
            foreach (var row in group.Rows("stores"))
            {
                var seen = Day(row.Text("price_last_seen_at"));
                var price = row.Number("price") ?? 0;
                var title = row.Text("name") ?? group.Text("name");
                var observed = row.Text("price_status") == "observed";
                Add(new()
                {
                    Provider = "Madpris", ProductId = row.Text("ean") ?? $"{group.Number("group_id")}-{title}",
                    ProductName = title, ProductCategory = group.Text("category"), PackageSize = row.Text("size"),
                    ProductUrl = Link(row.Text("url")), ChainName = row.Text("store"), ImageUrl = Link(row.Text("img")),
                    Price = price, PriceKind = "regular", LastSeen = row.Text("price_last_seen_at"),
                    PriceStatus = seen < today.AddDays(-7) ? "stale" : observed && seen <= today ? "estimate" : "unverified",
                    MembershipRequired = row.Field("member_only").ValueKind == JsonValueKind.True,
                    MinimumQuantity = Count(row, "min_quantity"), MaximumQuantity = Count(row, "max_quantity"),
                    BundleQuantity = Count(row, "bundle_quantity")
                }, row.Text("desc"));
            }
            var matches = candidates.DistinctBy(o => o.OfferId)
                .OrderBy(o => o.MatchQuality == "uncertain" ? 2 : o.PriceStatus is "verified" or "estimate" ? 0 : 1)
                .ThenBy(o => o.MatchQuality == "alternative")
                .ThenBy(o => string.IsNullOrWhiteSpace(o.PackageSize))
                .ThenByDescending(o => preferred.Contains(DealMatch.Chain(o.ChainName)))
                .ThenByDescending(o => feedback.GetValueOrDefault((name.ToLowerInvariant(), o.ProductCategory?.ToLowerInvariant())))
                .ThenByDescending(o => model.ShoppingPreference != "budget" && o.PriceStatus == "verified")
                .ThenBy(o => model.ShoppingPreference == "premium" ? -o.Price : o.Price).ToList();
            result.Offers.AddRange(matches);
            if (!matches.Any(o => o.MatchQuality != "uncertain")) result.UnmatchedIngredients.Add(name);
        }
        result.AvailableCategories = result.Offers.Select(o => o.ProductCategory).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Order().ToList();
        return result;
    }

    private static bool MatchesCategory(string key, string category) => Regex.IsMatch((category ?? "").ToLowerInvariant(), key switch
    {
        "meat" => "kød", "dairy" => "mejeri", "bakery" => "brød|bager", "pantry" => "kolonial|fødevarer",
        "produce" => "frugt|grønt", "beverages" => "drikke", _ => "(?!)"
    });

    private static int? Count(JsonElement row, string key) => row.Number(key) is decimal n && n > 0 && n < 10000 && decimal.Truncate(n) == n ? (int)n : null;
    private static int? Limit(string title, string pattern) => int.TryParse(Regex.Match(title, pattern).Groups[1].Value, out var n) ? n : null;
    private static string Link(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" ? url : null;
    private static DateTime? Day(string value) => DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var day) ? day : null;

    private static GroceryNearbyStoreViewModel Store(JsonElement s, GroceryOfferSearchViewModel model)
    {
        if (s.Number("lat") is not decimal lat || s.Number("lng") is not decimal lng || s.Text("chainName") == null) return null;
        const double rad = Math.PI / 180;
        var a = Math.Pow(Math.Sin(((double)lat - model.Latitude) * rad / 2), 2) +
                Math.Cos(model.Latitude * rad) * Math.Cos((double)lat * rad) *
                Math.Pow(Math.Sin(((double)lng - model.Longitude) * rad / 2), 2);
        var km = 12742 * Math.Asin(Math.Sqrt(a));
        return km > model.RadiusKm ? null : new() {
            Id = s.Text("id"), Name = s.Text("name"), ChainName = s.Text("chainName"),
            Address = s.Text("address"), City = s.Text("city"), PostalCode = s.Text("postalCode"),
            Latitude = (double)lat, Longitude = (double)lng, DistanceKm = Math.Round(km, 1)
        };
    }
}
