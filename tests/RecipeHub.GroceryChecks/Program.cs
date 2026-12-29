using RecipeHub.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;
using RecipeHub;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Infrastructure;
using System.Net.Http.Headers;
using System.Text.Json;

var cs = new MySqlConnectionStringBuilder {
    Server = "127.0.0.1", Port = uint.Parse(Environment.GetEnvironmentVariable("SHOP_PORT")),
    Database = "shopping_fixture", UserID = "fixture", Password = Environment.GetEnvironmentVariable("MYSQL_PASSWORD")
};
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
    ApplicationName = typeof(Startup).Assembly.FullName, EnvironmentName = "Production"
});
builder.Configuration.Sources.Clear();
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string> {
    ["ConnectionStrings:MySql"] = cs.ConnectionString, ["GrocerySync:Enabled"] = "true",
    ["JWTSettings:SigningKeyBase64"] = args.Contains("--peer") ? Environment.GetEnvironmentVariable("FIXTURE_SIGNER") : Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), ["JWTSettings:validIssuer"] = "Isolated",
    ["JWTSettings:validAudience"] = "Local", ["JWTSettings:expiryInMinutes"] = "120", ["Logging:LogLevel:Default"] = "Warning"
});
var startup = new Startup(builder.Configuration);
// Explicit opt-in for the local live deals check. Never load the development
// connection string, AI services or JWT settings into this disposable host.
if (args.Contains("--serve") && Environment.GetEnvironmentVariable("DEALS_LOCAL_CATALOG") == "1")
{
    foreach (var (provider, calls) in new[] { ("ShelfAtlas", 24), ("Madpris", 24), ("Photon", 5) })
        foreach (var key in new[] { "PerMinute", "Daily", "Monthly" })
            builder.Configuration[$"ProviderBudgets:{provider}:{key}"] = calls.ToString();
    using var config = JsonDocument.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("DEALS_LOCAL_SETTINGS")
        ?? "RecipeHub.Api/appsettings.Development.local.json"),
        new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
    builder.Configuration["ShelfAtlas:ApiKey"] = config.RootElement.GetProperty("ShelfAtlas").GetProperty("ApiKey").GetString();
}
var preferencesFixture = args.Contains("--preferences-fixture");
var automation = preferencesFixture || args.Contains("--automation");
if (automation)
{
    builder.Configuration["Assistant:Enabled"] = "true";
    builder.Configuration["Assistant:Issuer"] = "https://api.example.invalid";
    builder.Configuration["Assistant:Web"] = "https://web.example.invalid";
    builder.Configuration["Assistant:ClientId"] = "local-assistant";
    builder.Configuration["Assistant:Callback"] = "https://client.example.invalid/callback";
    builder.Configuration["Assistant:Node"] = Environment.GetEnvironmentVariable("FIXTURE_NODE");
    builder.Configuration["Assistant:Worker"] = Environment.GetEnvironmentVariable("FIXTURE_WORKER");
}
if (preferencesFixture)
{
    builder.Configuration["JWTSettings:SigningKeyBase64"] = Environment.GetEnvironmentVariable("FIXTURE_SIGNER");
    builder.Configuration["Assistant:ClientId"] = RecipeHub.Api.Assistant.AssistantOptions.DesktopId;
    builder.Configuration["Assistant:WeeklyEnabled"] = "true";
    builder.Configuration["Assistant:Embedded"] = "true";
    builder.Configuration["Email:Host"] = "mail.example.invalid";
    builder.Configuration["Email:FromAddress"] = "fixture@example.invalid";
    builder.Configuration["Email:Enabled"] = (!args.Contains("noemail")).ToString();
}
startup.ConfigureServices(builder.Services);
if (preferencesFixture)
    builder.Services.AddSingleton<RecipeHub.ApplicationService.Interfaces.IEmailSender, FixtureMail>();
if (automation)
{
    builder.Services.AddSingleton<TimeProvider>(new FixtureClock());
    builder.Services.AddSingleton<IGroceryOfferService, FixturePrices>();
}
if (args.Contains("--serve") && Environment.GetEnvironmentVariable("GROCERY_RECORDINGS") is { } captures)
{
    if (Environment.GetEnvironmentVariable("DEALS_LOCAL_CATALOG") == "1") throw new Exception("Choose live or replay");
    Console.WriteLine("OFFLINE REPLAY · captured products and fixture points");
    builder.Configuration["ShelfAtlas:ApiKey"] = "replay";
    foreach (var source in new[] { "Photon", "Madpris", "ShelfAtlas" }) {
        foreach (var period in new[] { "PerMinute", "Daily", "Monthly" })
            builder.Configuration[$"ProviderBudgets:{source}:{period}"] = "24";
        builder.Services.AddHttpClient(source).ConfigurePrimaryHttpMessageHandler(() => new RecordedFeed(captures,source));
    }
}
builder.Services.AddControllers().AddApplicationPart(typeof(Startup).Assembly);
await using var app = builder.Build();
startup.Configure(app, app.Environment, app.Services.GetRequiredService<ILogger<Startup>>());
if (args.Contains("--peer")) {
    RecipeHub.Program.CheckDatabase(app);
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();
    Console.WriteLine("PEER " + app.Urls.Single());
    await Task.Delay(TimeSpan.FromSeconds(90));
    return;
}
using var scope = app.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
if (preferencesFixture)
{
    await PreferenceFixture.Run(app, db, scope.ServiceProvider.GetRequiredService<UserManager<User>>(), args[1]);
    return;
}
void Check(bool ok, string message) {
    if (!ok) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}
await db.Database.OpenConnectionAsync();
var cmd = db.Database.GetDbConnection().CreateCommand();
cmd.CommandText = "select count(*) from information_schema.tables where table_schema=database()";
Check(Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0 && cmd.Connection.ServerVersion.StartsWith("8.4."),
    "empty loopback MySQL " + cmd.Connection.ServerVersion);

if (args.Contains("--collections"))
{
    await CollectionChecks.Run(app, db, scope.ServiceProvider.GetRequiredService<UserManager<User>>(), args.Contains("--serve"), args.Contains("--studio"));
    return;
}

var migrator = db.GetService<IMigrator>();
const string baseline = "20261216000100_EnsureFridgeTables";
var upgrade = migrator.GenerateScript(baseline);
if (Environment.GetEnvironmentVariable("SHOP_SQL") is { } output)
    File.WriteAllText(output, upgrade);
await migrator.MigrateAsync(baseline);
// Preserve the known production history-only migration and absent legacy list table.
await db.Database.ExecuteSqlRawAsync("INSERT INTO __EFMigrationsHistory VALUES ('20260824201117_MakeFridgeUserIdExplicit','6.0.36')");
await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS GroceryIngredients, GroceryLists");
try {
    RecipeHub.Program.CheckDatabase(app);
    throw new Exception("Production accepted pending migrations");
} catch (InvalidOperationException failure) when (failure.Message.StartsWith("Pending migrations")) {
    Check((await db.Database.GetPendingMigrationsAsync()).Count() == 7, "Production refuses pending releases and leaves history untouched");
}
var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
foreach (var name in new[] { "local", "second", "legacy", "tests", "other", "week", "variety", "expired", "ranges" }) {
    var user = new User { UserName = name, Email = name + "@example.invalid", EmailConfirmed = true };
    if (!(await manager.CreateAsync(user, "Testpass1")).Succeeded) throw new Exception("Test login setup");
    db.UserSettings.Add(new UserSettings { Identity = user, PantryItems = "[]", Theme = "Light", RecipesTheme = "Pretty", MyRecipesTheme = "Pretty" });
    if (name != "local") continue;
    var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
    void Meal(string title, int servings, params (string name, decimal amount)[] rows) {
        var recipe = new Recipe { Title = title, Creator = user, Language = "English", Portions = "4", Instructions = "Prepare four servings." };
        foreach (var (ingredient, amount) in rows)
            db.Add(new RecipeIngredient { Ingredient = new Ingredient { Name = ingredient }, Recipe = recipe,
                AmountType = ingredient == "Eggs" ? "Piece" : "Gram", Amount = amount });
        for (int i = 0; i < servings; i++)
            db.Add(new PlannedRecipe { Recipe = recipe, User = user, Servings = 1, MealSlot = i % 2 == 0 ? "Dinner" : "Lunch",
                PlannedDate = monday.AddDays(servings == 2 ? 6 : i) });
    }
    Meal("Lemon Chicken and Bulgur Bowls", 6, ("Chicken breast",500), ("Dry bulgur",240), ("Canned chickpeas",240), ("Frozen mixed vegetables",400));
    Meal("Potato and Egg Skillet", 6, ("Potatoes",1000), ("Eggs",8), ("Cottage cheese",600), ("Frozen chopped spinach",300));
    Meal("Beef and Bean Chilli", 2, ("Lean minced beef",400), ("Kidney beans",480), ("Chopped tomatoes",800), ("Brown rice",240));
}
await db.SaveChangesAsync();
db.ChangeTracker.Clear();
async Task<int> Scalar(string query) {
    cmd.CommandText = query;
    return Convert.ToInt32(await cmd.ExecuteScalarAsync());
}
var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot.Model;
var initialized = db.GetService<IModelRuntimeInitializer>().Initialize(snapshot, true);
var differences = db.GetService<IMigrationsModelDiffer>().GetDifferences(
    initialized.GetRelationalModel(), db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.GetRelationalModel());
foreach (var difference in differences) {
    var table = difference.GetType().GetProperty("Table")?.GetValue(difference);
    var column = difference.GetType().GetProperty("Name")?.GetValue(difference);
    Console.WriteLine($"MODEL {difference.GetType().Name} {table} {column}");
}
Check(differences.Count == 0, "EF snapshot matches the integrated MySQL design model");
await db.Database.ExecuteSqlRawAsync("CREATE TABLE ShoppingContributions (collision int)");
try {
    await db.Database.MigrateAsync();
    throw new Exception("collision was silently accepted");
} catch (MySqlException e) when (e.Number == 1050) {
    Check((await db.Database.GetPendingMigrationsAsync()).Count() == 7 &&
        await Scalar("SELECT COUNT(*) FROM ShoppingLists") == 0 &&
        await Scalar("SELECT COUNT(*) FROM PlannedRecipes") == 14, "partial DDL not stamped, existing plan intact");
    await db.Database.ExecuteSqlRawAsync("DROP TABLE ShoppingContributions, ShoppingLists");
}
const string syncMigration = RecipeHub.Infrastructure.Migrations.AddShoppingSync.MigrationId;
const string preferencesMigration = RecipeHub.Infrastructure.Migrations.AddShoppingPreferences.MigrationId;
await migrator.MigrateAsync(syncMigration);
var probe = (await db.Users.FirstAsync()).Id;
var listProbe = Guid.NewGuid();
await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ShoppingLists VALUES ({listProbe},{probe},0,UTC_TIMESTAMP(),UTC_TIMESTAMP())");
async Task Guard(string target, string table) {
    try { await migrator.MigrateAsync(target); throw new Exception("unsafe downgrade"); }
    catch (MySqlException error) when (error.Number == 3819) {
        Check(await Scalar("SELECT COUNT(*) FROM " + table) == 1,"populated downgrade blocked for " + table);
    }
}
await Guard(baseline, "ShoppingLists");
await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM ShoppingLists WHERE Id={listProbe}");
await migrator.MigrateAsync(preferencesMigration);
await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ShoppingPreferences VALUES ({probe},JSON_OBJECT())");
await Guard(syncMigration,"ShoppingPreferences");
await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM ShoppingPreferences WHERE OwnerId={probe}");
await db.Database.CloseConnectionAsync();
await db.Database.OpenConnectionAsync();
await db.Database.MigrateAsync();
await migrator.MigrateAsync(baseline);
Check((await db.Database.GetPendingMigrationsAsync()).SequenceEqual(new[] {
    RecipeHub.Infrastructure.Migrations.AddShoppingSync.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddShoppingPreferences.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddWeeklyMealsAndProviderUsage.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddAssistant.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddRecipeCollections.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddProfileStudio.MigrationId,
    RecipeHub.Infrastructure.Migrations.AddProfileWebsites.MigrationId }), "empty sync downgrade");
// EF's normal migration runner sends each raw SQL operation separately. Run the
// exact exported batch too, so missing statement delimiters cannot pass unnoticed.
await using (var scriptConnection = new MySqlConnection(new MySqlConnectionStringBuilder(cs.ConnectionString) {
    AllowUserVariables = true
}.ConnectionString)) {
    await scriptConnection.OpenAsync();
    await using var batch = new MySqlCommand(upgrade, scriptConnection);
    await batch.ExecuteNonQueryAsync();
}
Check(await Scalar("SELECT COUNT(*) FROM __EFMigrationsHistory") == 43 &&
    await Scalar("SELECT COUNT(*) FROM information_schema.tables WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME IN ('ShoppingLists','ShoppingContributions','ShoppingOperations','ShoppingPreferences','WeeklyMeals','ProviderUsage','AssistantAccounts','AssistantDrafts','ProfileSites','ProfilePhotos','RecipeCollections','CollectionRecipes','PrivateRecipes') AND ENGINE='InnoDB'") == 13,
    "full exported SQL batch creates thirteen InnoDB tables and exactly seven history entries");
Check(!(await db.Database.GetPendingMigrationsAsync()).Any() && await db.PlannedRecipes.CountAsync() == 14 &&
    await db.UserSettings.CountAsync() == 9 && await db.RecipeIngredients.CountAsync() == 12, "upgrade, rollback, re-upgrade preserve existing data");

Check(await Scalar("SELECT COUNT(*) FROM information_schema.REFERENTIAL_CONSTRAINTS WHERE CONSTRAINT_SCHEMA=DATABASE() AND (TABLE_NAME LIKE 'Shopping%' OR TABLE_NAME='WeeklyMeals') AND DELETE_RULE='CASCADE'") == 5 &&
    await Scalar("SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema=DATABASE() AND table_name='ShoppingOperations' AND non_unique=0 AND seq_in_index=1") == 3,
    "five owner/list cascades and unique operation, snapshot and digest indexes");
RecipeHub.Program.CheckDatabase(app);
Check((await db.Database.GetAppliedMigrationsAsync()).Contains("20260824201117_MakeFridgeUserIdExplicit"), "clean Production gate preserves history-only migration");
var budget = app.Services.GetRequiredService<ProviderBudget>();
builder.Configuration["ProviderBudgets:probe:Pool"] = "checks";
builder.Configuration["ProviderBudgets:checks:Daily"] = "3";
builder.Configuration["ProviderBudgets:checks:Monthly"] = "4";
builder.Configuration["ProviderBudgets:checks:PerMinute"] = "10";
var reservations = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => budget.Reserve(i % 2 == 0 ? "probe" : "checks", default)));
Check(reservations.Count(ok => ok) == 3 && !await budget.Reserve("unconfigured", default), "shared concurrent daily quota, unset allowance fails closed");
builder.Configuration["ProviderBudgets:checks:Daily"] = "10";
Check(await budget.Reserve("checks", default) && !await budget.Reserve("probe", default), "monthly ceiling includes retries and failed daily reservation rolled back");
const string url = "http://localhost:55843";
app.Urls.Add(url);
await app.StartAsync();
// A second independent API process shares only the isolated database and ephemeral signing key.
var info = new System.Diagnostics.ProcessStartInfo("dotnet") {
    UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
};
info.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
info.ArgumentList.Add("--peer");
if (automation) info.ArgumentList.Add("--automation");
info.Environment["FIXTURE_SIGNER"] = builder.Configuration["JWTSettings:SigningKeyBase64"];
info.Environment.Remove("MYSQL_ROOT_PASSWORD");
using var peer = System.Diagnostics.Process.Start(info);
var address = "";
while (await peer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)) is { } lineRead) {
    if (lineRead.StartsWith("PEER ")) { address = lineRead.Substring(5); break; }
}
if (!address.StartsWith("http://127.0.0.1:")) throw new Exception("Peer failed");
_ = peer.StandardOutput.ReadToEndAsync();
HttpClient Client() => new() { BaseAddress = new Uri(url) };
async Task<(HttpClient client, string id)> Login(string name, bool onPeer = false) {
    var client = onPeer ? new HttpClient { BaseAddress = new Uri(address) } : Client();
    var res = await client.PostAsJsonAsync("/auth/login", new { identity = name + "@example.invalid", password = "Testpass1" });
    var data = await res.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("authToken").GetString());
    return (client, data.GetProperty("id").GetString());
}
const string path = "/grocery/list";
const string writes = path + "/changes";
async Task<HttpResponseMessage> Post(HttpClient client, object body, string tag, string route = writes) {
    using var req = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
    if (tag != null) req.Headers.TryAddWithoutValidation("If-Match", tag);
    return await client.SendAsync(req);
}
async Task<string> Tag(HttpClient client) => (await client.GetAsync(path)).EnsureSuccessStatusCode().Headers.ETag.ToString();
async Task<JsonElement> Json(HttpResponseMessage res) => await res.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
int Status(HttpResponseMessage res) => (int)res.StatusCode;
var anon = Client();
var (a, id) = await Login("tests");
var (b, _) = await Login("tests", true);
var (other, otherId) = await Login("other");
const string preferences = "/grocery/preferences";
var location = new { label = "Odense", latitude = 55.396, longitude = 10.389, radiusKm = 10,
    preferredChains = new[] { "Netto" }, excludedChains = new[] { "Lidl" }, memberships = Array.Empty<string>(), userId = otherId };
Check(Status(await anon.GetAsync(preferences)) == 401 && Status(await anon.PutAsJsonAsync(preferences, location)) == 401,
    "anonymous preference read and save denied");
Check(Status(await a.PutAsJsonAsync(preferences, location with { radiusKm = 0 })) == 400 &&
    Status(await a.PutAsJsonAsync(preferences, location)) == 200 &&
    (await Json(await b.GetAsync(preferences))).GetProperty("label").GetString() == "Odense" &&
    Status(await other.GetAsync(preferences)) == 204, "saved shopping location survives another login and ignores client owner");
Check(Status(await other.DeleteAsync(preferences)) == 204 && Status(await b.GetAsync(preferences)) == 200 &&
    Status(await b.DeleteAsync(preferences)) == 204 && Status(await a.GetAsync(preferences)) == 204, "owner-only preference removal");
var line = new { itemId = Guid.NewGuid(), name = "Oats", amount = 5.25m, amountType = "Gram" };
var op = new { operationId = Guid.NewGuid(), kind = "add", items = new[] { line }, userId = otherId };
var tag = await Tag(a);
var preflight = new HttpRequestMessage(HttpMethod.Options, writes);
preflight.Headers.Add("Origin","http://localhost:4200");
preflight.Headers.Add("Access-Control-Request-Method","POST");
preflight.Headers.Add("Access-Control-Request-Headers","authorization,if-match,if-none-match");
var cors = await anon.SendAsync(preflight);
var conditional = new HttpRequestMessage(HttpMethod.Get, path);
conditional.Headers.Add("If-None-Match",tag);
Check(cors.StatusCode == System.Net.HttpStatusCode.NoContent && cors.Headers.GetValues("Access-Control-Allow-Origin").Single()=="http://localhost:4200"
    && tag == "\"0\"" && Status(await a.SendAsync(conditional)) == 304 && (await a.GetAsync(path)).Headers.CacheControl.NoStore &&
    !await db.ShoppingLists.AnyAsync(), "strict CORS preflight, no-store, initial ETag and 304 without creating a list");
Check(Status(await a.GetAsync("/grocery/getgrocerylists?userId=" + id)) == 410 &&
    Status(await a.PostAsJsonAsync("/grocery/createplan",new {userId=id})) == 410 &&
    Status(await anon.PostAsJsonAsync("/grocery/locations",new {query="5000"})) == 401, "legacy routes retired and private location lookup requires bearer");
builder.Configuration["GrocerySync:Enabled"] = "false";
Check(Status(await a.GetAsync(path)) == 404 && Status(await Post(a, op, tag)) == 404, "disabled sync rejects reads and writes");
Check(Status(await a.GetAsync("/account/getpantry?userId=" + id)) == 200 &&
    Status(await a.GetAsync(preferences)) == 404, "disabled sync keeps versioned pantry available");
builder.Configuration["GrocerySync:Enabled"] = "true";
Check(Status(await anon.GetAsync(path)) == 401 && Status(await Post(anon, op, tag)) == 401 &&
    Status(await Post(anon, op, null, path + "/preview")) == 401, "anonymous reads, writes and preview denied");
Check(Status(await Post(a, op, null)) == 428 && Status(await Post(a, op with { items = new[] { line with { amount = -1 } } }, tag)) == 400,
    "conditional writes required and negative quantity rejected");
var same = await Task.WhenAll(Post(a, op, tag), Post(b, op, tag));
Check(same.All(x => Status(x) == 200) && (await Json(same[1])).GetProperty("version").GetInt32() == 1 &&
    Status(await Post(a, op with { items = new[] { line with { amount = 9 } } }, tag)) == 409, "simultaneous duplicate, lost acknowledgement and payload mismatch");
var edit = new { operationId = Guid.NewGuid(), kind = "edit", items = new[] { line with { amount = 10.25m } } };
var transfer = new { operationId = Guid.NewGuid(), kind = "transfer", ids = new[] { line.itemId } };
Check((await Json(await other.GetAsync(path + "?userId=" + id))).GetProperty("items").GetArrayLength() == 0 &&
    Status(await Post(other, edit, tag)) == 404 && Status(await Post(other, transfer, tag)) == 404 &&
    Status(await other.GetAsync("/account/getpantry?userId=" + id)) == 403,
    "client owner ignored and cross-user edits, transfers and pantry access denied");
tag = await Tag(a);
var race = await Task.WhenAll(Post(a, edit, tag), Post(b, edit with { operationId = Guid.NewGuid() }, tag));
Check(race.Select(Status).Order().SequenceEqual(new[] { 200, 412 }), "concurrent edits return a single winner");
var extra = op with { operationId = Guid.NewGuid(), items = new[] { line with { itemId = Guid.NewGuid() } } };
tag = await Tag(a);
var another = extra with { operationId = Guid.NewGuid(), items = new[] { line with { itemId = Guid.NewGuid() } } };
race = await Task.WhenAll(Post(a, extra, tag), Post(b, another, tag));
Check(race.Select(Status).Order().SequenceEqual(new[] { 200, 412 }) &&
    Status(await Post(a, Status(race[0]) == 412 ? extra : another, await Tag(a))) == 200, "concurrent adds and disjoint retry");
var pantryPath = "/account/getpantry?userId=" + id;
var pantryTag = (await a.GetAsync(pantryPath)).Headers.ETag.ToString();
tag = await Tag(a);
var settings = await db.UserSettings.SingleAsync(x => x.UserId == id);
settings.PantryItems = "{";
await db.SaveChangesAsync();
Check(Status(await a.GetAsync(pantryPath)) == 409 && Status(await Post(a, transfer, tag)) == 409 && tag == await Tag(a),
    "malformed pantry rolls transfer back");
settings.PantryItems = "[]";
await db.SaveChangesAsync();
var transferRace = await Task.WhenAll(Post(a, transfer, tag), Post(b, transfer, tag),
    b.PostAsJsonAsync("/account/updatesettings", new { userId=id,theme="Dark", preferredLanguage="Danish", recipesTheme="Pretty", myRecipesTheme="Pretty" }),
    a.PutAsJsonAsync(preferences,location));
Check(transferRace.All(r => Status(r) == 200) &&
    (await Json(await a.GetAsync(pantryPath))).EnumerateArray().Single().GetProperty("amount").GetDecimal() == 10.25m &&
    await db.ShoppingContributions.CountAsync(x => x.DeletedUtc != null) == 1, "transfer exactly once with tombstone");
Check((await Json(await b.GetAsync("/account/getsettings?userId="+id))).GetProperty("theme").GetString()=="Dark"
    && Status(await b.GetAsync(preferences))==200,"two API processes preserve concurrent settings, preference and stock");
Check(Status(await Post(b, new { userId = id, items = Array.Empty<object>() }, pantryTag, "/account/updatepantry")) == 412,
    "stale pantry replacement blocked");
var stock = await a.GetAsync(pantryPath);
var oldItems = (await Json(stock)).EnumerateArray().Single();
var save = new { userId = id, items = new object[] { oldItems,
    new { id = Guid.NewGuid(), name = "Oats", amount = 1, amountType = "Piece" } } };
Check(Status(await Post(a, save, null, "/account/updatepantry")) == 428 &&
    Status(await Post(a, save, stock.Headers.ETag.ToString(), "/account/updatepantry")) == 200,
    "pantry accepts only the version read by the caller");
var activeIds = (await Json(await a.GetAsync(path))).GetProperty("items").EnumerateArray()
    .Select(x => x.GetProperty("itemId").GetGuid()).ToArray();
var more = transfer with { operationId = Guid.NewGuid(), ids = activeIds };
Check(Status(await Post(a, more, await Tag(a))) == 200, "transfer multiple matching contributions");
var lots = (await Json(await a.GetAsync(pantryPath))).EnumerateArray().ToArray();
Check(lots.Length == 2 && lots.Single(x => x.GetProperty("amountType").GetString() == "Gram")
    .GetProperty("amount").GetDecimal() == 20.75m, "purchases add to stock and incompatible units remain separate");
var duplicate = new UserSettings { UserId = id, PantryItems = "[]" };
db.UserSettings.Add(duplicate);
await db.SaveChangesAsync();
Check((await Json(await a.GetAsync(pantryPath))).GetArrayLength() == 2, "empty settings sibling cannot hide stock");
duplicate.PantryItems = JsonSerializer.Serialize(new[] { new { Id = Guid.NewGuid(), Name = "Rice", AmountType = "Gram", Amount = 2 } });
await db.SaveChangesAsync();
Check(Status(await a.GetAsync(pantryPath)) == 409, "ambiguous populated pantry documents blocked");
var legacy = new { operationId = Guid.NewGuid(), kind = "import", snapshotId = Guid.NewGuid(),
    items = new[] { line with { itemId = Guid.NewGuid() }, line with { itemId = Guid.NewGuid() } } };
var digest = (await Json(await Post(a, legacy, null, path + "/preview"))).GetProperty("digest").GetString();
tag = await Tag(b);
var confirm = new { legacy.operationId, legacy.kind, legacy.snapshotId, legacy.items, digest, accepted = new[] { 0, 1 }, confirmed = true };
Check(Status(await Post(a, legacy, tag)) == 400 && Status(await Post(a, confirm, tag)) == 200 &&
    Status(await Post(a, confirm, tag)) == 200 && Status(await Post(b, confirm with { operationId = Guid.NewGuid(), snapshotId = Guid.NewGuid() }, tag)) == 200 &&
    await db.ShoppingContributions.CountAsync(x => x.SnapshotId != null) == 2, "explicit import, legitimate duplicates, receipt and content replay");
var (weekly, wid) = await Login("week");
var (secondWeek, _) = await Login("week", true);
const string review = "/foodplan/week/preview", commit = "/foodplan/week/confirm";
var food = new Dish("Apple", null, 100, 1, 2, "Prepare", false, [new Portion("Apple", 0.1m, "kg")]);
var days = Enumerable.Range(0, 7).Select(_ => new[] { food, food, food, food }).ToArray();
var proposal = new WeekProposal(Guid.NewGuid(), new DateTime(2026,12,28), 2, days,
    (await weekly.GetAsync("/account/getpantry?userId=" + wid)).Headers.ETag.ToString(), false, false);
var six = proposal with { Start = new DateTime(2026,12,29), Days = days[..6] };
Check((await Json(await Post(weekly,six,null,review))).GetProperty("needs")[0].GetProperty("amount").GetDecimal() == 4800 &&
    Status(await Post(weekly,six with { Days = [] },null,review)) == 400 &&
    Status(await Post(weekly,six with { Days = days.Concat(days).Append(days[0]).ToArray() },null,review)) == 400,
    "six-day Tuesday preview and invalid lengths");
var inspected = await Json(await Post(weekly, proposal, null, review));
var version = inspected.GetProperty("tag").GetString();
var accepted = proposal with { Confirmed = true };
Check(inspected.GetProperty("needs")[0].GetProperty("amount").GetDecimal() == 5600 &&
    Status(await Post(weekly, proposal, version, commit)) == 428 && Status(await Post(weekly, accepted, null, commit)) == 428 &&
    Status(await Post(other, accepted, version, commit)) == 412 && !await db.WeeklyMeals.AnyAsync(),
    "preview scales to grams, checks owner and requires explicit confirmation");
Check(Status(await weekly.PutAsJsonAsync(preferences,location)) == 200 &&
    Status(await Post(weekly,accepted,version,commit)) == 412, "location changes invalidate reviewed basket");
version = (await Json(await Post(weekly,proposal,null,review))).GetProperty("tag").GetString();
var recipeId = (await db.Recipes.FirstAsync()).Id;
var once = new PlannedRecipe { RecipeId = recipeId, UserId = wid, PlannedDate = proposal.Start, MealSlot = "Lunch" };
var recurring = new PlannedRecipe { RecipeId = recipeId, UserId = wid, PlannedDate = proposal.Start.AddDays(-7),
    MealSlot = "Dinner", RepeatWeekly = true };
db.AddRange(once, recurring);
await db.SaveChangesAsync();
Check(Status(await Post(weekly, accepted, version, commit)) == 412, "manual food plan edit invalidates pending review");
version = (await Json(await Post(weekly,proposal,null,review))).GetProperty("tag").GetString();
var confirmed = await Task.WhenAll(Post(weekly,accepted,version,commit), Post(secondWeek,accepted,version,commit));
var weekPath = "/foodplan?start=2026-12-28&end=2027-01-03";
var receipt = "/foodplan/week/receipt/" + accepted.OperationId;
Check(confirmed.All(r => Status(r) == 200) && Status(await weekly.GetAsync(receipt)) == 200 &&
    Status(await other.GetAsync(receipt)) == 404 && (await Json(await weekly.GetAsync(weekPath))).GetArrayLength() == 30 &&
    await db.PlannedRecipes.CountAsync(x => x.UserId == wid) == 2 &&
    (await Json(await other.GetAsync(weekPath))).GetArrayLength() == 0 &&
    (await Json(await weekly.GetAsync(path))).GetProperty("items").GetArrayLength() == 1,
    "simultaneous confirmations and recovery produce 28 private entries, one grocery line and one owner receipt");
var fresh = accepted with { OperationId = Guid.NewGuid() };
Check(Status(await Post(weekly, fresh, (await Json(await Post(weekly,fresh,null,review))).GetProperty("tag").GetString(),commit)) == 409 &&
    Status(await Post(weekly,accepted with { Adults = 3 },version,commit)) == 409, "duplicate week and operation mutation blocked");
fresh = fresh with { Replace = true, Adults = 3 };
version = (await Json(await Post(weekly,fresh,null,review))).GetProperty("tag").GetString();
await db.Database.ExecuteSqlRawAsync("ALTER TABLE WeeklyMeals ADD CONSTRAINT FailMeal CHECK (JSON_EXTRACT(Document, '$.Adults') <> 3)");
var beforeFailure = await Tag(weekly);
Check(Status(await Post(weekly,fresh,version,commit)) == 500 && await Tag(weekly) == beforeFailure &&
    Status(await weekly.GetAsync("/foodplan/week/receipt/" + fresh.OperationId)) == 404 &&
    await db.WeeklyMeals.CountAsync() == 28, "failed insert after grocery write rolls back entire confirmation");
await db.Database.ExecuteSqlRawAsync("ALTER TABLE WeeklyMeals DROP CHECK FailMeal");
Check(Status(await Post(weekly,fresh,version,commit)) == 200 && await db.WeeklyMeals.CountAsync() == 28 &&
    !await db.PlannedRecipes.AnyAsync(x => x.Id == once.Id) && await db.PlannedRecipes.AnyAsync(x => x.Id == recurring.Id) &&
    (await Json(await weekly.GetAsync(path))).GetProperty("items")[0].GetProperty("amount").GetDecimal() == 8400,
    "same operation recovers after failure and replaces exactly once");
// Simulate the pre-range persisted format with no per-meal grocery breakdown.
await db.Database.ExecuteSqlInterpolatedAsync(
    $"UPDATE ShoppingContributions SET Occurrences=NULL WHERE Stamp={fresh.OperationId} AND Source='planner'");
var partial = six with { OperationId = Guid.NewGuid(), Confirmed = true, Replace = true };
var preview = await Json(await Post(weekly,partial,null,review));
Check(preview.GetProperty("current").GetArrayLength() == 0 &&
    preview.GetProperty("previous").GetArrayLength() == 24 &&
    preview.GetProperty("old")[0].GetProperty("amount").GetDecimal() == 7200 &&
    Status(await Post(weekly,partial,preview.GetProperty("tag").GetString(),commit)) == 200 &&
    Status(await Post(weekly,partial,preview.GetProperty("tag").GetString(),commit)) == 200 &&
    (await Json(await weekly.GetAsync(path))).GetProperty("items").EnumerateArray()
        .Sum(i => i.GetProperty("amount").GetDecimal()) == 6000 &&
    await db.WeeklyMeals.CountAsync(x => x.OwnerId == wid) == 28 &&
    await db.PlannedRecipes.AnyAsync(x => x.Id == recurring.Id),
    "Tuesday to Sunday replaces 24 slots only, Monday retains 1200g, no phantom recurrence or duplicate");
var middle = partial with { OperationId = Guid.NewGuid(), Start = new DateTime(2027,1,2), Days = days[..2], Adults = 1 };
var weekend = await Json(await Post(weekly,middle,null,review));
Check(weekend.GetProperty("old")[0].GetProperty("amount").GetDecimal() == 1600 &&
    Status(await Post(weekly,middle,weekend.GetProperty("tag").GetString(),commit)) == 200 &&
    (await Json(await weekly.GetAsync(path))).GetProperty("items").EnumerateArray().Sum(i => i.GetProperty("amount").GetDecimal()) == 5200,
    "nested weekend replacement preserves remaining four days");
Check(Status(await weekly.GetAsync("/foodplan?start=2027-01-03&end=2027-01-02")) == 400 &&
    Status(await weekly.GetAsync("/foodplan?start=2027-01-03&end=2027-01-17")) == 400 &&
    Status(await weekly.GetAsync("/foodplan?start=2027-01-03T00:00:00Z&end=2027-01-04")) == 400,
    "browser read rejects reversed, oversized and timestamp ranges");
var planned = (await Json(await weekly.GetAsync(path))).GetProperty("items").EnumerateArray()
    .Single(x => x.GetProperty("amount").GetDecimal() == 800);
var plannerEdit = new { operationId = Guid.NewGuid(), kind = "edit",
    items = new[] { line with { itemId = planned.GetProperty("itemId").GetGuid(), amount = 777, name = "Apple" } } };
Check(Status(await Post(weekly,plannerEdit,await Tag(weekly))) == 200 &&
    (await Json(await Post(weekly,middle with { OperationId = Guid.NewGuid() },null,review))).GetProperty("blocked").GetBoolean(),
    "edited planner import protected against replacement");
var account = await manager.FindByIdAsync(wid);
account.UserName = "renamed";
Check((await manager.UpdateAsync(account)).Succeeded && Status(await weekly.GetAsync(receipt)) == 200 &&
    Status(await secondWeek.GetAsync(preferences)) == 200, "rename retains ownership by subject on both processes");
Check((await manager.SetLockoutEndDateAsync(account,DateTimeOffset.UtcNow.AddMinutes(2))).Succeeded &&
    Status(await weekly.GetAsync(receipt)) == 401 && Status(await Post(secondWeek,fresh,version,commit)) == 401 &&
    (await manager.SetLockoutEndDateAsync(account,null)).Succeeded, "lockout blocks readback and retries");
var reset = await manager.GeneratePasswordResetTokenAsync(account);
Check((await manager.ResetPasswordAsync(account, reset, "Newtestpass2")).Succeeded &&
    Status(await secondWeek.GetAsync(receipt)) == 401, "password reset invalidates other process immediately after commit");
Check(Status(await weekly.GetAsync(path)) == 401 && Status(await weekly.GetAsync(preferences)) == 401 &&
    Status(await Post(weekly, fresh, version, commit)) == 401, "revocation blocks pending writes, preference reads and replays");
if (!args.Contains("--serve")) {
    // Mirror account closure in this disposable database. Settings restrict user deletion.
    var removed = await manager.FindByIdAsync(otherId);
    db.UserSettings.RemoveRange(await db.UserSettings.Where(s => s.UserId == otherId).ToListAsync());
    await db.SaveChangesAsync();
    Check((await manager.DeleteAsync(removed)).Succeeded && Status(await other.GetAsync(path)) == 401 &&
        Status(await other.PutAsJsonAsync(preferences,location)) == 401, "deleted subject cannot re-create owned data");
}
if (automation) {
    // Separate process and rate limit window for the custom range protocol suite.
    var (rangeClient, rangeId) = await Login("ranges", true);
    await AutomationChecks.Ranges(db, rangeClient, rangeId);
    var stockPath = "/account/getpantry?userId=" + rangeId;
    var rangeLots = new[] {
        new { id = Guid.NewGuid(), name = "Apple", amount = 0.6m, amountType = "kg", expirationDate = "2099-12-30" },
        new { id = Guid.NewGuid(), name = "Apple", amount = 2m, amountType = "kg", expirationDate = "2099-11-30" }
    };
    var pantryVersion = (await rangeClient.GetAsync(stockPath)).Headers.ETag.ToString();
    (await Post(rangeClient,new {userId=rangeId,items=rangeLots},pantryVersion,"/account/updatepantry")).EnsureSuccessStatusCode();
    var oneDay = new WeekProposal(Guid.NewGuid(),new DateTime(2099,12,1),1,days[..1],
        (await rangeClient.GetAsync(stockPath)).Headers.ETag.ToString(),true,true);
    var dated = oneDay with { OperationId=Guid.NewGuid(), Start=oneDay.Start.AddDays(-1), Days=days[..3] };
    var throughExpiry = await Json(await Post(rangeClient,dated,null,review));
    Check(throughExpiry.GetProperty("needs")[0].GetProperty("amount").GetDecimal() == 200,
        "three-day period allocates earliest expiry first and excludes stock after its expiry date");
    var dayOne = await Json(await Post(rangeClient,oneDay,null,review));
    Check(dayOne.GetProperty("needs").GetArrayLength() == 0 &&
        Status(await Post(rangeClient,oneDay,dayOne.GetProperty("tag").GetString(),commit)) == 200,
        "fully stocked day saves without new groceries");
    var nextDay = oneDay with { OperationId=Guid.NewGuid(),Start=oneDay.Start.AddDays(1) };
    Check((await Json(await Post(rangeClient,nextDay,null,review))).GetProperty("needs")[0].GetProperty("amount").GetDecimal() == 200 &&
        (await Json(await Post(rangeClient,nextDay with { UsePantry=false },null,review))).GetProperty("needs")[0].GetProperty("amount").GetDecimal() == 400 &&
        (await rangeClient.GetAsync(stockPath)).Headers.ETag.ToString() == oneDay.PantryTag,
        "future reservations, expiry and disabled pantry prevent double stock deduction without changing inventory");
    var occurrence = new {entryId=Guid.NewGuid(),date="2099-12-02",servings=1};
    var manualWeek = new {operationId=Guid.NewGuid(),kind="week",week="2099-12-02",end="2099-12-03",
        items=new[] {new {itemId=Guid.NewGuid(),name="Rice",amount=900,amountType="Gram",sourceRecipeId=recipeId,
            sourceWeek="2099-12-02",occurrences=new[] {occurrence,occurrence with { date="2099-12-03",servings=2 }}}}};
    (await Post(rangeClient,manualWeek,await Tag(rangeClient))).EnsureSuccessStatusCode();
    var dayTwo = await Json(await Post(rangeClient,nextDay,null,review));
    Check(dayTwo.GetProperty("old")[0].GetProperty("amount").GetDecimal() == 300 &&
        Status(await Post(rangeClient,nextDay,dayTwo.GetProperty("tag").GetString(),commit)) == 200 &&
        (await Json(await rangeClient.GetAsync(path))).GetProperty("items").EnumerateArray().Any(x =>
            x.GetProperty("itemId").GetGuid() == manualWeek.items[0].itemId && x.GetProperty("amount").GetDecimal() == 600 &&
            x.GetProperty("occurrences").GetArrayLength() == 1) &&
        Status(await Post(rangeClient,manualWeek with { operationId=Guid.NewGuid() },await Tag(rangeClient))) == 409,
        "manual food-plan import split by servings and repeat import blocked over private meals");
}
if (!peer.HasExited) { peer.Kill(); await peer.WaitForExitAsync(); }
if (automation) {
    var (ownerClient, ownerId) = await Login("variety");
    var (foreignClient, foreignId) = await Login("second");
    await AutomationChecks.Run(db, app.Services, ownerClient, ownerId, foreignClient, foreignId);
}
try {
    await migrator.MigrateAsync(baseline);
    throw new Exception("Downgrade discarded populated sync tables");
} catch (MySqlException e) when (e.Number == 3819) {
    Check(await db.ShoppingLists.AnyAsync() && !(await db.Database.GetPendingMigrationsAsync()).Any(),
        "populated downgrade refused, data and migration history intact");
}
if (args.Contains("--serve")) {
    Console.WriteLine("READY for local browser acceptance");
    var stop = Path.Combine(AppContext.BaseDirectory, "stop.fixture");
    while (!File.Exists(stop) && !app.Lifetime.ApplicationStopping.IsCancellationRequested)
        await Task.Delay(500);
    cmd.CommandText = "SELECT Pool, Used FROM ProviderUsage WHERE Period BETWEEN 100000 AND 999999";
    await using (var usage = await cmd.ExecuteReaderAsync())
        while (await usage.ReadAsync()) Console.WriteLine($"USAGE {usage[0]} {usage[1]}");
    await app.StopAsync();
} else await app.StopAsync();
