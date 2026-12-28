using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using RecipeHub.Api.Controllers;
using RecipeHub.ApplicationService.Services;
using RecipeHub.Domain.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using Xunit;

namespace RecipeHub.TranslationTests;

public class RecipeTranslationTests
{
    private readonly DbContextOptions<RecipeHubContext> options = new DbContextOptionsBuilder<RecipeHubContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static RecipeResponse Pizza() => new()
    {
        Id = Guid.NewGuid(), Language = "Danish", Title = "Hjemmelavet Pizza", Description = "Nem aftensmad",
        Portions = "2 pizzaer", Instructions = "<h3>Dej</h3><p>H&#230;ld <b>vand</b> i sk&#229;len.</p>",
        Tags = new() { "Hjemmebag" }, Image = new() { Url = "original-image", Caption = "Pizza" },
        Ingredients = new() { new() { Name = "Flour ", AmountType = "Tablespoon", Amount = 2,
            Group = "Dej", GroupId = Guid.NewGuid(), RecipeIngredientId = Guid.NewGuid() } }
    };

    private static OpenAiRecipeTranslationService Service(RecipeHubContext context, Provider provider) =>
        new(new HttpClient(provider), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            { ["RecipeTranslation:OpenAIApiKey"] = "test-only" }).Build(),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<OpenAiRecipeTranslationService>.Instance, context);

    [Theory]
    [InlineData("en-US", "English")]
    [InlineData("tr", "Turkish")]
    [InlineData(" ET ", "Estonian")]
    public async Task TranslatesDanishAndReusesRowsAfterRestart(string code, string target)
    {
        var source = Pizza();
        var original = JsonSerializer.Serialize(source);
        var provider = new Provider();
        using (var context = new RecipeHubContext(options))
        {
            var service = Service(context, provider);
            var results = await Task.WhenAll(service.TranslateAsync(source, code), service.TranslateAsync(source, target));
            Assert.Equal(1, provider.Calls);
            var result = results[0];
            Assert.Equal(target, result.Language);
            Assert.Equal("T-Hjemmelavet Pizza", result.Title);
            Assert.Equal("T-Nem aftensmad", result.Description);
            Assert.Equal("T-2 pizzaer", result.Portions);
            Assert.Equal("<h3>T-Dej</h3><p>T-Hæld <b>T-vand</b> T-i skålen.</p>", WebUtility.HtmlDecode(result.Instructions));
            var item = Assert.Single(result.Ingredients);
            Assert.Equal("Flour ", item.Name);
            Assert.Equal(target == "English" ? "Flour" : "T-Flour", item.DisplayName);
            Assert.Equal("Tablespoon", item.AmountType);
            Assert.Equal("T-Dej", item.Group);
            Assert.Equal(source.Ingredients[0].GroupId, item.GroupId);
            Assert.Equal("T-Hjemmebag", result.TaxonomyLabels["Hjemmebag"]);
            Assert.Equal(original, JsonSerializer.Serialize(source));
            Assert.DoesNotContain("original-image", Assert.Single(context.RecipeTranslations).PayloadJson);
        }

        using var restarted = new RecipeHubContext(options);
        var afterRestart = Service(restarted, provider);
        var restored = await afterRestart.TranslateAsync(source, target);
        Assert.Equal("T-Hjemmelavet Pizza", restored.Title);
        Assert.Equal("original-image", restored.Image.Url);
        var card = Pizza();
        card.Id = source.Id;
        card.Ingredients.Clear();
        var stored = await afterRestart.GetAvailableStoredTranslationsAsync(new() { card }, code);
        Assert.Equal(restored.Title, stored[card.Id].Title);
        Assert.Empty(stored[card.Id].Ingredients);
        Assert.Equal(1, provider.Calls);
        source.LastUpdated = DateTime.UtcNow;
        source.Title = "Ny titel";
        Assert.Equal("T-Ny titel", (await afterRestart.TranslateAsync(source, code)).Title);
        Assert.Equal(2, provider.Calls);
        Assert.Single(restarted.RecipeTranslations);
    }

    [Fact]
    public async Task SourceLanguageUsesStoredIngredientWithoutChangingTheRecipeOrCallingProvider()
    {
        using var context = new RecipeHubContext(options);
        var provider = new Provider();
        var service = Service(context, provider);
        var source = Pizza();
        await service.SaveIngredientTranslationAsync("Flour", "Danish", "Hvedemel");
        var result = await service.TranslateAsync(source, "da-DK");
        Assert.Equal("Hvedemel", result.Ingredients[0].DisplayName);
        Assert.Equal(source.Instructions, result.Instructions);
        Assert.Equal("Flour ", source.Ingredients[0].Name);
        Assert.Null(source.Ingredients[0].DisplayName);
        Assert.Empty(context.RecipeTranslations);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("incomplete")]
    [InlineData("malformed")]
    [InlineData("truncated")]
    [InlineData("markup")]
    public async Task FailureReturnsSourceWithSavedNamesWithoutPersistingPartialTranslations(string failure)
    {
        using var context = new RecipeHubContext(options);
        var provider = new Provider(failure);
        var service = Service(context, provider);
        await service.SaveIngredientTranslationAsync("Flour", "Turkish", "Un");
        var source = Pizza();
        var result = await service.TranslateAsync(source, "tr");
        Assert.Equal("Danish", result.Language);
        Assert.Equal(source.Title, result.Title);
        Assert.Equal(source.Instructions, result.Instructions);
        Assert.Equal("Un", result.Ingredients[0].DisplayName);
        Assert.Empty(context.RecipeTranslations);
        await service.TranslateAsync(source, "tr");
        Assert.Equal(1, provider.Calls);
        var recovered = await Service(context, new Provider()).TranslateAsync(source, "tr");
        Assert.Equal("Turkish", recovered.Language);
        Assert.Equal("Un", recovered.Ingredients[0].DisplayName);
        Assert.Equal("Manual", Assert.Single(context.IngredientTranslations).Source);
    }

    [Fact]
    public async Task NewDanishRecipeWarmsOnlyNonSourceTranslationsAndEnglishCardsUseThem()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        TestJwt.Configure(builder.Configuration);
        var startup = new Startup(builder.Configuration);
        startup.ConfigureServices(builder.Services);
        var provider = new Provider();
        builder.Services.AddScoped<IRecipeTranslationService>(sp => Service(sp.GetRequiredService<RecipeHubContext>(), provider));
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        Assert.True(context.Database.IsInMemory());
        var author = new User { UserName = "author" };
        context.Users.Add(author);
        await context.SaveChangesAsync();

        var controller = ActivatorUtilities.CreateInstance<RecipeController>(scope.ServiceProvider);
        controller.ControllerContext.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, author.Id),
                new Claim(ClaimTypes.Name, author.UserName)
            }, "Bearer"))
        };
        var worker = app.Services.GetRequiredService<RecipeTranslationQueue>();
        Assert.Same(worker, app.Services.GetRequiredService<IRecipeTranslationQueue>());
        var created = Assert.IsType<OkObjectResult>(await controller.Create(new RecipeViewModel
        {
            Creator = "author", Title = "Ny opskrift", Description = "Prøve", Instructions = "<p>Bag.</p>",
            Portions = "2", Language = "Danish", Image = new() { Url = "test.jpg" }, Ingredients = new()
        }));
        var id = Assert.IsType<RecipeResponse>(created.Value).Id;
        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await context.RecipeTranslations.CountAsync(t => t.RecipeId == id) != 3)
                await Task.Delay(20, timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(3, provider.Calls);
        Assert.Equal("Ny opskrift", (await context.Recipes.AsNoTracking().SingleAsync()).Title);
        foreach (var language in new[] { "English", "Danish", "Turkish", "Estonian" })
        {
            var response = Assert.IsType<OkObjectResult>(await controller.GetPaged(language: language, sortBy: "title"));
            var card = Assert.Single(Assert.IsType<RecipePagedResponse>(response.Value).Items);
            Assert.Equal(language, card.Language);
            Assert.Equal(language == "Danish" ? "Ny opskrift" : "T-Ny opskrift", card.Title);
            var detail = Assert.IsType<OkObjectResult>(await controller.GetTranslation(id, language));
            Assert.Equal(card.Title, Assert.IsType<RecipeResponse>(detail.Value).Title);
        }
        Assert.Equal(3, provider.Calls);
    }

    [Fact]
    public async Task MissingKeyUsesOnlySavedAndLocalNames()
    {
        using var db = new RecipeHubContext(options);
        var provider = new Provider();
        var service = new OpenAiRecipeTranslationService(new HttpClient(provider),
            new ConfigurationBuilder().Build(), new MemoryCache(new MemoryCacheOptions()),
            NullLogger<OpenAiRecipeTranslationService>.Instance, db);
        var result = await service.TranslateAsync(Pizza(), "et");
        Assert.Equal("Danish", result.Language);
        Assert.Equal("jahu", result.Ingredients[0].DisplayName);
        Assert.Empty(db.RecipeTranslations);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task CurrentIngredientTranslationsTakePrecedenceOverOldSnapshotsAndGlossary()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        var provider = new Provider();
        var service = Service(db, provider);
        await service.TranslateAsync(source, "tr");
        await service.SaveIngredientTranslationAsync("Flour", "Turkish", "Buğday unu");
        await service.SaveIngredientTranslationAsync("Flour", "Danish", "Hvedemel");
        var restarted = Service(db, provider);
        var saved = await restarted.TranslateAsync(source, "tr");
        Assert.Equal("Buğday unu", saved.Ingredients.Single().DisplayName);
        var originals = await restarted.GetAvailableStoredTranslationsAsync(new() { source }, "da");
        Assert.Equal("Hvedemel", originals[source.Id].Ingredients.Single().DisplayName);
        Assert.Null(source.Ingredients.Single().DisplayName);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("Danish", "2 spsk.", "15–20 minutter")]
    [InlineData("English", "2 tbsp", "15–20 minutes")]
    [InlineData("Turkish", "2 yemek kaşığı", "15–20 dakika")]
    [InlineData("Estonian", "2 sl", "15–20 minutit")]
    public async Task ProtectsMeasurementsAndProvidesNoteContext(string target, string tablespoons, string duration)
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Language = target == "Danish" ? "English" : "Danish";
        source.Instructions = "<p>Add 2 tbsp oil and bake at 220°C for 15–20 minutes.</p>";
        var ingredient = source.Ingredients.Single();
        ingredient.Description = "Sift first or substitute whole wheat flour";
        source.Ingredients.Add(new() { Name = "Pepper", Amount = 1, AmountType = "Teaspoon", Description = "xx" });
        var provider = new Provider();
        var result = await Service(db, provider).TranslateAsync(source, target);
        Assert.Equal(target, result.Language);
        var display = WebUtility.HtmlDecode(result.Instructions);
        Assert.Contains(tablespoons, display);
        Assert.Contains(duration, display);
        Assert.Contains("220°C", display);
        Assert.DoesNotContain("[[", display);
        Assert.Contains("Flour", provider.Prompt);
        Assert.Contains("2", provider.Prompt);
        Assert.Contains("Tablespoon", provider.Prompt);
        Assert.DoesNotContain("\"xx\"", provider.Prompt);
        Assert.Equal("xx", result.Ingredients[1].Description);
        Assert.Equal("T-Sift first or substitute whole wheat flour", result.Ingredients[0].Description);
        Assert.False(result.TranslationPartial);
        Assert.Equal("Sift first or substitute whole wheat flour", ingredient.Description);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("Danish", "tsk.")]
    [InlineData("English", "tsp")]
    [InlineData("Turkish", "çay kaşığı")]
    [InlineData("Estonian", "tl")]
    public async Task RejectsContradictoryUnitsAndRetainsOtherFields(string target, string contradictory)
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Language = target == "Danish" ? "English" : "Danish";
        source.Ingredients[0].Description = "Finely grated";
        var provider = new Provider("note") { Replacement = contradictory };
        var result = await Service(db, provider).TranslateAsync(source, target);
        Assert.Equal("Finely grated", result.Ingredients[0].Description);
        Assert.Equal("Tablespoon", result.Ingredients[0].AmountType);
        Assert.Equal(2, result.Ingredients[0].Amount);
        Assert.True(result.TranslationPartial);
        var restored = await Service(db, provider).TranslateAsync(source, target);
        Assert.Equal("T-Hjemmelavet Pizza", restored.Title);
        Assert.Equal("Finely grated", restored.Ingredients[0].Description);
        Assert.True(restored.TranslationPartial);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("step", "Use [[3 tbsp]].")]
    [InlineData("step", "Use [[2 tsp]].")]
    [InlineData("step", "Use [[2 tbsp]] and 2 cups.")]
    [InlineData("step", "Use [[2 tbsp]] tsp.")]
    [InlineData("step", "Use [[2 tbsp]] twice at 400°F.")]
    [InlineData("step", "<script>unsafe</script>")]
    [InlineData("step", "")]
    [InlineData("step", null)]
    public async Task AnInvalidStepKeepsItsOwnOriginalWithoutRegeneration(string failure, string replacement)
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<p>Tilføj 2 spsk. olie.</p><p>Bag i 10 minutter.</p>";
        var provider = new Provider(failure) { Replacement = replacement };
        var result = await Service(db, provider).TranslateAsync(source, "en");
        Assert.Equal("<p>Tilføj 2 spsk. olie.</p><p>T-Bag i 10 minutes.</p>", WebUtility.HtmlDecode(result.Instructions));
        Assert.True(result.TranslationPartial);
        Assert.Equal(result.Instructions, (await Service(db, provider).TranslateAsync(source, "en")).Instructions);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task InlineEmphasisAllowsTurkishVerbOrderWithoutDuplicatingTheTime()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<li>Lad det stå i <strong>5 minutter</strong><span>.</span></li>";
        var provider = new Provider("step") { Replacement = "**[[5 dakika]]** bekletin." };
        var result = await Service(db, provider).TranslateAsync(source, "tr");
        Assert.False(result.TranslationPartial);
        Assert.Equal("<li><strong>5 dakika</strong><span> bekletin.</span></li>", result.Instructions);
        Assert.Equal(result.Instructions, (await Service(db, provider).TranslateAsync(source, "tr")).Instructions);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("Bake at [[230°C]] for [[15–20 minutes]].")]
    [InlineData("Bake at [[220°F]] for [[15–20 minutes]].")]
    [InlineData("Bake at [[220°C]] for [[15–20 hours]].")]
    [InlineData("Bake at [[220°C]] for [[15–20 minutes]] and [[15–20 minutes]].")]
    public async Task InvalidTemperatureOrDurationKeepsTheOriginalStep(string replacement)
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<li>Bag ved <strong>220°C i 15–20 minutter</strong>.</li>";
        var result = await Service(db, new Provider("step") { Replacement = replacement }).TranslateAsync(source, "en");
        Assert.True(result.TranslationPartial);
        Assert.Equal(source.Instructions, result.Instructions);
        Assert.Equal("T-Hjemmelavet Pizza", result.Title);
    }

    [Fact]
    public async Task LostEmphasisMarkersStillPreserveTextMeasurementsAndHtml()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<li>Hæld <b>1,5 dl vand</b> i skålen.</li>";
        var provider = new Provider("step") { Replacement = "Pour [[1,5 dl]] water into the bowl." };
        var result = await Service(db, provider).TranslateAsync(source, "en");
        Assert.Equal("<li>Pour <b>1,5 dl</b> water into the bowl.</li>", result.Instructions);
        Assert.False(result.TranslationPartial);
    }

    [Fact]
    public async Task PreparationSurvivesContradictoryQuantityInImportedNote()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Ingredients.Single().Description = "1 tsp, sift or substitute rye";
        var provider = new Provider();
        var result = await Service(db, provider).TranslateAsync(source, "en");
        Assert.Equal("T-sift or substitute rye", result.Ingredients.Single().Description);
        Assert.Equal("T-sift or substitute rye", (await Service(db, provider).TranslateAsync(source, "en")).Ingredients.Single().Description);
        Assert.Equal("1 tsp, sift or substitute rye", source.Ingredients.Single().Description);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task BrokenLegacySpacingIsRepairedOnlyForDisplay()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<p>Hæv i <b>1 time</b>, eller mere.</p>";
        var legacy = Pizza();
        legacy.Id = source.Id;
        legacy.Language = "Estonian";
        legacy.Instructions = "<p>Lase kerkida <b>1 tund</b>või rohkem.</p>";
        var payload = JsonSerializer.Serialize(legacy);
        db.RecipeTranslations.Add(new RecipeTranslation { RecipeId = source.Id, Language = legacy.Language, PayloadJson = payload });
        await db.SaveChangesAsync();
        var provider = new Provider();
        var result = await Service(db, provider).TranslateAsync(source, "et");
        Assert.Equal("<p>Lase kerkida <b>1 tund</b> või rohkem.</p>", result.Instructions);
        Assert.False(result.TranslationPartial);
        Assert.Equal(payload, db.RecipeTranslations.Single().PayloadJson);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task ProtectsMeasurementsAcrossInlineTags()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        source.Instructions = "<li>Rør <b>2</b> spsk olie i.</li>";
        var provider = new Provider("step") { Replacement = "Stir in [[2 tbsp]]oil." };
        var result = await Service(db, provider).TranslateAsync(source, "en");
        Assert.Contains("[[2 tbsp]]", provider.Prompt);
        Assert.Equal("<li>Stir in <b>2 tbsp</b> oil.</li>", result.Instructions);
        Assert.False(result.TranslationPartial);
    }

    [Fact]
    public async Task LegacyPayloadUsesSourceUnitsAndCurrentMetadata()
    {
        using var db = new RecipeHubContext(options);
        var source = Pizza();
        var legacy = Pizza();
        legacy.Id = source.Id;
        legacy.Language = "Turkish";
        legacy.Ingredients[0].Name = "Un";
        legacy.Ingredients[0].AmountType = "kaşık";
        legacy.Ingredients[0].Amount = 999;
        db.RecipeTranslations.Add(new RecipeTranslation { RecipeId = source.Id, Language = legacy.Language,
            PayloadJson = JsonSerializer.Serialize(legacy) });
        await db.SaveChangesAsync();
        var provider = new Provider();
        var result = await Service(db, provider).TranslateAsync(source, "tr");
        Assert.Equal("Un", result.Ingredients[0].DisplayName);
        Assert.Equal("Flour ", result.Ingredients[0].Name);
        Assert.Equal(2, result.Ingredients[0].Amount);
        Assert.Equal("Tablespoon", result.Ingredients[0].AmountType);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task CorruptRowIsRepairedWithoutAffectingOtherLanguages()
    {
        using var context = new RecipeHubContext(options);
        var source = Pizza();
        context.RecipeTranslations.Add(new RecipeTranslation { RecipeId = source.Id, Language = "English", PayloadJson = "{" });
        await context.SaveChangesAsync();
        var recovered = await Service(context, new Provider()).TranslateAsync(source, "en");
        Assert.Equal("English", recovered.Language);
        Assert.Single(context.RecipeTranslations);
    }

    private sealed class Provider(string failure = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string Prompt { get; private set; }
        public string Replacement { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            if (failure == "unavailable") return new(HttpStatusCode.ServiceUnavailable);
            var body = await request.Content.ReadFromJsonAsync<JsonElement>(token);
            var prompt = body.GetProperty("messages")[1].GetProperty("content").GetString();
            Prompt = prompt;
            var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(prompt[prompt.IndexOf('{')..]);
            var format = body.GetProperty("response_format").GetProperty("json_schema");
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.Equal(fields.Keys, format.GetProperty("schema").GetProperty("required").EnumerateArray().Select(p => p.GetString()));
            var output = fields.ToDictionary(entry => entry.Key, entry => "T-" + entry.Value);
            if (failure == "note" || failure == "step")
            {
                var field = fields.Keys.First(k => k.StartsWith(failure));
                if (Replacement == null) output.Remove(field);
                else output[field] = Replacement;
            }
            if (failure == "incomplete") output.Remove("title");
            if (failure == "markup") output["title"] = "<b>invalid</b>";
            var content = failure == "malformed" ? "{" : JsonSerializer.Serialize(output);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new
                {
                    finish_reason = failure == "truncated" ? "length" : "stop", message = new { content }
                } } })
            };
        }
    }
}
