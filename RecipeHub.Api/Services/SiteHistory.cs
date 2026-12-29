using RecipeHub.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace RecipeHub.Api.Services;

public record Publication(Guid Id, DateTime? Utc, string Json);
public record Alias(string Slug, Guid PageId);

public static class SiteHistory
{
    public static IEnumerable<Publication> Editions(this ProfileSite site)
    {
        if (site == null) yield break;
        if (site.Published != null) yield return new(site.PublishedVersion.Value, site.PublishedUtc, site.Published);
        if (site.Previous == null) yield break;
        yield return new(site.PreviousVersion.Value, site.PreviousUtc, site.Previous);
        foreach (var edition in JsonSerializer.Deserialize<Publication[]>(site.Archive ?? "[]"))
            yield return edition;
    }

    public static object[] History(this ProfileSite site) => site.Editions().Select(p =>
        (object)new { p.Id, utc = p.Utc.HasValue ? DateTime.SpecifyKind(p.Utc.Value, DateTimeKind.Utc) : (DateTime?)null }).ToArray();

    public static string Revision(this ProfileSite site, string key) => key switch
    {
        "published" => site?.Published,
        "previous" => site?.Previous,
        _ => Guid.TryParse(key, out var id) ? site.Editions().FirstOrDefault(p => p.Id == id)?.Json : null
    };

    // Retain every edition and photo reference when the public slot is cleared.
    private static void KeepHistory(ProfileSite site, Publication[] editions)
    {
        var latest = editions.FirstOrDefault();
        site.Previous = latest?.Json;
        site.PreviousVersion = latest?.Id;
        site.PreviousUtc = latest?.Utc;
        site.Archive = JsonSerializer.Serialize(editions.Skip(1).ToArray());
    }

    public static void Unpublish(this ProfileSite site)
    {
        KeepHistory(site, site.Editions().Take(10).ToArray());
        site.Published = null;
        site.PublishedVersion = null;
        site.PublishedUtc = null;
    }

    public static void Publish(this ProfileSite site, SiteDocument document)
    {
        if (site.Published == site.Draft) return;
        var current = document.Live().ToDictionary(p => p.Id);
        var previous = site.Published ?? site.Previous;
        var renamed = previous == null ? Array.Empty<Alias>() :
            SiteDocument.Read(previous).Live().Where(p => current.ContainsKey(p.Id))
                .Select(p => new Alias(p.Slug, p.Id)).ToArray();
        // Direct ID targets only. Drop reassigned, deleted and unpublished aliases.
        site.Redirects = JsonSerializer.Serialize(renamed.Concat(JsonSerializer.Deserialize<Alias[]>(site.Redirects ?? "[]"))
            .Where(a => SiteDocument.Slug(a.Slug) && current.ContainsKey(a.PageId) &&
                !document.AllPages().Any(p => p.Slug == a.Slug)).DistinctBy(a => a.Slug).Take(64));
        KeepHistory(site, site.Editions().Take(9).ToArray());
        site.Published = site.Draft;
        site.PublishedVersion = Guid.NewGuid();
        site.PublishedUtc = DateTime.UtcNow;
    }

    public static WebPage Find(SiteDocument doc, string slug, string redirects)
    {
        if (string.IsNullOrEmpty(slug)) return doc.Live().SingleOrDefault(p => p.Id == doc.HomeId.GetValueOrDefault());
        if (!SiteDocument.Slug(slug)) return null;
        var id = JsonSerializer.Deserialize<Alias[]>(redirects ?? "[]").FirstOrDefault(a => a.Slug == slug)?.PageId;
        return doc.Live().SingleOrDefault(p => p.Slug == slug || p.Id == id);
    }
}
