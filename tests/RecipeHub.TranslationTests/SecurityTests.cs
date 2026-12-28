using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RecipeHub.Api.Controllers;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Fridge;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using Xunit;
using HttpStatusCode = System.Net.HttpStatusCode;
using static System.Net.HttpStatusCode;

namespace RecipeHub.TranslationTests;

public class SigningTests
{
    internal static JwtKeyRing Keys(string current, string previous = null, string until = null)
    {
        var config = new ConfigurationBuilder();
        TestJwt.Configure(config, current, previous, until);
        return new JwtKeyRing(config.Build());
    }

    [Fact]
    public void Invalid_or_incomplete_key_configuration_stops_startup()
    {
        var key = TestJwt.NewKey();
        var until = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var invalid in new[] { "", "bad", Convert.ToBase64String(new byte[32]), key + " ", key[..24] })
            Assert.Throws<InvalidOperationException>(() => Keys(invalid));
        Assert.Throws<InvalidOperationException>(() => Keys(key, key, until));
        Assert.Throws<InvalidOperationException>(() => Keys(key, TestJwt.NewKey()));
        Assert.Throws<InvalidOperationException>(() => Keys(key, null, until));
        Assert.Throws<InvalidOperationException>(() => Keys(key, TestJwt.NewKey(), "2099-01-01T00:00:00Z"));
        var config = new ConfigurationBuilder();
        TestJwt.Configure(config);
        var settings = config.Build();
        settings["JWTSettings:SigningKeyBase64"] = null;
        settings["JWTSettings:securityKey"] = key;
        Assert.Throws<InvalidOperationException>(() => new JwtKeyRing(settings));
    }

    [Fact]
    public void Retirement_deadline_excludes_the_previous_key()
    {
        var key = TestJwt.NewKey();
        var prior = TestJwt.NewKey();
        var retired = Keys(key, prior, "2020-01-01T00:00:00Z");
        Assert.Empty(retired.Resolve(Keys(prior).Credentials.Kid));
        Assert.Single(retired.Resolve(Keys(key).Credentials.Kid));
        Assert.Empty(retired.Resolve(null));
    }
}

// Exercise real routing, bearer middleware, Identity and repositories over loopback.
public class SecurityTests : IAsyncLifetime
{
    private readonly string current = TestJwt.NewKey();
    private readonly string previous = TestJwt.NewKey();
    private readonly User owner = new() { UserName = "owner", Email = "owner@example.invalid", EmailConfirmed = true };
    private readonly User other = new() { UserName = "other", Email = "other@example.invalid", EmailConfirmed = true };
    private WebApplication app;
    private HttpClient client;
    private IServiceScope scope;
    private RecipeHubContext db;
    private UserManager<User> users;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();
        TestJwt.Configure(builder.Configuration, current, previous, DateTime.UtcNow.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var startup = new Startup(builder.Configuration);
        startup.ConfigureServices(builder.Services);
        builder.Services.AddControllers().AddApplicationPart(typeof(RecipeController).Assembly);
        var options = new DbContextOptionsBuilder<RecipeHubContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        builder.Services.AddScoped(_ => new RecipeHubContext(options));
        app = builder.Build();
        startup.Configure(app, app.Environment, app.Services.GetRequiredService<ILogger<Startup>>());
        scope = app.Services.CreateScope();
        db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        foreach (var user in new[] { owner, other })
            Assert.True((await users.CreateAsync(user, "Testing1")).Succeeded);
        await app.StartAsync();
        client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        scope.Dispose();
        await app.DisposeAsync();
    }

    private async Task<LoginResponse> Login(bool rememberMe = false)
    {
        var response = await client.PostAsJsonAsync("/auth/login", new { identity = "owner", password = "Testing1", rememberMe });
        Assert.Equal(OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AuthToken);
        return login;
    }

    private async Task Status(HttpStatusCode expected, string url, object body = null, string method = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (body == null ? "GET" : "POST")), url);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == expected, $"{request.Method} {url} expected {expected}, received {response.StatusCode}");
    }

    [Fact]
    public async Task Only_explicit_public_routes_are_anonymous_and_all_other_actions_challenge()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "GET sites/head", "GET sites/share/{username}", "GET sites/sitemap.xml",
            "GET sites/public/{username}", "GET sites/public/{username}/photos/{id:guid}",
            "GET sites/public/{username}/books/{id:guid}",
            "GET collections/public/{username}", "GET collections/public/{username}/{slug}",
            "GET collections/public/{username}/{slug}/cover",
            "GET api/health/ping", "POST account/create", "GET account/public/{username}",
            "POST auth/login", "POST auth/forgotpassword", "POST auth/resetpassword", "GET auth/confirmemail",
            "POST auth/resendconfirmation", "POST grocery/nearbyoffers", "GET ingredient/getall",
            "GET ingredient/getalllite", "GET ingredient/getbyname", "POST ingredient/translate",
            "GET ingredient/translations", "GET recipe/get", "GET recipe/legacy/{prefix}", "GET recipe/getbyid/{id}",
            "GET recipe/getbyid/{id}/translation", "GET recipe/getallbycreator", "GET recipe/getall",
            "GET recipe/getallbyingredient", "GET recipe/getallwithingredients", "GET recipe/paged",
            "GET recipe/engagement/{recipeId:guid}", "GET recipe/image/{recipeId:guid}"
        };
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>();
        foreach (var route in routes)
        {
            var path = route.RoutePattern.RawText;
            var verb = route.Metadata.GetMetadata<HttpMethodMetadata>().HttpMethods.Single();
            if (route.Metadata.GetMetadata<IAllowAnonymous>() != null)
                Assert.True(allowed.Remove($"{verb} {path}"), $"Unexpected public endpoint {verb} {path}");
            else
                await Status(Unauthorized, "/" + path.Replace("{id}", Guid.NewGuid().ToString())
                    .Replace("{id:guid}", Guid.NewGuid().ToString()).Replace("{recipeId:guid}", Guid.NewGuid().ToString()), method: verb);
        }
        Assert.Empty(allowed);
    }

    [Fact]
    public async Task Login_and_rotation_enforce_time_signature_issuer_audience_and_key_id()
    {
        var auth = await Login();
        var handler = new JwtSecurityTokenHandler();
        var issued = handler.ReadJwtToken(auth.AuthToken);
        Assert.Equal(owner.Id, issued.Subject);
        Assert.Equal("HS256", issued.Header.Alg);
        Assert.Equal(SigningTests.Keys(current).Credentials.Kid, issued.Header.Kid);
        Assert.Equal(300, auth.ExpiresIn);
        Assert.Equal(2592000, (await Login(true)).ExpiresIn);
        const string url = "/account/get?username=owner";
        await Status(OK, url);
        var now = DateTime.UtcNow;
        async Task Check(HttpStatusCode expected, string key, string issuer = "isolated", string audience = "local",
            int start = -60, int? end = 60, bool omitKid = false)
        {
            var token = new JwtSecurityToken(issuer, audience, issued.Claims.Where(c => c.Type is "sub" or "session_version"),
                now.AddSeconds(start), end.HasValue ? now.AddSeconds(end.Value) : null, SigningTests.Keys(key).Credentials);
            if (omitKid) token.Header.Remove("kid");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", handler.WriteToken(token));
            await Status(expected, url);
        }
        await Check(OK, previous);
        await Check(Unauthorized, current, end: -1);
        await Check(Unauthorized, current, end: null);
        await Check(Unauthorized, current, start: 30);
        await Check(Unauthorized, current, issuer: "other");
        await Check(Unauthorized, current, audience: "local/");
        await Check(Unauthorized, current, omitKid: true);
        await Check(Unauthorized, TestJwt.NewKey());
    }

    [Fact]
    public async Task Admin_directory_and_shared_catalogue_require_current_database_roles()
    {
        await Login();
        await Status(Forbidden, "/dashboard/getusers");
        await Status(Forbidden, "/account/backfillsettings", new {});
        foreach (var path in new[] { "create", "delete", "update", "updatetranslation", "regenerateimages", "regenerateimage", "classifyall" })
            await Status(Forbidden, "/ingredient/" + path, new {});
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        Assert.True((await users.AddToRoleAsync(owner, "Admin")).Succeeded);
        await Login();
        await Status(OK, "/dashboard/getusers");
        Assert.True((await users.RemoveFromRoleAsync(owner, "Admin")).Succeeded);
        await Status(Forbidden, "/dashboard/getusers");
        Assert.True((await users.SetLockoutEndDateAsync(owner, DateTimeOffset.UtcNow.AddMinutes(1))).Succeeded);
        await Status(Unauthorized, "/account/get?username=owner");
        await Status(Unauthorized, "/auth/login", new { identity = "owner", password = "Testing1" });
    }

    [Fact]
    public async Task Password_reset_revokes_existing_sessions_and_new_login_works()
    {
        await Login();
        var token = await users.GeneratePasswordResetTokenAsync(owner);
        await Status(OK, "/auth/resetpassword", new { owner.Email, token, password = "Updated2", confirmPassword = "Updated2" });
        await Status(Unauthorized, "/account/get?username=owner");
        await Status(OK, "/auth/login", new { identity = owner.Email, password = "Updated2" });
    }

    [Fact]
    public async Task Registration_cannot_choose_admin_or_login_before_confirmation()
    {
        var email = "new@example.invalid";
        // SMTP disabled in the fixture, so the new account remains unconfirmed.
        await Status(ServiceUnavailable, "/account/create", new { username = "newuser", email, password = "Testing1", role = "Admin" });
        var registered = await users.FindByEmailAsync(email);
        Assert.Equal(new[] { "User" }, await users.GetRolesAsync(registered));
        await Status(Unauthorized, "/auth/login", new { identity = "newuser", password = "Incorrect1" });
        await Status(Forbidden, "/auth/login", new { identity = "newuser", password = "Testing1" });
        foreach (var address in new[] { email, "absent@example.invalid" })
        {
            await Status(OK, "/auth/forgotpassword", new { email = address });
            await Status(OK, "/auth/resendconfirmation", new { email = address });
        }
    }

    [Fact]
    public async Task Private_account_data_is_scoped_and_public_profiles_redact_identity_fields()
    {
        var profile = await client.GetStringAsync("/account/public/other");
        Assert.DoesNotContain(other.Email, profile);
        Assert.DoesNotContain(other.Id, profile);
        Assert.Empty(await db.Set<PublicProfile>().ToListAsync());
        await Login();
        await Status(OK, "/account/get?username=owner");
        await Status(Forbidden, "/account/get?username=other");
        await Status(Forbidden, "/favorite/get?username=other");
        await Status(Forbidden, "/favorite/isfavored?username=other&title=x&creator=other");
        foreach (var path in new[] { "account/getsettings", "account/getpantry", "fridge/get", "grocery/getgrocerylists" })
            await Status(Forbidden, $"/{path}?userId={other.Id}");
        var foreign = new { userId = other.Id, userName = other.UserName };
        foreach (var path in new[] { "account/updatesettings", "account/updatepantry", "grocery/createplan",
                     "grocery/creategrocerylist", "favorite/recipe", "favorite/ingredient" })
            await Status(Forbidden, "/" + path, foreign);
        await Status(Forbidden, "/account/public-profile", foreign, "PUT");
        await Status(Forbidden, "/account/update", new { oldUsername = "other", username = "changed", other.Email });
        await Status(Forbidden, "/account/update", new { oldUsername = "owner", username = "owner", owner.Email, role = "Admin" });
        await Status(BadRequest, "/account/update", new { oldUsername = "owner", username = "owner", email = "changed@example.invalid" });
        await Status(OK, "/account/update", new { oldUsername = "owner", username = "renamed", owner.Email });
        await Status(OK, "/account/get?username=renamed");
        Assert.Equal("other", (await db.Users.AsNoTracking().SingleAsync(u => u.Id == other.Id)).UserName);
    }

    [Fact]
    public async Task Deleting_a_user_preserves_their_favorited_content()
    {
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        Assert.True((await users.AddToRoleAsync(owner, "Admin")).Succeeded);
        var recipe = new Recipe { Creator = owner, Title = "Shared" };
        var salt = new Ingredient { Name = "Salt" };
        db.Add(new Favorites { User = other, Recipes = new() { recipe }, Ingredients = new() { salt } });
        await db.SaveChangesAsync();
        await Login();
        await Status(OK, "/dashboard/deleteusers", new[] { new { other.Id } });
        Assert.False(await db.Users.AnyAsync(u => u.Id == other.Id));
        Assert.True(await db.Recipes.AnyAsync(r => r.Id == recipe.Id));
        Assert.True(await db.Ingredients.AnyAsync(i => i.Id == salt.Id));
    }

    [Fact]
    public async Task Foreign_fridge_grocery_and_plan_ids_do_not_authorize_mutations()
    {
        var fridge = new Fridge { User = other, Name = "Private" };
        var grocery = new FridgeGrocery { FridgeId = fridge.Id };
        var recipe = new Recipe { Title = "Soup", Creator = other };
        var meal = new PlannedRecipe { Recipe = recipe, User = other, PlannedDate = DateTime.Today, Servings = 2 };
        db.AddRange(fridge, grocery, meal);
        await db.SaveChangesAsync();
        await Login();
        await Status(NotFound, $"/fridge/retire?fridgeId={fridge.Id}", method: "PUT");
        await Status(NotFound, $"/fridge/unretire?fridgeId={fridge.Id}", method: "PUT");
        await Status(NotFound, $"/fridge/getgroceries?fridgeId={fridge.Id}");
        await Status(NotFound, "/fridge/addgrocery", new { fridgeId = fridge.Id });
        await Status(NotFound, $"/fridge/removegrocery?id={grocery.Id}", method: "POST");
        await Status(NotFound, $"/foodplan/{meal.Id}?userId={other.Id}", method: "DELETE");
        await Status(NotFound, $"/foodplan/{meal.Id}", new { userId = other.Id, recipeId = recipe.Id, meal.PlannedDate, servings = 3 }, "PUT");
        await Status(OK, "/fridge/add", new { name = "Mine", userId = other.Id });
        var owned = await db.Fridges.AsNoTracking().SingleAsync(f => f.User.Id == owner.Id);
        await Status(OK, $"/fridge/retire?fridgeId={owned.Id}", method: "PUT");
        Assert.True(await db.FridgeGroceries.AnyAsync(g => g.Id == grocery.Id));
        Assert.Equal(2, (await db.Set<PlannedRecipe>().AsNoTracking().SingleAsync()).Servings);
    }

    [Fact]
    public async Task Recipe_and_ingredient_batches_authorize_every_object_before_writing()
    {
        var mine = new Recipe { Creator = owner, Title = "Mine", Instructions = "Mix" };
        var theirs = new Recipe { Creator = other, Title = "Theirs", Instructions = "Bake" };
        var flour = new Ingredient { Name = "Flour" };
        var a = new RecipeIngredient { Recipe = mine, Ingredient = flour };
        var b = new RecipeIngredient { Recipe = theirs, Ingredient = flour };
        db.AddRange(a, b);
        await db.SaveChangesAsync();
        await Login();
        await Status(Forbidden, "/recipe/create", new { creator = "other", ingredients = Array.Empty<object>() });
        await Status(NotFound, "/recipe/addingredients?creator=other&title=Theirs", Array.Empty<object>());
        await Status(NotFound, "/recipe/update", new { creator = "other", oldTitle = "Theirs", title = "Changed" });
        var line = new { recipeIngredientId = b.Id };
        await Status(NotFound, "/recipe/update", new { creator = "owner", oldTitle = "Mine", ingredients = new[] { line } });
        await Status(NotFound, "/recipe/delete", new[] { mine.Id, theirs.Id });
        await Status(NotFound, "/recipe/deleterecipeingredient", new[] { new { recipeIngredientId = a.Id }, line });
        await Status(BadRequest, "/recipe/deleterecipeingredient", new[] { new { name = "Flour" } });
        Assert.Equal(2, await db.Recipes.CountAsync());
        Assert.Equal(2, await db.RecipeIngredients.CountAsync());
        await Status(OK, "/recipe/update", new { creator = "owner", oldTitle = "Mine", title = "Updated", ingredients = Array.Empty<object>() });
        Assert.Equal("Updated", (await db.Recipes.AsNoTracking().SingleAsync(r => r.Id == mine.Id)).Title);
        await Status(OK, "/recipe/deleterecipeingredient", new[] { new { recipeIngredientId = a.Id } });
        await Status(OK, "/recipe/delete", new[] { mine.Id });
        Assert.Equal(theirs.Id, (await db.Recipes.AsNoTracking().SingleAsync()).Id);
        Assert.Equal(b.Id, (await db.RecipeIngredients.AsNoTracking().SingleAsync()).Id);
    }
}
