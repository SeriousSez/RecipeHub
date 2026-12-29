using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Controllers;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Infrastructure;
using System.Net.Http.Headers;
using System.Text.Json;

internal static class CollectionChecks
{
    internal static async Task Run(WebApplication app, RecipeHubContext db, UserManager<User> users, bool serve, bool studio)
    {
        // This runs only after the parent fixture verifies an empty loopback MySQL database.
        await db.Database.MigrateAsync();
        RecipeHub.Program.CheckDatabase(app);
        app.Urls.Add("http://127.0.0.1:55893");
        await app.StartAsync();
        static void Check(bool success, string label)
        {
            if (!success) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }
        static HttpClient Client() => new() { BaseAddress = new Uri("http://127.0.0.1:55893") };
        static async Task<JsonElement> Json(HttpResponseMessage res)
        {
            if (!res.IsSuccessStatusCode) throw new Exception($"{res.RequestMessage.RequestUri.AbsolutePath} {res.StatusCode}");
            return await res.Content.ReadFromJsonAsync<JsonElement>();
        }
        static async Task<bool> Status(Task<HttpResponseMessage> request, int code) => (int)(await request).StatusCode == code;
        async Task<(User, HttpClient)> Cook(string name, string first, string last)
        {
            var user = new User { UserName = name, Firstname = first, Lastname = last, Email = name + "@example.invalid", EmailConfirmed = true };
            if (!(await users.CreateAsync(user, "Testpass1")).Succeeded) throw new Exception("Test login setup");
            db.UserSettings.Add(new UserSettings { Identity = user, PantryItems = "[]", Theme = "Light", RecipesTheme = "Pretty", MyRecipesTheme = "Pretty" });
            await db.SaveChangesAsync();
            var client = Client();
            var response = await Json(await client.PostAsJsonAsync("/auth/login", new { identity = user.Email, password = "Testpass1" }));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("authToken").GetString());
            return (user, client);
        }
        var (anna, a) = await Cook("anna", "Anna", "Lind");
        var (kai, b) = await Cook("kai", "Kai", "Holm");
        using var guest = Client();
        static string Photo(string prefix)
        {
            var folder = ".build/photos";
            var file = Directory.Exists(folder) ? Directory.GetFiles(folder, prefix + "-*.jpg").SingleOrDefault() : null;
            return Convert.ToBase64String(File.ReadAllBytes(file ?? "RecipeHub/src/assets/images/food-cluster.jpg"));
        }
        Recipe Dish(string title, User creator, string photo)
        {
            var recipe = new Recipe { Creator = creator, Title = title, Portions = "4", Calories = 350, ProteinGrams = 18,
                Image = new Image { Url = "data:image/jpeg;base64," + Photo(photo) },
                Instructions = "Prepare four servings.", Language = "English" };
            db.Add(new RecipeIngredient { Ingredient = new Ingredient { Name = "Tomatoes" }, Recipe = recipe, Amount = 500, AmountType = "Gram" });
            return recipe;
        }
        var pasta = Dish("Basil pesto farfalle", anna, "1473093295043");
        var soup = Dish("Roast squash soup", kai, "1476718406336");
        var salad = Dish("Crunchy garden salad", anna, "1540189549336");
        var eggs = Dish("Soft eggs on rye", kai, "1482049016688");
        var pizza = Dish("Rosemary pizza", anna, "1513104890138");
        var toast = Dish("Sourdough with garlic butter", kai, "1476224203421");
        pasta.Categories.Add("Pasta");
        salad.Categories.Add("Salads");
        pizza.Categories.Add("Baking");
        var gone = Dish("Withdrawn dish", kai, "1473093295043");
        await db.SaveChangesAsync();
        db.RecipeTranslations.Add(new RecipeTranslation { RecipeId = soup.Id, Language = "Danish", SourceLastUpdated = soup.LastUpdated,
            PayloadJson = JsonSerializer.Serialize(new { soup.Id, Language = "Danish", Title = "Bagt græskarsuppe" }) });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        const string api = "/collections";
        const string list = "/collections/public/anna";
        const string link = list + "/at-my-table";
        var edit = new CollectionEdit("At my table", "at-my-table", "Recipes to pass around, from a quick bowl of pasta to a long Sunday lunch.",
            "Set a few plates in the middle of the table and let everyone help themselves.", "public",
            new[] { pasta.Id, soup.Id, gone.Id }, Cover: Photo("1490645935967"));
        Check(await Status(guest.GetAsync(api), 401) && await Status(guest.PostAsJsonAsync(api, edit), 401), "owner endpoints require a session");
        var created = await Json(await a.PostAsJsonAsync(api, edit));
        var id = created.GetProperty("id").GetGuid();
        var version = created.GetProperty("version").GetGuid();
        var path = api + "/" + id;
        edit = edit with { Cover = null };
        Check(await Status(a.PostAsJsonAsync(api, edit with { Slug = "AT-MY-TABLE" }), 409)
            && await Status(a.PostAsJsonAsync(api, edit with { Slug = "bad/url" }), 400)
            && await Status(a.PostAsJsonAsync(api, edit with { Title = "<script>" }), 400)
            && await Status(a.PostAsJsonAsync(api, edit with { RecipeIds = new[] { pasta.Id, pasta.Id } }), 400),
            "normalized slug collision, invalid path, markup and duplicate entries rejected");
        Check(await Status(b.GetAsync(path), 404) && await Status(b.PutAsJsonAsync(path, edit with { Version = version }), 404)
            && await Status(b.DeleteAsync(path + "?version=" + version), 404)
            && await Status(b.PutAsJsonAsync(path + "/recipes/" + eggs.Id, new {}), 404)
            && await Status(b.PutAsJsonAsync(api + "/featured", new[] { id }), 400), "foreign read, write, append, delete and feature denied");
        var badImage = edit with { Slug = "bad-image", Cover = Convert.ToBase64String("<svg onload='x'/>"u8.ToArray()) };
        Check(await Status(a.PostAsJsonAsync(api, badImage), 400)
            && await Status(a.PostAsJsonAsync(api, badImage with { Cover = "/9j/AAAA" }), 400)
            && await Status(a.PostAsJsonAsync(api, badImage with { Cover = new string('A', 4194312) }), 400),
            "non-photo, truncated JPEG and oversized uploads refused");
        app.Configuration["Collections:PerOwner"] = "1";
        Check(await Status(a.PostAsJsonAsync(api, edit with { Slug = "extra" }), 400), "configurable owner quota enforced");
        app.Configuration["Collections:PerOwner"] = "250";
        app.Configuration["Collections:RecipesPerCollection"] = "2";
        Check(await Status(a.PutAsJsonAsync(path + "/recipes/" + eggs.Id, new {}), 400)
            && await Status(a.PostAsJsonAsync(api, edit with { Slug = "large" }), 400), "recipe quota covers creation and append");
        app.Configuration["Collections:RecipesPerCollection"] = "500";
        var image = await guest.GetAsync(link + "/cover");
        Check(image.IsSuccessStatusCode && image.Content.Headers.ContentType.MediaType == "image/jpeg" &&
            image.Headers.CacheControl.NoStore, "public cover decoded and re-encoded with no-store");
        var first = await Json(await guest.GetAsync(link));
        static JsonElement Cards(JsonElement page) => page.GetProperty("blocks")[0].GetProperty("recipes");
        Check(Cards(first)[1].GetProperty("creator").GetString() == kai.UserName &&
            !first.TryGetProperty("cover", out _) && !first.ToString().Contains("email", StringComparison.OrdinalIgnoreCase) &&
            !first.ToString().Contains("pantry", StringComparison.OrdinalIgnoreCase) &&
            !first.ToString().Contains("grocery", StringComparison.OrdinalIgnoreCase), "anonymous projection is minimal and attributes original creator");
        Check(Cards(await Json(await guest.GetAsync(link + "?language=Danish")))[1].GetProperty("title").GetString() == "Bagt græskarsuppe",
            "stored Danish title without changing author");
        var other = await Json(await b.PostAsJsonAsync(api, edit with { Visibility = "private" }));
        var privatePath = api + "/" + other.GetProperty("id");
        Check(await Status(guest.GetAsync(api + "/public/kai/at-my-table"), 404) && await Status(a.GetAsync(privatePath), 404)
            && await db.Recipes.CountAsync() == 7, "owner-scoped slugs and private multi-membership without copies");
        Check(await Status(a.PutAsJsonAsync(path + "/recipes/" + eggs.Id, new {}), 204)
            && await Status(a.PutAsJsonAsync(path + "/recipes/" + eggs.Id, new {}), 204)
            && Cards(await Json(await a.GetAsync(path))).GetArrayLength() == 4 &&
            await Status(a.PutAsJsonAsync(path, edit with { Version = version }), 409), "idempotent save and stale editor protection");
        var detail = "/recipe/getbyid/" + gone.Id;
        Check(await Status(guest.GetAsync(detail), 200) &&
            (await guest.GetStringAsync("/recipe/getall")).Contains("Withdrawn dish") &&
            (await guest.GetStringAsync("/recipe/getallwithingredients")).Contains("Withdrawn dish"), "published recipe caches primed");
        db.PrivateRecipes.Add(new PrivateRecipe { RecipeId = gone.Id });
        await db.SaveChangesAsync();
        Check(Cards(await Json(await guest.GetAsync(link))).GetArrayLength() == 3 &&
            (await Json(await guest.GetAsync(list)))[0].GetProperty("recipeCount").GetInt32() == 3 &&
            await Status(guest.GetAsync("/recipe/image/" + gone.Id), 404) &&
            await Status(a.PutAsJsonAsync(path + "/recipes/" + gone.Id, new {}), 404) &&
            !Cards(await Json(await b.GetAsync(privatePath))).ToString().Contains("Withdrawn"), "privacy change removes card, photo and count across owners");
        Check(await Status(guest.GetAsync(detail), 404) &&
            !(await guest.GetStringAsync("/recipe/getall")).Contains("Withdrawn dish") &&
            !(await guest.GetStringAsync("/recipe/getallwithingredients")).Contains("Withdrawn dish") &&
            !(await a.GetStringAsync(path + "/recipe-ids")).Contains(gone.Id.ToString()) &&
            await Status(b.GetAsync(path + "/recipe-ids"), 404), "withdrawal hides cached detail, catalogue, selector and planner membership");
        db.PrivateRecipes.Remove(await db.PrivateRecipes.SingleAsync());
        await db.SaveChangesAsync();
        Check(Cards(await Json(await guest.GetAsync(link))).GetArrayLength() == 4, "restoring publication restores membership");
        var remaining = await Json(await b.PostAsJsonAsync("/recipe/delete", new[] { gone.Id }));
        Check(remaining.EnumerateArray().All(r => r.GetProperty("id").GetGuid() != gone.Id)
            && remaining.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == pasta.Id)
                .GetProperty("creatorPublic").GetBoolean(), "deletion returns current author links on remaining recipes");
        Check(!await db.CollectionRecipes.AnyAsync(e => e.RecipeId == gone.Id) &&
            Cards(await Json(await guest.GetAsync(link))).GetArrayLength() == 3, "recipe deletion cascades links only");
        Check(await Status(b.DeleteAsync(privatePath + "?version=" + other.GetProperty("version")), 204)
            && await db.Recipes.CountAsync() == 6, "collection deletion keeps all source recipes");
        edit = edit with { RecipeIds = new[] { soup.Id, pasta.Id, salad.Id, pizza.Id, toast.Id, eggs.Id } };
        async Task Update(string visibility)
        {
            var current = (await Json(await a.GetAsync(path))).GetProperty("collection").GetProperty("version").GetGuid();
            await Json(await a.PutAsJsonAsync(path, edit with { Version = current, Visibility = visibility }));
        }
        await Update("unlisted");
        Check((await Json(await guest.GetAsync(list))).GetArrayLength() == 0 &&
            Cards(await Json(await guest.GetAsync(link)))[0].GetProperty("id").GetGuid() == soup.Id &&
            await Status(a.PutAsJsonAsync(api + "/featured", new[] { id }), 400), "unlisted only by link, recipe order retained");
        await Update("private");
        Check(await Status(guest.GetAsync(link), 404) && await Status(guest.GetAsync(link + "/cover"), 404)
            && await Status(b.GetAsync(link), 404) && await Status(a.GetAsync(path), 200), "private book and cover inaccessible by previous URL");
        await Update("public");
        Check((await Json(await a.GetAsync(path + "/recipe-ids"))).EnumerateArray().Select(e => e.GetGuid()).SequenceEqual(edit.RecipeIds),
            "owner planner source returns ordered live IDs only");
        var png = Convert.ToBase64String(File.ReadAllBytes("RecipeHub/src/assets/images/food.png"));
        var imageTest = await Json(await a.PostAsJsonAsync(api, edit with { Slug = "png", Cover = png, RecipeIds = Array.Empty<Guid>() }));
        var imageId = imageTest.GetProperty("id").GetGuid();
        Check((await guest.GetAsync(list + "/png/cover")).Content.Headers.ContentType.MediaType == "image/jpeg"
            && Cards(await Json(await guest.GetAsync(list + "/png"))).GetArrayLength() == 0, "valid PNG normalized and empty page returned");
        var cleared = await Json(await a.PutAsJsonAsync(api + "/" + imageId, edit with {
            Slug = "png", RemoveCover = true, Version = imageTest.GetProperty("version").GetGuid() }));
        Check(await Status(guest.GetAsync(list + "/png/cover"), 404) &&
            await Status(a.DeleteAsync(api + "/" + imageId + "?version=" + cleared.GetProperty("version")), 204),
            "removing a cover revokes its previous URL");
        var second = await Json(await a.PostAsJsonAsync(api, edit with {
            Title = "Slow Sundays", Slug = "slow-sundays", Description = "Late breakfasts and a second cup of coffee.",
            Introduction = "", RecipeIds = new[] { eggs.Id, toast.Id }, Cover = Photo("1482049016688") }));
        var secondId = second.GetProperty("id").GetGuid();
        await Json(await a.PostAsJsonAsync(api, edit with {
            Title = "The garden bowl", Slug = "garden-bowl", Description = "Something fresh and green for every season.",
            Introduction = "", RecipeIds = new[] { salad.Id, pasta.Id, soup.Id }, Cover = Photo("1540189549336") }));
        var profile = new { userId = anna.Id, bio = "Home cook in Copenhagen. I collect the recipes my friends ask for on the way out.",
            profileTheme = "Citrus", featuredRecipeIds = new[] { salad.Id, pasta.Id, pizza.Id } };
        async Task Profile(bool isPublic) => await Json(await a.PutAsJsonAsync("/account/public-profile",
            new { profile.userId, profile.bio, profile.profileTheme, profile.featuredRecipeIds, isPublic }));
        async Task<bool> Credits(bool visible)
        {
            var detail = await Json(await guest.GetAsync("/recipe/getbyid/" + pasta.Id));
            var translated = await Json(await guest.GetAsync("/recipe/getbyid/" + pasta.Id + "/translation?language=Danish"));
            var page = await Json(await guest.GetAsync("/recipe/paged"));
            var results = await Json(await b.GetAsync(api + "/recipes?scope=others"));
            var selector = await Json(await guest.GetAsync("/recipe/getallwithingredients"));
            JsonElement Pasta(JsonElement cards) => cards.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == pasta.Id);
            return new[] { detail, translated, Pasta(page.GetProperty("items")), Pasta(results), Pasta(selector) }
                .All(r => r.GetProperty("creator").GetString() == "anna" && r.GetProperty("creatorPublic").GetBoolean() == visible);
        }
        Check(await Credits(true), "default public attribution before profile setup");
        await Profile(false);
        var saved = await Json(await a.PutAsJsonAsync("/account/public-profile", new {
            profile.userId, profile.bio, profile.profileTheme, firstName = "Annie", isPublic = true,
            preserveVisibility = true, preserveFeaturedRecipes = true
        }));
        Check(!saved.GetProperty("isPublic").GetBoolean() && saved.GetProperty("featuredRecipes").GetArrayLength() == 3,
            "a stale Studio form preserves current visibility and featured recipes");
        var settings = await Json(await a.PostAsJsonAsync("/account/update", new {
            oldUsername = anna.UserName, username = anna.UserName, email = anna.Email,
            firstName = anna.Firstname, lastName = anna.Lastname, preserveProfileName = true
        }));
        Check(settings.GetProperty("firstName").GetString() == "Annie", "account settings cannot overwrite a newer Studio name");
        await Json(await a.PutAsJsonAsync("/account/public-profile", new {
            profile.userId, profile.bio, profile.profileTheme, firstName = anna.Firstname,
            preserveVisibility = true, preserveFeaturedRecipes = true
        }));
        Check(await Credits(false), "hot detail, translation, catalogue, picker and foreign collection results lose private links");
        Check(await Status(guest.GetAsync("/account/public/anna"), 404) && await Status(guest.GetAsync(list), 404)
            && await Status(guest.GetAsync(list + "/garden-bowl"), 404)
            && await Status(guest.GetAsync(list + "/garden-bowl/cover"), 404)
            && await Status(guest.GetAsync("/sites/head?username=anna&collections=true&slug=garden-bowl"),404)
            && await Status(a.GetAsync("/account/public-profile"), 200), "hidden profile suppresses directory, direct links, metadata and covers");
        await Profile(true);
        Check(await Credits(true) && Cards(await Json(await guest.GetAsync(link)))[1].GetProperty("creatorPublic").GetBoolean(),
            "public and cross-owner links restored on next read");
        Check(await Status(a.PutAsJsonAsync(api + "/featured", new[] { secondId, id }), 204) &&
            (await Json(await guest.GetAsync(list)))[0].GetProperty("id").GetGuid() == secondId &&
            await Status(a.PutAsJsonAsync(api + "/featured", new[] { id, secondId }), 204) &&
            (await Json(await guest.GetAsync(list)))[0].GetProperty("id").GetGuid() == id, "public features selected and reordered");
        var legacy = await Json(await guest.GetAsync("/account/public/anna"));
        Check(legacy.GetProperty("featuredRecipes").GetArrayLength() == 3 && legacy.GetProperty("bio").GetString() == profile.bio &&
            legacy.GetProperty("profileTheme").GetString() == "Citrus", "legacy profile fields preserved");
        Check((await Json(await a.GetAsync(api + "/recipes?scope=others&search=Kai"))).GetArrayLength() == 3,
            "creator search and ownership filter");
        var planned = await Json(await a.PostAsJsonAsync("/foodplan", new { recipeId = soup.Id, plannedDate = DateTime.Today, mealSlot = "Lunch", servings = 3 }));
        Check(planned.GetProperty("servings").GetInt32() == 3 && planned.GetProperty("recipeId").GetGuid() == soup.Id &&
            await db.Recipes.AnyAsync(r => r.Id == soup.Id && r.Creator.Id == kai.Id && r.Calories == 350 && r.Portions == "4"),
            "planner retains creator, original yield, nutrition and requested servings");
        if (studio)
        {
            await ProfileChecks.Run(db, a, b, guest, Photo("1490645935967"), id, soup.Id, Profile, Update);
            await a.PutAsJsonAsync(api + "/featured", new[] { id, secondId });
            foreach (var (handle, given, last) in new[] { ("liva", "Liva", "Dahl"), ("theo", "Theo", "North"), ("ines", "Inés", "Vidal") })
            {
                var (_, client) = await Cook(handle, given, last);
                await Json(await client.PostAsJsonAsync(api, edit with { Title = "Sunday supper", Cover = Photo("1513104890138") }));
                await Json(await client.PostAsJsonAsync(api, edit with { Title = "Market days", Slug = "market-days", Cover = Photo("1540189549336") }));
            }
        }
        if (serve)
        {
            Console.WriteLine("READY for collection browser checks");
            var stop = Path.Combine(AppContext.BaseDirectory, "stop.fixture");
            while (!File.Exists(stop) && !app.Lifetime.ApplicationStopping.IsCancellationRequested)
            {
                var withdraw = Path.Combine(AppContext.BaseDirectory, "withdraw.fixture");
                if (studio && File.Exists(withdraw) && !await db.PrivateRecipes.AnyAsync())
                {
                    db.PrivateRecipes.Add(new PrivateRecipe { RecipeId = soup.Id });
                    await db.SaveChangesAsync();
                    File.Delete(withdraw);
                }
                await Task.Delay(500);
            }
        }
        await app.StopAsync();
    }
}
