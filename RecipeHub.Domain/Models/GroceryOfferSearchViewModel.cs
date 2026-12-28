using System;
using System.Collections.Generic;

namespace RecipeHub.Domain.Models
{
    public class GroceryOfferSearchViewModel
    {
        public List<string> IngredientNames { get; set; } = new List<string>();
        public Dictionary<string, string> IngredientContexts { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> IngredientCategories { get; set; } = new Dictionary<string, string>();
        public string ShoppingPreference { get; set; } = "balanced";
        public string CountryCode { get; set; } = "DK";
        public bool ForceRefresh { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SkipCampaigns { get; set; }
        public List<string> ExcludedChains { get; set; } = new();
        public List<string> PreferredChains { get; set; } = new();
        public List<string> Avoid { get; set; } = new();
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double RadiusKm { get; set; } = 10;
    }

    public class GroceryOfferSearchResponse
    {
        public List<ProviderStatus> Providers { get; set; } = new();
        public List<GroceryNearbyStoreViewModel> Stores { get; set; } = new List<GroceryNearbyStoreViewModel>();
        public List<GroceryIngredientOfferViewModel> Offers { get; set; } = new List<GroceryIngredientOfferViewModel>();
        public List<string> UnmatchedIngredients { get; set; } = new List<string>();
        public List<string> AvailableCategories { get; set; } = new List<string>();
        public Dictionary<string, string> IngredientDisplayNames { get; set; } = new Dictionary<string, string>();
        public DateTime GeneratedAtUtc { get; set; }
    }

    public record ProviderStatus(string Provider, string Status, int Completed, int Requests, long ElapsedMs, int CacheHits);

    public class GroceryNearbyStoreViewModel
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ChainName { get; set; }
        public string Address { get; set; }
        public string City { get; set; }
        public string PostalCode { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double DistanceKm { get; set; }
        public bool IsOnlineOnly { get; set; }
    }

    public class GroceryIngredientOfferViewModel
    {
        public string Provider { get; set; }
        public string MatchQuality { get; set; }
        public string PriceStatus { get; set; }
        public string PackageSize { get; set; }
        public string DrainedSize { get; set; }
        public string StoreId { get; set; }
        public string LastSeen { get; set; }
        public bool MembershipRequired { get; set; }
        public int? MinimumQuantity { get; set; }
        public int? MaximumQuantity { get; set; }
        // Price is for this many packages together. Absent means one.
        public int? BundleQuantity { get; set; }
        public bool LocationUnknown { get; set; }
        public string IngredientName { get; set; }
        public string ProductCategory { get; set; }
        public string ProductName { get; set; }
        public string ProductId { get; set; }
        public string OfferId { get; set; }
        public string ProductUrl { get; set; }
        public string ChainName { get; set; }
        public string StoreName { get; set; }
        public string StoreAddress { get; set; }
        public string StoreCity { get; set; }
        public string StorePostalCode { get; set; }
        public double DistanceKm { get; set; }
        public bool IsOnlineOnly { get; set; }
        public decimal Price { get; set; }
        public decimal? OriginalPrice { get; set; }
        public int? DiscountPercentage { get; set; }
        public string Currency { get; set; }
        public string PriceKind { get; set; }
        public DateTime? ValidFrom { get; set; }
        public DateTime? ValidTo { get; set; }
        public string ImageUrl { get; set; }
    }
}
