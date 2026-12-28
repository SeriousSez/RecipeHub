using RecipeHub.Domain.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services
{
    public interface IGroceryProvider
    {
        string CountryCode { get; }
        bool IsConfigured { get; }
        Task<GroceryOfferSearchResponse> FindNearbyOffersAsync(GroceryOfferSearchViewModel model);
    }

    public interface IGroceryOfferService
    {
        bool IsConfigured(GroceryOfferSearchViewModel model);
        Task<GroceryOfferSearchResponse> FindNearbyOffersAsync(GroceryOfferSearchViewModel model);
    }

    public class GroceryProviderService : IGroceryOfferService
    {
        private readonly IReadOnlyDictionary<string, IGroceryProvider> _providers;

        public GroceryProviderService(IEnumerable<IGroceryProvider> providers)
        {
            _providers = providers.ToDictionary(provider => provider.CountryCode, StringComparer.OrdinalIgnoreCase);
        }

        public bool IsConfigured(GroceryOfferSearchViewModel model) =>
            TryGetProvider(model, out var provider) && provider.IsConfigured;

        public async Task<GroceryOfferSearchResponse> FindNearbyOffersAsync(GroceryOfferSearchViewModel model)
        {
            if (!TryGetProvider(model, out var provider))
            {
                throw new GroceryOfferProviderException(501);
            }

            var watch = Stopwatch.StartNew();
            var result = await provider.FindNearbyOffersAsync(model);
            if (provider.CountryCode == "DK") return result;
            var excluded = model.ExcludedChains.Select(DealMatch.Chain).ToHashSet();
            var preferred = model.PreferredChains.Select(DealMatch.Chain).ToHashSet();
            var source = provider.CountryCode switch
            {
                "SE" => "Primat", "NO" => "Kassalapp", "EE" => "Open Prices", _ => "Market Fiyatı / CamGoz"
            };
            result.Offers = result.Offers.Where(o => o.Price > 0 && !excluded.Contains(DealMatch.Chain(o.ChainName)) &&
                !DealMatch.Forbidden(o.ProductName, model.Avoid) && (o.IsOnlineOnly || o.DistanceKm <= model.RadiusKm))
                .OrderByDescending(o => preferred.Contains(DealMatch.Chain(o.ChainName))).ToList();
            foreach (var offer in result.Offers)
            {
                offer.Provider = source;
                offer.PriceStatus = offer.ValidTo < DateTime.UtcNow.Date ? "expired" :
                    offer.ValidFrom < DateTime.UtcNow.AddDays(-7) ? "stale" : "estimate";
                offer.MatchQuality = "uncertain";
            }
            result.Stores.RemoveAll(s => excluded.Contains(DealMatch.Chain(s.ChainName)) || s.DistanceKm > model.RadiusKm);
            result.UnmatchedIngredients = model.IngredientNames.Where(i => !result.Offers.Any(o => o.IngredientName == i)).ToList();
            result.Providers.Add(new(source, result.Offers.Count > 0 ? "ok" : "empty", 1, 1, watch.ElapsedMilliseconds, 0));
            return result;
        }

        private bool TryGetProvider(GroceryOfferSearchViewModel model, out IGroceryProvider provider)
        {
            var countryCode = ResolveCountryCode(model);
            return _providers.TryGetValue(countryCode, out provider);
        }

        private static string ResolveCountryCode(GroceryOfferSearchViewModel model)
        {
            if (model != null)
            {
                if (model.Latitude >= 54.9 && model.Latitude <= 55.3 && model.Longitude >= 14.6 && model.Longitude <= 15.3)
                    return "DK";
                if (model.Latitude >= 54.5 && model.Latitude <= 57.8 && model.Longitude >= 8.0 && model.Longitude < 12.9)
                    return "DK";
                if (model.Latitude >= 57.5 && model.Latitude <= 59.8 && model.Longitude >= 21.5 && model.Longitude <= 28.3)
                    return "EE";
                if (model.Latitude >= 35.8 && model.Latitude <= 42.2 && model.Longitude >= 25.5 && model.Longitude <= 45.1)
                    return "TR";
                if (model.Latitude >= 57.9 && model.Latitude <= 71.3 && model.Longitude >= 4.0 && model.Longitude < 13.0)
                    return "NO";
                if (model.Latitude >= 55.0 && model.Latitude <= 69.5 && model.Longitude >= 12.9 && model.Longitude <= 24.5)
                    return "SE";
            }

            return string.IsNullOrWhiteSpace(model?.CountryCode) ? "DK" : model.CountryCode.Trim();
        }
    }
}
