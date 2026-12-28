using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RecipeHub.Api.Controllers;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using Xunit;

namespace RecipeHub.TranslationTests;

[Authorize(AuthenticationSchemes = "Bearer")]
public sealed class TestFailureController : ControllerBase
{
    [HttpGet("/test/failure")]
    public IActionResult Fail() => throw new InvalidOperationException("test-only internal error");
}

public class ReliabilityTests
{
    [Fact]
    public async Task ProductionPipelineIsolatesUsersAndServesIncompleteDataInBothLanguages()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["JWTSettings:securityKey"] = Guid.NewGuid().ToString("N"),
            ["JWTSettings:validIssuer"] = "isolated",
            ["JWTSettings:validAudience"] = "isolated",
            ["JWTSettings:expiryInMinutes"] = "5"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var startup = new Startup(builder.Configuration);
        startup.ConfigureServices(builder.Services);
        builder.Services.AddControllers().AddApplicationPart(typeof(RecipeController).Assembly)
            .AddApplicationPart(typeof(TestFailureController).Assembly);
        var options = new DbContextOptionsBuilder<RecipeHubContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        builder.Services.AddScoped(_ => new RecipeHubContext(options));
        await using var app = builder.Build();
        startup.Configure(app, app.Environment, app.Services.GetRequiredService<ILogger<Startup>>());

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var me = new User { UserName = "first", Email = "first@example.invalid", EmailConfirmed = true };
        var other = new User { UserName = "other", Email = "second@example.invalid", EmailConfirmed = true };
        Assert.True((await manager.CreateAsync(me, "Testing1")).Succeeded);
        Assert.True((await manager.CreateAsync(other, "Testing1")).Succeeded);
        var first = new Recipe
        {
            Id = Guid.Parse("08df64e7-2222-4444-8888-222222222222"), Creator = me, Title = "Only English",
            Instructions = "Mix", Portions = "4", Image = new Image { Url = "data:image/png;base64,AQ==" }
        };
        var second = new Recipe { Id = Guid.Parse("08df64e7-1111-4444-8888-222222222222"), Title = "Partial", Instructions = "Bake", Portions = "2" };
        var third = new Recipe { Id = Guid.Parse("aaaaaaaa-1111-4444-8888-222222222222"), Title = "Broken JSON" };
        var flour = new Ingredient { Name = "Flour" };
        db.AddRange(first, second, third,
            new RecipeIngredient { Recipe = first, Ingredient = flour, Amount = 500, AmountType = "Gram" },
            new RecipeIngredient { Recipe = first, Ingredient = new Ingredient { Name = " " } },
            new RecipeIngredient { Recipe = third, Ingredient = null },
            new RecipeIngredient { Recipe = second, Ingredient = flour, Amount = 250, AmountType = "Gram" },
            new RecipeTranslation { Recipe = third, Language = "Danish", PayloadJson = "{" },
            new IngredientTranslation { IngredientName = "Flour", Language = "Danish", TranslatedName = " " },
            new RecipeTranslation { Recipe = second, Language = "Danish", PayloadJson = JsonSerializer.Serialize(new
                { second.Id, Title = "Delvis", Language = "Danish", Ingredients = new object[] { null } }) },
            new PlannedRecipe { Recipe = first, User = me, PlannedDate = new DateTime(2026, 12, 21), RepeatWeekly = true, Servings = 3 },
            new PlannedRecipe { Recipe = second, User = other, PlannedDate = new DateTime(2026, 12, 28) });
        await db.SaveChangesAsync();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string origin = "https://recipes.sezginsahin.dk";
        client.DefaultRequestHeaders.Add("Origin", origin);
        var planUrl = $"/foodplan?start=2026-12-28&end=2027-01-04&userId={other.Id}";
        var unauthorized = await client.GetAsync(planUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(origin, unauthorized.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var login = await client.PostAsJsonAsync("/auth/login", new { identity = "first", password = "Testing1" });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/grocery/getgrocerylists?userId=" + other.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/recipe/getbyid/08df64e7")).StatusCode);
        var candidates = await client.GetFromJsonAsync<JsonElement[]>("/recipe/legacy/08df64e7");
        Assert.Equal(2, candidates.Length);
        var names = candidates.Single(c => c.GetProperty("id").GetGuid() == second.Id).GetProperty("titles");
        Assert.Contains("Delvis", names.Deserialize<string[]>());
        Assert.Contains("Partial", names.Deserialize<string[]>());
        Assert.Single(await client.GetFromJsonAsync<JsonElement[]>("/recipe/legacy/AAAAAAAA"));
        Assert.Equal(third.Id, (await client.GetFromJsonAsync<RecipeResponse>("/recipe/getbyid/aaaaaaaa")).Id);
        foreach (var language in new[] { "English", "Danish", "English" })
        {
            var json = await client.GetStringAsync("/recipe/getallwithingredients?language=" + language);
            Assert.DoesNotContain("data:image", json);
            var recipes = JsonSerializer.Deserialize<List<RecipeResponse>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(3, recipes.Count);
            var source = recipes.Single(r => r.Id == first.Id);
            Assert.Equal("Only English", source.Title);
            Assert.Equal(flour.Id, Assert.Single(source.Ingredients).Id);
            Assert.Contains("/recipe/image/", source.Image.Url);
            Assert.Equal(language == "Danish" ? "mel" : "Flour", source.Ingredients.Single().DisplayName);
            var partial = recipes.Single(r => r.Id == second.Id);
            Assert.Equal(language == "Danish" ? "Delvis" : "Partial", partial.Title);
            Assert.Equal("Bake", partial.Instructions);
            Assert.Equal(250, Assert.Single(partial.Ingredients).Amount);
            Assert.Equal("Broken JSON", recipes.Single(r => r.Id == third.Id).Title);
            var detail = await client.GetFromJsonAsync<RecipeResponse>($"/recipe/getbyid/{first.Id}/translation?language={language}");
            Assert.Equal("Only English", detail.Title);
            Assert.False(string.IsNullOrWhiteSpace(Assert.Single(detail.Ingredients).DisplayName));
            var page = await client.GetFromJsonAsync<RecipePagedResponse>($"/recipe/paged?language={language}&sortBy=title");
            Assert.Equal(3, page.Items.Count);
            var entries = await client.GetFromJsonAsync<FoodPlanEntryResponse[]>(planUrl + "&language=" + language);
            Assert.Equal(2, entries.Length);
            Assert.Equal(7, (entries[1].OccurrenceDate - entries[0].OccurrenceDate).Days);
            Assert.All(entries, entry =>
            {
                Assert.Equal(me.Id, entry.UserId);
                Assert.Equal(3, entry.Servings);
                Assert.Equal(first.Id, entry.RecipeId);
                Assert.Null(entry.Recipe.Image);
            });
        }
        var failure = await client.GetAsync("/test/failure");
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        Assert.Equal(origin, failure.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var body = await failure.Content.ReadAsStringAsync();
        Assert.Contains("traceId", body);
        Assert.DoesNotContain("internal error", body);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://untrusted.invalid");
        Assert.False((await client.GetAsync("/test/failure")).Headers.Contains("Access-Control-Allow-Origin"));
        await app.StopAsync();
    }
}
