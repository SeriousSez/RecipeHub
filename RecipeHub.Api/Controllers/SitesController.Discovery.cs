using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RecipeHub.Api.Services;
using System;
using System.Linq;
using System.Xml.Linq;
using System.Threading.Tasks;

namespace RecipeHub.Api.Controllers;

public sealed partial class SitesController
{
    // Use fixed public origins, never the incoming Host or forwarded headers.
    private const string Front = "https://recipes.sezginsahin.dk/@";
    private const string Api = "https://recipes.api.sezginsahin.dk/sites/public/";
    private static string Canonical(string name, string path) =>
        Front + Uri.EscapeDataString(name) + (path == "" ? "" : "/" + path);

    // Only the anonymous public projection can supply the IIS shell. Do not copy
    // credentials from the incoming browser or include recipe titles as fallbacks.
    [AllowAnonymous, HttpGet("head")]
    public async Task<IActionResult> Head(string username, string slug = "", bool collections = false)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 256 || slug?.Length > 120)
            return NotFound();
        if (!collections)
        {
            var result = await Published(username, "English", slug);
            if (result is OkObjectResult { Value: SiteView site })
            {
                var page = site.Page;
                return Header(Canonical(site.Owner, page.Slug), page.Title, page.Description, page.NoIndex,
                    page.ShareId.HasValue ? $"{Api}{Uri.EscapeDataString(site.Owner)}/photos/{page.ShareId}" : null);
            }
            if (result is not NoContentResult) return NotFound();
        }

        var owner = await reader.Visible(username).Select(u => u.UserName).SingleOrDefaultAsync();
        if (owner == null) return NotFound();
        if (!collections) return Header(Canonical(owner, ""), "@" + owner, "RecipeHub", false);
        if (string.IsNullOrEmpty(slug))
            return Header(Canonical(owner, "collections"), "Collections · @" + owner, "RecipeHub", false);

        var book = await db.RecipeCollections.AsNoTracking().Where(c => c.Owner.UserName == owner &&
                c.Slug == slug && (c.Visibility == "public" || c.Visibility == "unlisted") &&
                !db.PublicProfiles.Any(p => p.UserId == c.OwnerId && !p.IsPublic))
            .Select(c => new { c.Title, c.Slug, c.Description, c.Visibility, Cover = c.Cover != null })
            .SingleOrDefaultAsync();
        if (book == null) return NotFound();
        var canonical = Canonical(owner, "collections/" + Uri.EscapeDataString(book.Slug));
        if (book.Visibility != "public") return Header(canonical, "RecipeHub", "", true);
        return Header(canonical, book.Title, book.Description, false, !book.Cover ? null :
            $"https://recipes.api.sezginsahin.dk/collections/public/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(book.Slug)}/cover");
    }

    private IActionResult Header(string canonical, string title, string description, bool noIndex, string image = null)
    {
        Response.Headers["Content-Location"] = canonical;
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; base-uri 'none'; frame-ancestors 'none'";
        title = System.Net.WebUtility.HtmlEncode(title);
        description ??= "";
        description = System.Net.WebUtility.HtmlEncode(description[..Math.Min(description.Length, 300)]);
        var photo = image == null ? "" : $"<meta data-public property=\"og:image\" content=\"{image}\">";
        return Content($"""
            <title>{title}</title><link data-public rel="canonical" href="{canonical}">
            <meta data-public name="description" content="{description}">
            <meta data-public name="robots" content="{(noIndex ? "noindex,nofollow" : "index,follow")}">
            <meta data-public property="og:url" content="{canonical}"><meta data-public property="og:type" content="website">
            <meta data-public property="og:title" content="{title}"><meta data-public property="og:description" content="{description}">{photo}
            """, "text/html; charset=utf-8");
    }

    [AllowAnonymous, HttpGet("share/{username}")]
    public async Task<IActionResult> Share(string username, string slug = "", string language = "English")
    {
        if (await Published(username, language, slug) is not OkObjectResult { Value: SiteView site }) return NotFound();
        var page = site.Page;
        var canonical = Canonical(site.Owner, page.Slug);
        var image = page.ShareId.HasValue
            ? $"<meta property=\"og:image\" content=\"{Api}{Uri.EscapeDataString(site.Owner)}/photos/{page.ShareId}\">" : "";
        var title = System.Net.WebUtility.HtmlEncode(page.Title);
        var description = System.Net.WebUtility.HtmlEncode(page.Description[..Math.Min(page.Description.Length,300)]);
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; base-uri 'none'; frame-ancestors 'none'";
        return Content($"""
            <!doctype html><html lang="{(language == "Danish" ? "da" : "en")}"><head><meta charset="utf-8">
            <title>{title}</title><link rel="canonical" href="{canonical}">
            <meta name="description" content="{description}">
            <meta name="robots" content="{(page.NoIndex ? "noindex,nofollow" : "index,follow")}">
            <meta property="og:url" content="{canonical}"><meta property="og:type" content="website">
            <meta property="og:title" content="{title}"><meta property="og:description" content="{description}">{image}
            </head><body><h1><a href="{canonical}">{title}</a></h1><p>{description}</p></body></html>
            """, "text/html; charset=utf-8");
    }

    [AllowAnonymous, HttpGet("sitemap.xml")]
    public async Task<IActionResult> Sitemap()
    {
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urls = new XElement(ns + "urlset");
        var query = from s in db.ProfileSites.AsNoTracking()
                    join u in db.Users on s.OwnerId equals u.Id
                    where s.Published != null && !db.PublicProfiles.Any(p => p.UserId == u.Id && !p.IsPublic)
                    orderby s.OwnerId
                    select new { u.UserName, s.Published };
        await foreach (var site in query.AsAsyncEnumerable())
        {
            var doc = SiteDocument.Read(site.Published);
            if (!doc.Valid(true)) continue;
            foreach (var p in doc.Live().Where(p => !p.NoIndex && !p.Hidden))
                urls.Add(new XElement(ns + "url", new XElement(ns + "loc", Canonical(site.UserName,doc.Path(p)))));
        }
        var books = db.RecipeCollections.AsNoTracking()
            .Where(c => c.Visibility == "public" && !db.PublicProfiles.Any(p => p.UserId == c.OwnerId && !p.IsPublic))
            .OrderBy(c => c.OwnerId).ThenBy(c => c.Slug).Select(c => new { c.Owner.UserName, c.Slug });
        string last = null;
        await foreach (var book in books.AsAsyncEnumerable())
        {
            if (last != book.UserName)
                urls.Add(new XElement(ns + "url", new XElement(ns + "loc", Canonical(book.UserName, "collections"))));
            last = book.UserName;
            urls.Add(new XElement(ns + "url", new XElement(ns + "loc",
                Canonical(book.UserName, "collections/" + Uri.EscapeDataString(book.Slug)))));
        }
        return Content(urls.ToString(), "application/xml; charset=utf-8");
    }
}
