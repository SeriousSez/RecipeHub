using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities.Plan;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Models;
using RecipeHub.Infrastructure;

sealed class FixtureClock : TimeProvider
{
    public TimeSpan Offset;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
}

sealed class FixturePrices(TimeProvider clock) : IGroceryOfferService
{
    public int Calls;
    public bool Exhausted;
    public bool TimedOut;
    public bool IsConfigured(GroceryOfferSearchViewModel model) => true;
    public Task<GroceryOfferSearchResponse> FindNearbyOffersAsync(GroceryOfferSearchViewModel model)
    {
        Calls++;
        if (model.ForceRefresh || model.IngredientNames.Count > 16 || model.Latitude != 55.396 ||
            model.Longitude != 10.389 || !model.ExcludedChains.Contains("Lidl"))
            throw new Exception("Expected bounded saved-location query");
        if (Exhausted) throw new GroceryOfferProviderException(429);
        if (TimedOut) throw new TaskCanceledException("Provider deadline exceeded");
        var day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow().UtcDateTime, "Europe/Copenhagen").Date;
        var result = new GroceryOfferSearchResponse {
            Stores = [new() { Id = "demo" }], GeneratedAtUtc = DateTime.UtcNow,
            Providers = [new("ShelfAtlas", "ok", 1, 1, 0, 0), new("Madpris","ok",1,1,0,1)]
        };
        foreach (var name in model.IngredientNames)
        {
            var campaign = name is "Chicken breast" or "Skyr";
            var size = name is "Bananas" or "Apples" or "Eggs" ? "6 stk" : "1 kg";
            result.Offers.Add(new() {
                StoreId = "demo", StoreName = "Demo", ChainName = "Netto", ProductId = name, Currency = "DKK",
                IngredientName = name, ProductName = name + " " + size, PackageSize = size, MatchQuality = "exact",
                Price = name switch { "Chicken breast" => 45, "Lean minced beef" => 69, "Skyr" => 19, "Cottage cheese" => 30, _ => 12 },
                Provider = campaign ? "ShelfAtlas" : "Madpris", PriceKind = campaign ? "campaign" : "regular",
                PriceStatus = campaign ? "verified" : "estimate", ValidFrom = day.AddDays(-1), ValidTo = day.AddDays(1)
            });
        }
        return Task.FromResult(result);
    }
}

static class AutomationChecks
{
    const string Issuer = "https://api.example.invalid";
    const string Resource = Issuer + "/mcp";
    const string Callback = "https://client.example.invalid/callback";
    const string All = "recipes.read pantry.read groceries.read foodplan.read preferences.read offers.read groceries.write foodplan.write offline_access";
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        Console.WriteLine("PASS " + detail);
    }
    static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    static string Str(this JsonElement e, string key) => e.GetProperty(key).GetString();
    static string Param(string location, string key) => QueryHelpers.ParseQuery(new Uri(location).Query)[key];
    static HttpClient Client(HttpClient owner, string access = null)
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = owner.BaseAddress };
        if (access != null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return c;
    }
    static Dictionary<string,string> Fields() => new() { ["client_id"] = "local-assistant", ["resource"] = Resource };
    static Task<HttpResponseMessage> Token(HttpClient client, Dictionary<string,string> fields) =>
        client.PostAsync("/oauth/token", new FormUrlEncodedContent(fields));
    static async Task<JsonElement> Connect(HttpClient owner, string scopes, bool probe = false)
    {
        using var c = Client(owner);
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var state = Guid.NewGuid().ToString();
        var auth = Fields();
        auth["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        auth["code_challenge_method"] = "S256";
        auth["state"] = state;
        auth["scope"] = scopes;
        auth["redirect_uri"] = Callback;
        auth["response_type"] = "code";
        string Url() => QueryHelpers.AddQueryString("/oauth/authorize", auth);
        async Task<string> Start()
        {
            var redirect = await c.GetAsync(Url());
            if (redirect.StatusCode != HttpStatusCode.Found) throw new Exception("Authorization failed " + redirect.StatusCode);
            return Param(redirect.Headers.Location.AbsoluteUri, "request");
        }
        if (probe)
        {
            Check((await c.GetAsync(Url().Replace("callback","callback.evil"))).StatusCode == HttpStatusCode.BadRequest &&
                (await c.GetAsync(Url().Replace("S256","plain"))).StatusCode == HttpStatusCode.BadRequest, "exact callback and PKCE required");
            var denied = new { request = await Start(), allow = false };
            var deniedResponse = await Json(await owner.PostAsJsonAsync("/assistant/consent", denied));
            Check(Param(deniedResponse.Str("redirect"), "error") == "access_denied" &&
                (await owner.PostAsJsonAsync("/assistant/consent", denied)).StatusCode == HttpStatusCode.BadRequest,
                "denial returns no code and consumes consent request");
        }
        var decision = new { request = await Start(), allow = true };
        if (probe) Check((await c.PostAsJsonAsync("/assistant/consent", decision)).StatusCode == HttpStatusCode.Unauthorized &&
            (await Json(await owner.GetAsync("/assistant?request=" + decision.request))).GetProperty("requested").GetArrayLength() ==
            scopes.Split(' ').Length, "only signed in owner can consent to disclosed scopes");
        var callback = (await Json(await owner.PostAsJsonAsync("/assistant/consent", decision))).Str("redirect");
        Check(callback.StartsWith(Callback + "?") && Param(callback, "state") == state && Param(callback, "iss") == Issuer,
            "callback, issuer and state");
        var exchange = Fields();
        exchange["grant_type"] = "authorization_code";
        exchange["code"] = Param(callback, "code");
        exchange["redirect_uri"] = Callback;
        exchange["code_verifier"] = verifier;
        if (probe)
        {
            var bad = new Dictionary<string,string>(exchange) { ["code_verifier"] = new string('A', 50) };
            Check((await Token(c, bad)).StatusCode == HttpStatusCode.BadRequest &&
                (await Token(c, new(exchange) { ["resource"] = Issuer })).StatusCode == HttpStatusCode.BadRequest,
                "wrong verifier and audience denied");
        }
        var response = await Json(await Token(c, exchange));
        if (probe) Check((await Token(c, exchange)).StatusCode == HttpStatusCode.BadRequest &&
            !response.TryGetProperty("refresh_token", out _), "one-use code and renewal opt-in");
        return response;
    }

    static Task<HttpResponseMessage> Call(HttpClient c, string name, object args = null) =>
        c.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new {name, arguments = args ?? new {} } });
    static async Task<JsonElement> Result(HttpClient c, string name, object args = null)
    {
        var rpc = await Json(await Call(c, name, args));
        if (!rpc.TryGetProperty("result", out var r)) throw new Exception(name + " invalid RPC");
        if (r.TryGetProperty("isError", out _)) throw new Exception(name + " failed " + r.GetProperty("content")[0].Str("text"));
        return r.GetProperty("structuredContent");
    }
    static async Task<string> Failure(HttpClient c, string name, object args) =>
        (await Json(await Call(c, name, args))).GetProperty("result").GetProperty("content")[0].Str("text");

    public static async Task Run(RecipeHubContext db, IServiceProvider services, HttpClient owner,
        string id, HttpClient other, string otherId)
    {
        var clock = (FixtureClock)services.GetRequiredService<TimeProvider>();
        var prices = (FixturePrices)services.GetRequiredService<IGroceryOfferService>();
        using var anon = Client(owner);
        var init = await Json(await anon.PostAsJsonAsync("/mcp", new { jsonrpc="2.0", id=1, method="initialize",
            @params = new { protocolVersion = "2025-11-25", capabilities = new {}, clientInfo = new {name="fixture",version="1"} } }));
        Check(init.GetProperty("result").Str("protocolVersion") == "2025-11-25" &&
            (await anon.PostAsJsonAsync("/mcp",new { jsonrpc="2.0", method="notifications/initialized" })).StatusCode == HttpStatusCode.Accepted &&
            (await anon.GetAsync("/mcp")).StatusCode == HttpStatusCode.MethodNotAllowed, "streamable HTTP handshake and POST-only operation");
        anon.DefaultRequestHeaders.Add("Origin","https://untrusted.invalid");
        Check((await Call(anon,"get_pantry")).StatusCode == HttpStatusCode.Forbidden, "untrusted browser origin refused");
        anon.DefaultRequestHeaders.Remove("Origin");
        Check((await anon.PostAsync("/mcp",new StringContent(new string(' ',17000),Encoding.UTF8,"application/json")))
            .StatusCode == HttpStatusCode.RequestEntityTooLarge, "oversize body refused");
        var challenge = await Call(anon, "get_pantry");
        Check(challenge.StatusCode == HttpStatusCode.Unauthorized && challenge.Headers.WwwAuthenticate.ToString().Contains("resource_metadata")
            && (await Json(await anon.GetAsync("/.well-known/oauth-protected-resource/mcp"))).Str("resource") == Resource &&
            (await Json(await anon.GetAsync("/.well-known/oauth-authorization-server"))).Str("issuer") == Issuer,
            "MCP challenge and OAuth discovery");
        var list = await Json(await anon.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 2, method = "tools/list" }));
        Check(list.GetProperty("result").GetProperty("tools").GetArrayLength() == 11, "tool discovery");
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("SHOP_SQL")), "tools.json"),
            JsonSerializer.Serialize(list.GetProperty("result"), new JsonSerializerOptions { WriteIndented = true }));
        using var narrow = Client(owner, (await Connect(owner, "pantry.read", true)).Str("access_token"));
        Check((await Call(narrow,"get_pantry")).IsSuccessStatusCode && (await Call(narrow,"get_week")).StatusCode == HttpStatusCode.Forbidden &&
            (await narrow.GetAsync("/assistant")).StatusCode == HttpStatusCode.Unauthorized &&
            (await Call(owner,"get_pantry")).StatusCode == HttpStatusCode.Unauthorized, "strict scopes and separation of login and assistant tokens");
        var first = await Connect(owner, All);
        using var old = Client(owner, first.Str("access_token"));
        clock.Offset = TimeSpan.FromMinutes(11);
        Check((await Call(old,"get_pantry")).StatusCode == HttpStatusCode.Unauthorized, "access expiration");
        var renewal = Fields();
        renewal["grant_type"] = "refresh_token";
        renewal["refresh_token"] = first.Str("refresh_token");
        var rotated = await Json(await Token(anon, renewal));
        using var revoked = Client(owner, rotated.Str("access_token"));
        Check((await Call(revoked,"get_pantry")).IsSuccessStatusCode && (await Token(anon, renewal)).StatusCode == HttpStatusCode.BadRequest &&
            (await Call(revoked,"get_pantry")).StatusCode == HttpStatusCode.Unauthorized, "refresh rotation and family revocation on reuse");
        clock.Offset = default;
        var tokens = await Connect(owner, All);
        using var assistant = Client(owner, tokens.Str("access_token"));
        Check((await Json(await Call(assistant,"get_pantry",new { userId = otherId }))).GetProperty("error").GetProperty("code").GetInt32() == -32602,
            "extra account arguments rejected");
        using var foreign = Client(other, (await Connect(other, All)).Str("access_token"));
        await Demonstrate(db, owner, id, other, assistant, foreign, prices);
        prices.TimedOut = true;
        using (var probe = services.CreateScope())
        {
            var planning = probe.ServiceProvider.GetRequiredService<RecipeHub.Api.Assistant.AssistantPlanning>();
            var response = JsonSerializer.SerializeToElement(await planning.Search(otherId, ["Rice"]));
            Check(response.GetProperty("Providers")[0].Str("Status") == "timeout" &&
                response.GetProperty("offers").GetArrayLength() == 0 &&
                response.GetProperty("UnmatchedIngredients").GetArrayLength() == 1, "provider deadline leaves prices unknown");
        }
        prices.TimedOut = false;
        Check((await owner.DeleteAsync("/assistant/grant")).IsSuccessStatusCode &&
            (await Call(assistant,"get_pantry")).StatusCode == HttpStatusCode.Unauthorized &&
            (await Token(anon, new(renewal) { ["refresh_token"] = tokens.Str("refresh_token") })).StatusCode == HttpStatusCode.BadRequest,
            "owner revocation blocks both access and renewal");
        var user = await db.Users.SingleAsync(u => u.Id == otherId);
        user.SecurityStamp = Guid.NewGuid().ToString();
        await db.SaveChangesAsync();
        Check((await Call(foreign, "get_groceries")).StatusCode == HttpStatusCode.Unauthorized,
            "SECURITY1 session stamp change invalidates assistant access");
    }

    public static async Task Ranges(RecipeHubContext db, HttpClient owner, string id)
    {
        var targets = new { adults = 1, budget = 460, kcalMin = 1400, kcalMax = 1800, proteinMin = 120, proteinMax = 140,
            distinct = 4, minutes = 30, freezer = true, batch = true, sessions = 3, visits = 2,
            usePantry = true, useCampaigns = true, economy = true, avoid = new[] { "pork","fish" } };
        var place = new { label = "Test", latitude = 55.396, longitude = 10.389, radiusKm = 10,
            preferredChains = new[] { "Netto" }, excludedChains = new[] { "Lidl" }, memberships = Array.Empty<string>() };
        (await owner.PutAsJsonAsync("/assistant/preferences",targets)).EnsureSuccessStatusCode();
        (await owner.PutAsJsonAsync("/grocery/preferences",place)).EnsureSuccessStatusCode();
        using var c = Client(owner,(await Connect(owner,All)).Str("access_token"));
        const string start = "2026-12-29";
        foreach (var end in new[] { "2026-12-28","2027-01-12","2026-12-30T00:00:00Z","2026-02-29","invalid" })
            Check((await Json(await Call(c,"get_week",new {start,end}))).GetProperty("error").GetProperty("code").GetInt32() == -32602,
                "invalid end " + end);
        var six = new { start, end = "2027-01-03", operationId = Guid.NewGuid() };
        var draft = await Result(c,"prepare_week",six);
        var report = draft.GetProperty("report");
        var op = new { six.operationId };
        Check(draft.GetProperty("days").GetArrayLength() == 6 && draft.Str("end") == six.end &&
            report.GetProperty("effectiveBudget").GetDecimal() == 394.29m && report.Str("budgetSource") == "proportional" &&
            (await Result(c,"preview_week",op)).Str("version") == draft.Str("version") &&
            draft.Str("reviewUrl").EndsWith("/assistant?draft=" + six.operationId) &&
            (await Result(c,"get_week",new {start})).Str("end") == "2027-01-04", "six-day review, 460 × 6/7 and default duration");
        var route = "/assistant/draft/" + six.operationId + "/save";
        var consent = new { approve = true, version = draft.Str("version") };
        var saves = await Task.WhenAll(owner.PostAsJsonAsync(route,consent),owner.PostAsJsonAsync(route,consent));
        var receipt = await Result(c,"get_receipt",op);
        Check(saves.All(s => s.IsSuccessStatusCode) && receipt.GetProperty("saved").GetBoolean() &&
            (await Result(c,"get_week",new {start,six.end})).GetProperty("entries").GetArrayLength() == 24 &&
            await db.WeeklyMeals.CountAsync(x => x.OwnerId == id) == 24 &&
            await db.Recipes.CountAsync(x => x.Creator.Id == id) == 0, "atomic owner save, receipt replay, 24 private meals");
        var day = await Result(c,"prepare_week",new { start, end=start, operationId=Guid.NewGuid(), budget=550 });
        Check(day.GetProperty("days").GetArrayLength() == 1 &&
            day.GetProperty("report").GetProperty("effectiveBudget").GetInt32() == 550 &&
            day.GetProperty("replace").GetBoolean() && day.GetProperty("changes").GetProperty("previous").GetArrayLength() == 4,
            "single day, explicit override above weekly budget and overlap");
        var fortnight = await Result(c,"prepare_week",new {start,end="2027-01-11",operationId=Guid.NewGuid()});
        Check(fortnight.GetProperty("days").GetArrayLength() == 14 &&
            fortnight.GetProperty("report").GetProperty("effectiveBudget").GetInt32() == 920,
            "fourteen inclusive days across calendar weeks and year");
        var output = Path.GetDirectoryName(Environment.GetEnvironmentVariable("SHOP_SQL"));
        await File.WriteAllTextAsync(Path.Combine(output,"ranges.json"),JsonSerializer.Serialize(new[]{ draft,day,fortnight }));
    }

    static async Task Demonstrate(RecipeHubContext db, HttpClient owner, string id, HttpClient other,
        HttpClient assistant, HttpClient foreign, FixturePrices prices)
    {
        const string week = "2027-01-04";
        var targets = new { adults = 1, budget = 460, kcalMin = 1800, kcalMax = 2000, proteinMin = 120, proteinMax = 140,
            distinct = 4, minutes = 30, freezer = true, batch = true, sessions = 3, visits = 2,
            usePantry = true, useCampaigns = true, economy = true, avoid = new[] { "pork","fish" } };
        var place = new { label = "Private address", latitude = 55.396, longitude = 10.389, radiusKm = 10,
            preferredChains = new[] { "Netto" }, excludedChains = new[] { "Lidl" }, memberships = Array.Empty<string>() };
        foreach (var client in new[] { owner, other })
        {
            (await client.PutAsJsonAsync("/assistant/preferences", targets)).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync("/grocery/preferences", place)).EnsureSuccessStatusCode();
        }
        var recipe = new Recipe { Creator = await db.Users.SingleAsync(u => u.Id == id), Title = "Lentil bowls",
            Portions = "4", PreparationMinutes = 4, CookingMinutes = 15, CanBeFrozen = true,
            Calories = 600, ProteinGrams = 42, Instructions = "Simmer the lentils. Serve in bowls." };
        db.Add(new RecipeIngredient { Ingredient = new Ingredient { Name = "Dry lentils" }, Recipe = recipe, Amount = 680, AmountType = "Gram" });
        var previous = new PlannedRecipe { Recipe = recipe, PlannedDate = new DateTime(2026,12,30), UserId = id,
            Servings = 2, MealSlot = "Lunch" };
        db.Add(previous);
        await db.SaveChangesAsync();
        var stock = new { userId = id, items = new[] { new { id = Guid.NewGuid(), name = "Dry lentils", amount = 1, amountType = "kg" } } };
        using var fill = new HttpRequestMessage(HttpMethod.Post, "/account/updatepantry") { Content = JsonContent.Create(stock) };
        fill.Headers.IfMatch.Add((await owner.GetAsync("/account/getpantry?userId=" + id)).Headers.ETag);
        (await owner.SendAsync(fill)).EnsureSuccessStatusCode();

        async Task<HttpResponseMessage> Add(string product, EntityTagHeaderValue version)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/grocery/list/changes") {
                Content = JsonContent.Create(new { operationId = Guid.NewGuid(), kind = "add",
                    items = new[] { new { itemId = Guid.NewGuid(), name = product, amount = 1, amountType = "Piece" } } })
            };
            req.Headers.IfMatch.Add(version);
            return await owner.SendAsync(req);
        }
        async Task<EntityTagHeaderValue> Version() => (await owner.GetAsync("/grocery/list")).Headers.ETag;
        (await Add("Manual", await Version())).EnsureSuccessStatusCode();
        var baseline = await Version();
        var prefs = await Result(assistant, "get_preferences");
        var item = new { recipeId = recipe.Id };
        Check(!prefs.ToString().Contains("55.396") && !prefs.ToString().Contains(place.label) &&
            (await Result(assistant,"get_pantry")).GetProperty("items").GetArrayLength() == 1 &&
            (await Result(assistant,"list_recipes")).GetProperty("recipes").GetArrayLength() == 1 &&
            (await Result(assistant,"get_recipe",item)).Str("portions") == "4" &&
            (await Failure(foreign, "get_recipe",item)) == "not_found" &&
            (await Result(foreign,"get_pantry")).GetProperty("items").GetArrayLength() == 0 &&
            (await Result(assistant,"get_week",new { start = week })).GetProperty("entries").GetArrayLength() == 0 &&
            (await Result(assistant,"get_groceries")).GetProperty("items").GetArrayLength() == 1,
            "preferences redacted, recipe details, scoped pantry, existing week and list");
        var operation = new { operationId = Guid.NewGuid() };
        var args = new { operation.operationId, start = week, budget = 460, language = "en" };
        var draft = await Result(assistant, "prepare_week", args);
        var report = draft.GetProperty("report");
        var days = draft.GetProperty("days").EnumerateArray().ToArray();
        var dishes = days.SelectMany(d => d.EnumerateArray()).ToArray();
        Check(days.Length == 7 && dishes.Length == 28 && dishes.Select(x => x.Str("title")).Distinct().Count() >= 6 &&
            report.GetProperty("schedule").GetArrayLength() == 3 && report.GetProperty("meetsTargets").GetBoolean() &&
            report.GetProperty("checkout").GetDecimal() < 460 && report.GetProperty("remainingBudget").GetDecimal() ==
            460 - report.GetProperty("checkout").GetDecimal(), "seven varied days, three sessions, complete checkout under budget");
        var batches = report.GetProperty("schedule").EnumerateArray().SelectMany(s =>
            s.GetProperty("cook").EnumerateArray()).ToArray();
        Check(dishes.Where(d => d.GetProperty("batch").GetBoolean()).GroupBy(d => d.Str("title")).All(group =>
            group.Count() == batches.Where(b => b.Str("title") == group.Key).Sum(b => b.GetProperty("servings").GetInt32())),
            "batch schedule accounts for all freezer servings");
        var lentils = dishes.Where(x => x.Str("title") == recipe.Title).ToArray();
        Check(lentils.Length > 0 && lentils.All(x => x.GetProperty("items")[0].GetProperty("amount").GetDecimal() == 170) &&
            report.GetProperty("pantryUsed")[0].GetProperty("amount").GetDecimal() == 170 * lentils.Length &&
            !draft.GetProperty("changes").GetProperty("needs").ToString().Contains("Dry lentils"), "pantry recipe, four-serving scaling and stock deduction");
        foreach (var (d,i) in days.Select((d,i)=>(d,i))) {
            var totals = report.GetProperty("dailyPerAdult")[i];
            var kcal = totals.GetProperty("kcal").GetDecimal();
            var protein = totals.GetProperty("protein").GetDecimal();
            if (kcal is < 1800 or > 2000 || protein is < 120 or > 140 ||
                Math.Abs(d.EnumerateArray().Sum(x => x.GetProperty("kcal").GetDecimal()) - kcal) > .5m ||
                Math.Abs(d.EnumerateArray().Sum(x => x.GetProperty("protein").GetDecimal()) - protein) > .051m)
                throw new Exception("Daily per-serving total mismatch");
        }
        Check((await Result(assistant,"prepare_week",args)).Str("version") == draft.Str("version") && prices.Calls == 1 &&
            (await Result(assistant,"preview_week",operation)).Str("version") == draft.Str("version") &&
            await Failure(assistant,"save_week",operation) == "owner_approval_required" &&
            await Failure(foreign,"preview_week",operation) == "not_found" &&
            (await Version()).Equals(baseline), "nutrition sums, cached repeat, cross-account isolation and no unapproved writes");
        var route = "/assistant/draft/" + operation.operationId;
        var approval = new { version = draft.Str("version"), approve = true };
        Check((await other.PostAsJsonAsync(route, approval)).StatusCode == HttpStatusCode.NotFound &&
            (await owner.PostAsJsonAsync(route, approval with { version = "stale" })).StatusCode == HttpStatusCode.PreconditionFailed &&
            (await owner.PostAsJsonAsync(route, approval)).IsSuccessStatusCode, "owner approves exact preview");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE WeeklyMeals ADD CONSTRAINT FailAssistant CHECK (PlannedDate NOT BETWEEN '2027-01-04' AND '2027-01-10' OR JSON_EXTRACT(Document, '$.Adults') <> 1)");
        Check((await Call(assistant,"save_week",operation)).StatusCode == HttpStatusCode.InternalServerError &&
            (await Version()).Equals(baseline) && await Failure(assistant,"get_receipt",operation) == "not_found",
            "interruption rolls back list and receipt");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE WeeklyMeals DROP CHECK FailAssistant");
        var saved = await Task.WhenAll(Result(assistant, "save_week", operation), Result(assistant,"save_week", operation));
        var recovered = await Result(assistant,"get_receipt",operation);
        var groceries = await Result(assistant,"get_groceries");
        Check(saved.All(s => s.GetProperty("version").GetInt32() == 2) && recovered.GetProperty("version").GetInt32() == 2 &&
            await Failure(foreign,"get_receipt",operation) == "not_found" &&
            (await Result(assistant,"get_week",new { start = week })).GetProperty("entries").GetArrayLength() == 28 &&
            groceries.GetProperty("items").GetArrayLength() == draft.GetProperty("changes").GetProperty("needs").GetArrayLength()+1 &&
            groceries.ToString().Contains("Manual") && await db.PlannedRecipes.AsNoTracking().AnyAsync(x => x.Id == previous.Id && x.Servings == 2),
            "concurrent retry, recovered receipt, synchronized list, manual item and unrelated week preserved");
        var replacement = args with { operationId = Guid.NewGuid(), language = "da" };
        var revision = await Result(assistant,"prepare_week",replacement);
        var review = "/assistant/draft/" + replacement.operationId;
        var consent = new { approve = true, version = revision.Str("version"), replace = false };
        Check(revision.GetProperty("changes").GetProperty("previous").GetArrayLength() == 28 &&
            revision.GetProperty("report").Str("preparation").Contains("Frys") &&
            (await owner.PostAsJsonAsync(review, consent)).StatusCode == HttpStatusCode.Conflict &&
            (await owner.PostAsJsonAsync(review, consent with { replace = true })).IsSuccessStatusCode,
            "Danish replacement preview and separate opt-in");
        Check((await Add("Offline",baseline)).StatusCode == HttpStatusCode.PreconditionFailed &&
            (await Add("Rebased",await Version())).IsSuccessStatusCode &&
            await Failure(assistant,"save_week",new { replacement.operationId }) == "review_changed",
            "stale offline edit rejected, rebase invalidates assistant approval");
        Check((await Call(assistant,"search_offers",new { ingredients = new[]{"Rice"} })).StatusCode == HttpStatusCode.TooManyRequests,
            "account pricing rate limit");
        Check((await Result(foreign,"search_offers",new { ingredients = new[]{"Rice"} })).GetProperty("offers").GetArrayLength() == 1,
            "bounded saved-location offer search");
        prices.Exhausted = true;
        var unavailable = await Result(foreign, "prepare_week", args);
        var partial = unavailable.GetProperty("report");
        Check(partial.GetProperty("checkout").ValueKind == JsonValueKind.Null &&
            partial.GetProperty("remainingBudget").ValueKind == JsonValueKind.Null &&
            partial.GetProperty("missing").GetArrayLength() > 0 && !partial.GetProperty("meetsTargets").GetBoolean(),
            "quota exhausted, price gaps and budget unknown");
        prices.Exhausted = false;
        (await other.PutAsJsonAsync("/assistant/preferences", targets with { adults = 2 })).EnsureSuccessStatusCode();
        Check((await other.PostAsJsonAsync(route,new { version = unavailable.Str("version"), approve = true }))
            .StatusCode == HttpStatusCode.PreconditionFailed, "changed planning preferences require a fresh proposal");
        var output = Path.GetDirectoryName(Environment.GetEnvironmentVariable("SHOP_SQL"));
        await File.WriteAllTextAsync(Path.Combine(output, "demo.json"),JsonSerializer.Serialize(new {
            days, report, needs = draft.GetProperty("changes").GetProperty("needs"), groceries, recovered, partial
        },new JsonSerializerOptions { WriteIndented = true }));
    }
}
