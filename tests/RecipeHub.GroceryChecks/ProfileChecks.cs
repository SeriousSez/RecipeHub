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

        // Reset only the disposable site's demo state so the UI exercise starts with the legacy page.
        db.ProfileSites.RemoveRange(await db.ProfileSites.ToListAsync());
        db.ProfilePhotos.RemoveRange(await db.ProfilePhotos.ToListAsync());
        await db.SaveChangesAsync();
    }
}
