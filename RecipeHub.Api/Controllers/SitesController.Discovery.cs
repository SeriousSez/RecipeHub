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
        return Content(urls.ToString(), "application/xml; charset=utf-8");
    }
}
