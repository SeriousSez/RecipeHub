using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Controllers;
using RecipeHub.Api.Services;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using System.Text.Json;

internal static class ProfileChecks
{
    internal static async Task Run(RecipeHubContext db, HttpClient a, HttpClient b, HttpClient guest,
        string photo, Guid book, Guid soup, Func<bool, Task> profile, Func<string, Task> update)
    {
        static void Check(bool success, string label)
        {
            if (!success) throw new Exception(label);
            Console.WriteLine("PASS Studio " + label);
        }
        static async Task<JsonElement> Json(HttpResponseMessage res)
        {
            if (!res.IsSuccessStatusCode) throw new Exception($"{res.RequestMessage.RequestUri.AbsolutePath} {res.StatusCode}");
            return await res.Content.ReadFromJsonAsync<JsonElement>();
        }
        static async Task<bool> Is(Task<HttpResponseMessage> task, int status) => (int)(await task).StatusCode == status;
        const string draft = "/sites/draft", publish = "/sites/publish", preview = "/sites/preview",
            page = "/sites/public/anna", photos = "/sites/photos";
        var legacy = await guest.GetStringAsync("/account/public/anna");
        Check(await Is(guest.GetAsync(draft), 401) && await Is(guest.PostAsJsonAsync(preview, new {}), 401) &&
            await Is(guest.PostAsJsonAsync(publish, new {}), 401) && await Is(guest.GetAsync(page), 204),
            "legacy routing and bearer-only draft, preview and publication");
        var initial = await Json(await a.GetAsync(draft));
        var doc = initial.GetProperty("document").Deserialize<SiteDocument>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check(doc.Valid() && doc.Blocks[1].RecipeIds.Length == 3 && doc.Blocks[2].BookIds.First() == book &&
            doc.Blocks[3].Body.Contains("Copenhagen") && doc.Style.Background == "#fff9ec", "legacy highlights, order, theme and biography");
        var hero = doc.Blocks[0];
        var edit = new StudioEdit(Guid.Empty, doc);
        async Task<bool> Reject(SiteDocument d) => await Is(a.PutAsJsonAsync(draft, edit with { Document = d }), 400);
        Check(await Reject(doc with { SchemaVersion = 2 }) && await Reject(doc with { Blocks = new[] {hero, hero} }) &&
            await Reject(doc with { Blocks = new[] {hero with { Kind = "html" }} }) &&
            await Reject(doc with { Blocks = new[] {hero with { Layout = "random" }} }) &&
            await Reject(doc with { Blocks = Enumerable.Range(0,33).Select(_ => hero with { Id = Guid.NewGuid() }).ToArray() }) &&
            await Reject(doc with { Blocks = new[] {hero with { Columns = 99 }} }),
            "version, block kind, duplicate IDs, layouts and limits");
        Check(await Reject(doc with { Title = "<img onerror=alert()>" }) &&
            await Reject(doc with { Style = doc.Style with { Accent = "url(https://example.invalid)" } }) &&
            await Reject(doc with { Blocks = new[] { hero with { Links = new[] { new SiteLink("x","javascript:alert(1)") } } } }) &&
            await Is(a.PostAsJsonAsync(preview, new { doc.Title, doc.SchemaVersion, doc.Style, doc.Blocks, css = "style" }), 400),
            "markup, unknown fields, script links and style injection denied");
        Check(await Is(a.PostAsJsonAsync(photos, new StudioImage("bm90IGFuIGltYWdl")), 400), "invalid image denied");
        var photoId = (await Json(await a.PostAsJsonAsync(photos, new StudioImage(photo)))).GetProperty("id").GetGuid();
        var publicPhoto = page + "/photos/" + photoId;
        Check(await Is(guest.GetAsync(publicPhoto),404) && await Is(b.GetAsync(photos + "/" + photoId),404) &&
            await Is(a.GetAsync(photos + "/" + photoId),200), "normalized image kept private");
        var hiddenPhoto = new SiteBlock(Guid.NewGuid(), "image", PhotoId:photoId, Hidden:true);
        var block = new SiteBlock(Guid.NewGuid(), "featured", Layout: "left", RecipeIds: new[] { soup });
        doc = doc with { Title = "First edition", Blocks = new[] {
            hero with { PhotoId = photoId, Links = new[] { new SiteLink("Bio", "#about") } }, block,
            doc.Blocks[2], doc.Blocks[1] with { Source = "collection", BookIds = new[] { book } },
            new SiteBlock(Guid.NewGuid(), "text", "Secret notes", Hidden: true),
            new SiteBlock(Guid.NewGuid(), "recipes", Layout: "list", Source: "latest"),
            new SiteBlock(Guid.NewGuid(), "books", Source: "shelf", Layout: "editorial")
        }};
        edit = new StudioEdit(Guid.Empty, doc);
        Check(await Is(a.PutAsJsonAsync(draft, new { document = doc }),400), "a missing concurrency token cannot create a draft");
        Check(await Is(b.PostAsJsonAsync(publish, edit),400) && await Is(b.PostAsJsonAsync(preview, doc),400),
            "foreign photo cannot be previewed or published");
        var race = await Task.WhenAll(a.PutAsJsonAsync(draft, edit), a.PutAsJsonAsync(draft, edit));
        Check(race.Select(r => (int)r.StatusCode).Order().SequenceEqual(new[] {200,409}), "simultaneous initial saves have one winner");
        var version = (await Json(race.Single(r => r.IsSuccessStatusCode))).GetProperty("version").GetGuid();
        Check(await Is(guest.GetAsync(page),204) && await guest.GetStringAsync("/account/public/anna") == legacy &&
            (await Json(await a.PostAsJsonAsync(preview, doc))).ToString().Contains("Roast squash soup") &&
            !(await b.GetStringAsync(draft)).Contains("First edition"), "private preview, account isolation and unchanged legacy page");
        Check(await Is(a.PostAsJsonAsync(publish, edit),409) && await Is(b.PutAsJsonAsync(draft, edit with { Version = version }),409),
            "stale publication and foreign version rejected");
        edit = edit with { Version = version };
        version = (await Json(await a.PostAsJsonAsync(publish,edit))).GetProperty("version").GetGuid();
        var publishedId = (await Json(await a.GetAsync(draft))).GetProperty("publishedVersion").GetGuid();
        var live = await guest.GetStringAsync(page);
        var image = await guest.GetAsync(publicPhoto);
        Check(live.Contains("First edition") && live.Contains("kai") && live.Contains("Roast squash soup") &&
            live.Contains("At my table") && live.Contains("Rosemary pizza") && !live.Contains("Secret notes") &&
            !live.Contains("recipeIds") && !live.Contains("bookIds") && !live.Contains("example.invalid") &&
            image.Content.Headers.ContentType.MediaType == "image/jpeg" && image.Headers.CacheControl.NoStore,
            "attributed manual, dynamic and collection projections, hidden content omitted, published media");
        db.PrivateRecipes.Add(new PrivateRecipe { RecipeId = soup });
        await db.SaveChangesAsync();
        live = await guest.GetStringAsync(page);
        Check(!live.Contains(soup.ToString()) && !live.Contains("Roast squash soup"), "withdrawal removes all affected references");
        db.PrivateRecipes.Remove(await db.PrivateRecipes.SingleAsync());
        await db.SaveChangesAsync();
        foreach (var visibility in new[] { "unlisted", "private" })
        {
            await update(visibility);
            live = await guest.GetStringAsync(page);
            Check(!live.Contains(book.ToString()) && !live.Contains("At my table") &&
                await Is(guest.GetAsync(page + "/books/" + book),404), visibility + " book, cover and sourced rows removed");
        }
        await update("public");
        await profile(false);
        Check(await Is(guest.GetAsync(page),404) && await Is(guest.GetAsync(publicPhoto),404) &&
            await Is(a.GetAsync(draft),200), "hidden profile immediately revokes site and images");
        await profile(true);
        var revised = doc with { Title = "Second edition", Blocks = new[] { block, hiddenPhoto } };
        version = (await Json(await a.PutAsJsonAsync(draft,new StudioEdit(version, revised)))).GetProperty("version").GetGuid();
        Check((await guest.GetStringAsync(page)).Contains("First edition") &&
            (await Json(await a.GetAsync(draft))).GetProperty("publishedVersion").GetGuid() == publishedId,
            "autosaved edits isolated from live page and publication ID");
        version = (await Json(await a.PostAsJsonAsync(publish,new StudioEdit(version, revised)))).GetProperty("version").GetGuid();
        var restored = await Json(await a.PostAsJsonAsync("/sites/restore/previous?version=" + version, new {}));
        Check(restored.GetProperty("previousVersion").GetGuid() == publishedId &&
            restored.GetProperty("publishedVersion").GetGuid() != publishedId, "distinct stable publication IDs retained");
        Check(restored.ToString().Contains("First edition") && (await guest.GetStringAsync(page)).Contains("Second edition") &&
            await Is(guest.GetAsync(publicPhoto),404), "restore affects only draft and old image URL stays revoked");
        var current = await Json(await a.PostAsJsonAsync("/sites/restore/published?version=" + restored.GetProperty("version"), new {}));
        Check(current.ToString().Contains("Second edition"), "last publication recoverable");

        var copy = doc.Blocks[0] with { Id = Guid.NewGuid(), Heading = "Second page" };
        var home = new WebPage(Guid.NewGuid(), "Home", "home", doc.Blocks, true);
        var gallery = new SiteBlock(Guid.NewGuid(), "gallery", Layout:"masonry",
            Images:new[] {new GalleryPhoto(photoId, "Lunch", "For two", 20, 70, "square")});
        var recipes = new WebPage(Guid.NewGuid(), "Recipes", "recipes", new[] { copy, gallery,
            new SiteBlock(Guid.NewGuid(), "search"), new SiteBlock(Guid.NewGuid(), "categories"),
            new SiteBlock(Guid.NewGuid(), "recipes", Layout:"carousel", Source:"latest"),
            new SiteBlock(Guid.NewGuid(), "books", Layout:"carousel", Source:"shelf"),
            new SiteBlock(Guid.NewGuid(), "video", Video:"https://youtu.be/abcd1234_Z-") }, true,
            Description:"New & simple", ShareId:photoId);
        var secret = new WebPage(Guid.NewGuid(), "My notebook", "notes", new[] { hiddenPhoto });
        var group = new MenuItem(Guid.NewGuid(), "group", "Browse");
        var nav = new[] { group, new MenuItem(Guid.NewGuid(), "page", "Notebook", secret.Id),
            new MenuItem(Guid.NewGuid(), "page", "Dishes", recipes.Id, copy.Id, ParentId:group.Id),
            new MenuItem(Guid.NewGuid(), "book", "My book", BookId:book, ParentId:group.Id),
            new MenuItem(Guid.NewGuid(), "external", "Hidden link", Url:"https://example.org", Hidden:true) };
        var multi = new SiteDocument(2, "All seasons", doc.Style, Array.Empty<SiteBlock>(), new[] { home, recipes, secret },
            home.Id, nav, new SiteSettings(photoId,"right",true,"stacked","Made in Copenhagen"));
        version = current.GetProperty("version").GetGuid();
        async Task<JsonElement> Write(SiteDocument d, bool live = true)
        {
            var input = new StudioEdit(version, d);
            var result = await Json(live ? await a.PostAsJsonAsync(publish,input) : await a.PutAsJsonAsync(draft,input));
            version = result.GetProperty("version").GetGuid();
            return result;
        }
        async Task<bool> Invalid(SiteDocument d) => await Is(a.PostAsJsonAsync(publish,new StudioEdit(version,d)),400);
        foreach (var slug in new[] {"collections","recipes","api","Photos","x/x","../admin","a%20b","a--b"})
            if (!await Invalid(multi with { Pages = new[] { home with { Slug = slug }, recipes, secret } })) throw new Exception(slug);
        Check(await Invalid(multi with { HomeId = secret.Id }) &&
            await Invalid(multi with { Pages = new[] {home,recipes,secret with { Blocks = new[] { copy } }} }),
            "reserved and duplicate slugs, duplicate section IDs and draft homepage denied");
        Check(await Invalid(multi with { Navigation = new[] { nav[4] with { Url="javascript:alert(1)" } } }) &&
            await Invalid(multi with { Navigation = new[] { nav[4] with { Url="https://evil@example.org" } } }) &&
            await Invalid(multi with { Navigation = new[] { group with { ParentId = group.Id } } }) &&
            await Invalid(multi with { Pages = new[] {home, recipes, secret with { Blocks = new[] {
                new SiteBlock(Guid.NewGuid(),"video",Video:"https://vimeo.com.evil.example/1234567") } }} }),
            "unsafe navigation, recursive dropdown and spoofed video provider refused even in hidden content");
        await Write(multi,false);
        const string sub = page + "?slug=recipes", sitemap = "/sites/sitemap.xml", share = "/sites/share/anna?slug=recipes";
        const string head = "/sites/head?username=anna&slug=recipes";
        Check(await Is(guest.GetAsync(head),404) && await Is(guest.GetAsync(sub),404) && await Is(guest.GetAsync(share),404) &&
            !(await guest.GetStringAsync(page)).Contains("All seasons"), "atomic multi-page draft, sharing and navigation isolation");
        var first = await Write(multi);
        var revision = first.GetProperty("publishedVersion").GetGuid();
        var resolved = await Json(await guest.GetAsync(sub));
        var drop = resolved.GetProperty("menu")[0].GetProperty("children");
        Check(drop[0].GetProperty("url").GetString().EndsWith("recipes#section-"+copy.Id) &&
            drop[1].GetProperty("url").GetString().EndsWith("/collections/at-my-table") &&
            resolved.GetProperty("document").GetProperty("settings").GetProperty("sticky").GetBoolean() &&
            !resolved.ToString().Contains("Notebook") && !resolved.ToString().Contains("Hidden link") &&
            await Is(guest.GetAsync(page+"?slug=notes"),404), "ordered dropdown, page sections, shared settings, draft and hidden item removal");
        var headResponse = await guest.GetAsync(head);
        Check(headResponse.Headers.CacheControl?.NoStore == true &&
            headResponse.Content.Headers.ContentLocation?.AbsoluteUri == "https://recipes.sezginsahin.dk/@anna/recipes" &&
            (await headResponse.Content.ReadAsStringAsync()).Contains("New &amp; simple") &&
            await Is(guest.GetAsync("/sites/head?username=anna&slug=notes"),404),
            "IIS metadata is anonymous, encoded, canonical and non-cacheable");
        Check((await guest.GetStringAsync(share)).Contains("New &amp; simple") &&
            (await guest.GetStringAsync(sitemap)).Contains("/@anna/recipes") &&
            !(await guest.GetStringAsync(sitemap)).Contains("notes") && await Is(guest.GetAsync("/sites/share/anna?slug=notes"),404),
            "encoded server metadata and visible sitemap entries only");
        await profile(false);
        Check(await Is(guest.GetAsync(sub),404) && await Is(guest.GetAsync(share),404) &&
            await Is(guest.GetAsync(head),404) && !(await guest.GetStringAsync(sitemap)).Contains("anna"), "profile revokes subpages, shares and sitemap");
        await profile(true);
        await update("unlisted");
        Check(!(await guest.GetStringAsync(sub)).Contains("My book"), "navigation rechecks collection visibility");
        await update("public");
        const string access = "/recipe/visibility/";
        var url = access + soup;
        var favorite = new { userName="anna", recipe=new { title="Roast squash soup", creator="kai" } };
        const string saved = "/favorite/get?username=anna";
        Check(await Is(a.PostAsJsonAsync("/favorite/recipe",favorite),200) &&
            (await a.GetStringAsync(saved)).Contains("Roast squash soup"), "favorite projection primed before withdrawal");
        Check(await Is(guest.GetAsync(access),401) && await Is(a.PutAsJsonAsync(url,false),404) &&
            await Is(b.PutAsJsonAsync(url,false),200) && await Is(a.GetAsync(url),404) &&
            (await b.GetStringAsync(url)).Contains("Roast squash soup") && (await b.GetStringAsync(access)).Contains("false") &&
            await Is(guest.GetAsync("/recipe/getbyid/"+soup),404) && !(await guest.GetStringAsync(page)).Contains("Roast squash soup") &&
            !(await guest.GetStringAsync("/recipe/getall")).Contains("Roast squash soup") &&
            !(await a.GetStringAsync(saved)).Contains("Roast squash soup") &&
            await db.PlannedRecipes.IgnoreQueryFilters().AnyAsync(p => p.RecipeId == soup && p.Servings == 3),
            "owner private reading, anonymous and cross-owner denial, cached and live withdrawal, plan history retained");
        Check(await Is(b.PutAsJsonAsync(url,true),200) && await db.PlannedRecipes.AnyAsync(p => p.RecipeId == soup) &&
            (await a.GetStringAsync(saved)).Contains("Roast squash soup") &&
            (await guest.GetStringAsync(page)).Contains("Roast squash soup"), "republishing restores prior memberships and plans");
        var renamed = recipes with { Slug="menu", NoIndex=true };
        await Write(multi with { Pages = new[] {renamed,home,secret} });
        Check((await Json(await guest.GetAsync(sub))).GetProperty("page").GetProperty("slug").GetString() == "menu" &&
            (await guest.GetStringAsync(share)).Contains("noindex") && !(await guest.GetStringAsync(sitemap)).Contains("/menu"),
            "page order and rename retain ID, alias resolves canonical name and honors noindex");
        await Write(multi with { HomeId = recipes.Id, Pages = new[] {renamed,home,secret} });
        Check((await guest.GetStringAsync(page)).Contains("Second page") && await Is(guest.GetAsync(page+"?slug=home"),200),
            "homepage reassignment");
        var slim = multi with { Settings = new(), Pages = new[]{home with { Blocks = new[] { block }}}, Navigation = Array.Empty<MenuItem>() };
        var result = await Write(slim);
        Check(await Is(guest.GetAsync(head),404) && await Is(guest.GetAsync(sub),404) && await Is(guest.GetAsync(publicPhoto),404), "deletion revokes aliases and public media");
        var asset = photos+"/"+photoId;
        Check(await Is(a.DeleteAsync(asset),409) && await Is(b.DeleteAsync(asset),404) &&
            await Is(b.PutAsJsonAsync(asset,new PhotoDetails("x","y")),404) &&
            await Is(a.PutAsJsonAsync(asset,new PhotoDetails("Lunch","On the table")),200) &&
            (await a.GetStringAsync(photos)).Contains("On the table") && !(await b.GetStringAsync(photos)).Contains(photoId.ToString()),
            "reused asset protected by older revisions, metadata and usage scoped to owner");
        Check(await Is(b.GetAsync("/sites/history/"+revision),404) &&
            (await a.GetStringAsync("/sites/history/"+revision)).Contains("My notebook"), "owner revision preview");
        var recovered = await Json(await a.PostAsJsonAsync("/sites/restore/"+revision+"?version="+version,new {}));
        version = recovered.GetProperty("version").GetGuid();
        Check(recovered.ToString().Contains("Second page") && await Is(guest.GetAsync(sub),404) &&
            await Is(a.DeleteAsync(asset),409), "restore by stable revision into draft only");
        for (int n=0;n<10;n++) result = await Write(slim with {Title="Season "+n});
        Check(result.GetProperty("history").GetArrayLength()==10 && result.GetProperty("history")[9].GetProperty("utc").GetDateTime().Year>2020 &&
            await Is(a.GetAsync("/sites/history/"+revision),404) && await Is(a.DeleteAsync(asset),200) &&
            await Is(a.GetAsync(asset),404), "bounded timestamped history and deletion after last retained reference expires");

        const string unpublish = "/sites/unpublish?version=";
        var before = await Json(await a.GetAsync(draft));
        var lastId = before.GetProperty("publishedVersion").GetGuid();
        Check(await Is(guest.PostAsync(unpublish+version,null),401) &&
            await Is(b.PostAsync(unpublish+version,null),404) &&
            await Is(a.PostAsync(unpublish+Guid.Empty,null),409), "owner and version required to unpublish");
        var unpublished = await Json(await a.PostAsync(unpublish+version,null));
        version = unpublished.GetProperty("version").GetGuid();
        Check(!unpublished.GetProperty("published").GetBoolean() &&
            unpublished.GetProperty("history").GetRawText() == before.GetProperty("history").GetRawText() &&
            unpublished.GetProperty("document").GetRawText() == before.GetProperty("document").GetRawText() &&
            await Is(guest.GetAsync(page),204) && await Is(guest.GetAsync("/sites/share/anna"),404) &&
            await Is(a.GetAsync("/sites/history/"+lastId),200) && await guest.GetStringAsync("/account/public/anna") == legacy,
            "unpublishing preserves fallback, draft and full private history");
        var again = await Write(slim with { Title="New edition" });
        Check(again.GetProperty("history").GetArrayLength()==10 && await Is(a.GetAsync("/sites/history/"+lastId),200),
            "explicit republication retains prior edition");
        // Reset only the disposable site's demo state so the UI exercise starts with the legacy page.
        db.ProfileSites.RemoveRange(await db.ProfileSites.ToListAsync());
        db.ProfilePhotos.RemoveRange(await db.ProfilePhotos.ToListAsync());
        await db.SaveChangesAsync();
    }
}
