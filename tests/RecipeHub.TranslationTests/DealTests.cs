using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RecipeHub.Api.Services;
using RecipeHub.Infrastructure;
using System.Net;
using System.Text;
using Xunit;

namespace RecipeHub.TranslationTests;

public class DealTests
{
    [Theory]
    [InlineData("chicken breasts", "kyllingebryst", "Rose Dansk kyllinge-brystfilet", "exact")]
    [InlineData("chicken breast", "kyllingebryst", "chicken-flavoured noodles", null)]
    [InlineData("kyllingebryst", "kyllingebryst", "Pålægsslagteren Kyllingebryst", null)]
    [InlineData("kyllingebryst", "kyllingebryst", "Chicken breast flavour crisps", null)]
    [InlineData("lean ground beef", "hakket oksekød", "Hakket oksekød 8-12 %", null)]
    [InlineData("lean minced beef", "hakket oksekød", "Hakket oksekød", "uncertain")]
    [InlineData("lean minced beef", "hakket oksekød", "Hakket oksekød 4-7%", "exact")]
    [InlineData("æg", "æg", "Danske frilandsæg", "exact")]
    [InlineData("eggs", "æg", "3-stjernet pålæg", null)]
    [InlineData("oats", "havregryn", "Finvalsede havregryn øko", "exact")]
    [InlineData("milk", "mælk", "Perfekt med mælk", null)]
    [InlineData("pasta", "pasta", "Buffalo chicken pasta færdigret", null)]
    [InlineData("rice", "ris", "Poke- og sushi ris", "alternative")]
    [InlineData("apples", "æbler", "Danske æbler 8 stk", "exact")]
    [InlineData("frozen mixed vegetables", "grøntsagsblanding", "Grøntsagsmix", "uncertain")]
    [InlineData("bananas", "bananer", "It’s Bananas", null)]
    [InlineData("frozen mixed vegetables", "grøntsagsblanding", "Freshona grøntsagsblanding", "uncertain")]
    [InlineData("dry bulgur", "bulgur", "Bulgur, frost", null)]
    [InlineData("canned chickpeas", "kikærter", "Kikærter på dåse", "exact")]
    [InlineData("Kartoffel", "kartofler", "Kartofler, frost", "alternative")]
    [InlineData("Potatoes", "kartofler", "Kartofler 450-700 g", "uncertain")]
    public void NormalizesAndRejects(string name, string query, string title, string expected)
    {
        Assert.Equal(query, DealMatch.Query(name));
        Assert.Equal(expected, DealMatch.Quality(name, title, "", "", Array.Empty<string>()));
    }

    [Fact]
    public void ExclusionsAndCategories()
    {
        Assert.Null(DealMatch.Quality("chicken breast", "Kyllingebryst", "Pålæg", "", Array.Empty<string>()));
        Assert.Null(DealMatch.Quality("Pasta", "Pasta", "", "med laks", new[] { "fish" }));
        Assert.Null(DealMatch.Quality("Pasta", "Pasta", "", "with bacon", new[] { "pork" }));
        Assert.Null(DealMatch.Quality("Pasta", "Pasta", "", "with cod", new[] { "fish" }));
        Assert.Null(DealMatch.Quality("Pasta", "Pasta", "", "med rejer", new[] { "vegetarian" }));
        Assert.Null(DealMatch.Quality("Hytteost", "Hytteost", "", "", new[] { "dairy" }));
        Assert.Equal("exact", DealMatch.Quality("Frozen vegetables", "Grøntsagsmix", "Frost", "", Array.Empty<string>()));
        Assert.Equal(DealMatch.Chain("Coop 365discount"), DealMatch.Chain("365discount"));
        Assert.Equal(3, DealMatch.Bundle("3 stk. for 59,95", 59.95m));
        Assert.Null(DealMatch.Bundle("3 stk. for 59,95", 20m));
        Assert.Equal("frilandsæg", DealMatch.CatalogueQuery(DealMatch.Query("eggs")));
    }

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri($"https://{name}.invalid/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token) => send(req, token);
    }

    private static DealRequests Create(Transport http) => new(http,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string> { ["ShelfAtlas:ApiKey"] = "fixture" }).Build(),
        NullLogger<DealRequests>.Instance);
    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
        { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task OutagePreservesOtherProviderPricesAndDiagnosesLocation()
    {
        using var transport = new Transport((r, _) => Task.FromResult(r.RequestUri.Host.StartsWith("shelfatlas") ?
            new HttpResponseMessage(HttpStatusCode.Unauthorized) :
            Json("""{"products":[{"name":"Havregryn","category":"Kolonial","stores":[{"store":"Netto","name":"Havregryn","price":8,"size":"1kg"}]}]}""")));
        using var requests = Create(transport);
        using var db = new RecipeHubContext(new DbContextOptionsBuilder<RecipeHubContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var provider = new MadprisGroceryOfferService(requests, new HttpContextAccessor(), db, NullLogger<MadprisGroceryOfferService>.Instance);
        var result = await provider.FindNearbyOffersAsync(new() { IngredientNames = new() { "Oats" }, Latitude = 55.4, Longitude = 10.4 });
        Assert.Contains(result.Providers, p => p.Status == "unauthorized");
        Assert.Contains(result.Providers, p => p.Provider == "Madpris" && p.Status == "ok");
        var product = Assert.Single(result.Offers);
        Assert.True(product.LocationUnknown);
        Assert.Equal("unverified", product.PriceStatus);
    }

    [Fact]
    public async Task CoalescesConcurrentReadsAndOneCancelledWaiterDoesNotCancelAnother()
    {
        var calls = 0;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var transport = new Transport(async (_, token) => {
            Interlocked.Increment(ref calls);
            await ready.Task.WaitAsync(token);
            return Json("""{"products":[]}""");
        });
        using var requests = Create(transport);
        using var stop = new CancellationTokenSource();
        Task<DealRequests.Result> Read(CancellationToken token = default) => requests.Get("Madpris", "test", TimeSpan.FromMinutes(5), token);
        var first = Read(stop.Token);
        var second = Read();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        ready.SetResult(true);
        Assert.Equal("ok", (await second).Status);
        Assert.True((await Read()).Cached);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2, "unavailable")]
    [InlineData(HttpStatusCode.TooManyRequests, 1, "limited")]
    [InlineData(HttpStatusCode.Unauthorized, 1, "unauthorized")]
    public async Task RetryBudget(HttpStatusCode code, int expected, string status)
    {
        int calls = 0;
        using var transport = new Transport((_, _) => {
            calls++;
            return Task.FromResult(new HttpResponseMessage(code));
        });
        using var requests = Create(transport);
        var result = await requests.Get("Madpris", "test", TimeSpan.Zero, default);
        Assert.Equal(expected, calls);
        Assert.Equal(status, result.Status);
    }
}
