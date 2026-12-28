using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public record SiteBook(Guid Id, string Title, string Slug, string Description, bool HasCover, Guid? FirstPhoto, int RecipeCount);
public record MenuLink(string Label, string Url, MenuLink[] Children = null, Guid? PageId = null, Guid? SectionId = null);
public record PageInfo(Guid Id, string Slug, string Title, string Description, Guid? ShareId, bool NoIndex);
public record SiteView(string Owner, SiteDocument Document, Dictionary<Guid, List<CollectionCard>> Recipes,
    Dictionary<Guid, List<SiteBook>> Books, PageInfo Page, MenuLink[] Menu);

public sealed class SiteReader(RecipeHubContext db, CollectionReader reader)
{
    public IQueryable<User> Visible(string name) => db.Users.AsNoTracking().Where(u =>
        u.UserName == name && !db.PublicProfiles.Any(p => p.UserId == u.Id && !p.IsPublic));

    private IQueryable<RecipeCollection> PublicBooks(string owner) =>
        db.RecipeCollections.AsNoTracking().Where(c => c.OwnerId == owner && c.Visibility == "public");

    public async Task<SiteDocument> Initial(User owner, bool danish)
    {
        var profile = await db.PublicProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == owner.Id);
        var books = await PublicBooks(owner.Id).Where(c => c.FeaturedPosition != null)
            .OrderBy(c => c.FeaturedPosition).Select(c => c.Id).ToArrayAsync();
        var ids = JsonSerializer.Deserialize<Guid[]>(profile?.FeaturedRecipeIds ?? "[]") ?? Array.Empty<Guid>();
        var title = $"{owner.Firstname} {owner.Lastname}".Trim();
        if (title.Length == 0) title = owner.UserName;
        var style = new SiteStyle("#f6f7ee", "#23372c", "#405c3f", "classic", "humanist", "medium",
            "standard", "medium", "plain", "landscape", "medium", "solid", "inline");
        style = profile?.ProfileTheme switch {
            "Midnight" => style with { Background = "#171b23", Ink = "#fff8ed", Accent = "#ebc693" },
            "Citrus" => style with { Background = "#fff9ec", Ink = "#412c19", Accent = "#a74720" },
            _ => style
        };
        // These initial IDs need only be unique within this document, including before the first save.
        return new(1, title, style, new[] {
            new SiteBlock(new("10000000-0000-4000-8000-000000000001"), "hero", title, Layout: "split"),
            new SiteBlock(new("10000000-0000-4000-8000-000000000002"), "recipes", danish ? "Opskrifter" : "Recipes",
                Layout: "grid", Source: ids.Length == 0 ? "latest" : "manual", RecipeIds: ids),
            new SiteBlock(new("10000000-0000-4000-8000-000000000003"), "books", danish ? "Kogebøger" : "Cookbooks",
                Layout: "grid", Source: books.Length == 0 ? "shelf" : "manual", BookIds: books),
            new SiteBlock(new("10000000-0000-4000-8000-000000000004"), "about", title, profile?.Bio ?? "")
        });
    }

    // Only the owner receives the raw document. A public projection contains neither hidden
    // blocks nor any unresolved IDs, even when a selection was valid at publication.
    public async Task<SiteView> Resolve(string owner, string name, SiteDocument document, string language, Guid? pageId = null, bool preview = false)
    {
        var current = document.AllPages().Single(p => p.Id == (pageId ?? document.HomeId ?? Guid.Empty));
        var blocks = current.Blocks.Where(b => !b.Hidden).ToArray();
        var recipes = new Dictionary<Guid, List<CollectionCard>>();
        var books = new Dictionary<Guid, List<SiteBook>>();
        var manualIds = blocks.Where(b => b.Kind == "featured" || b.Source == "manual")
            .SelectMany(b => b.RecipeIds ?? Array.Empty<Guid>()).Distinct().ToArray();
        var manual = manualIds.Length == 0 ? new Dictionary<Guid, CollectionCard>() :
            (await reader.Cards(reader.Published.Where(r => manualIds.Contains(r.Id)), language)).ToDictionary(c => c.Id);
        var shelf = new List<SiteBook>();
        if (blocks.Any(b => b.Kind == "books"))
        {
            var query = PublicBooks(owner).OrderBy(c => c.FeaturedPosition == null)
                .ThenBy(c => c.FeaturedPosition).ThenByDescending(c => c.ModifiedUtc);
            shelf = (await reader.Summaries(query).ToListAsync()).Select(c =>
                new SiteBook(c.Id, c.Title, c.Slug, c.Description, c.HasCover, c.FirstPhoto, c.RecipeCount)).ToList();
        }
        var byId = shelf.ToDictionary(c => c.Id);
        List<CollectionCard> latest = null;
        List<CollectionCard> index = null;
        foreach (var b in blocks)
        {
            if (b.Kind is "search" or "categories")
            {
                index ??= await reader.Cards(reader.Published.Where(r => r.Creator.Id == owner)
                    .OrderByDescending(r => r.Created).ThenBy(r => r.Id).Take(120), language, true);
                recipes[b.Id] = index;
            }
            if (b.Kind == "books")
                books[b.Id] = b.Source == "shelf" ? shelf.Take(12).ToList() :
                    (b.BookIds ?? Array.Empty<Guid>()).Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            if (b.Kind is not ("recipes" or "featured")) continue;
            if (b.Kind == "recipes" && b.Source == "latest")
            {
                latest ??= await reader.Cards(reader.Published.Where(r => r.Creator.Id == owner)
                    .OrderByDescending(r => r.Created).ThenBy(r => r.Id).Take(12), language);
                recipes[b.Id] = latest;
            }
            else if (b.Kind == "recipes" && b.Source == "collection")
            {
                var id = b.BookIds?.FirstOrDefault() ?? Guid.Empty;
                recipes[b.Id] = await reader.Cards(reader.OrderedRecipes(PublicBooks(owner)
                    .Where(c => c.Id == id)).Take(24), language);
            }
            else recipes[b.Id] = (b.RecipeIds ?? Array.Empty<Guid>()).Where(manual.ContainsKey).Select(id => manual[id]).ToList();
        }

        bool HasContent(SiteBlock b) => b.Kind switch
        {
            "recipes" or "featured" or "search" or "categories" => recipes[b.Id].Count > 0,
            "books" => books[b.Id].Count > 0,
            "gallery" => b.Images?.Length > 0,
            "social" => b.Links?.Length > 0,
            "video" => b.Video.Length > 0,
            "image" => b.PhotoId.HasValue,
            "text" => !string.IsNullOrWhiteSpace(b.Heading + b.Body),
            "about" => b.PhotoId.HasValue || !string.IsNullOrWhiteSpace(b.Heading + b.Body + b.Interests) || b.Links?.Length > 0,
            _ => true
        };
        var resolved = blocks.Where(HasContent).Select(b => b with { RecipeIds = null, BookIds = null }).ToArray();
        var info = new PageInfo(current.Id, document.Path(current),
            !string.IsNullOrWhiteSpace(current.MetaTitle) ? current.MetaTitle :
                current.Id == document.HomeId.GetValueOrDefault() ? document.Title : current.Title + " · " + document.Title,
            string.IsNullOrWhiteSpace(current.Description) ? (resolved.FirstOrDefault(b => b.Body.Length > 0)?.Body ?? document.Title) : current.Description,
            current.ShareId ?? resolved.FirstOrDefault(b => b.PhotoId != null)?.PhotoId, current.NoIndex);
        return new(name, document with { Blocks = resolved, Pages = null, Navigation = null, HomeId = null },
            recipes, books, info, await Menu(document, owner, name, preview));
    }

    private async Task<MenuLink[]> Menu(SiteDocument doc, string owner, string name, bool preview)
    {
        if (doc.Navigation == null) return null;
        var root = "/@" + Uri.EscapeDataString(name);
        var items = doc.Navigation.Where(n => !n.Hidden).ToArray();
        var pages = (preview ? doc.AllPages() : doc.Live()).Where(p => !p.Hidden).ToDictionary(p => p.Id);
        var ids = items.Where(n => n.Kind == "book").Select(n => n.BookId.Value).ToArray();
        var slugs = ids.Length == 0 ? new Dictionary<Guid,string>() :
            await PublicBooks(owner).Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Slug);

        MenuLink ResolveItem(MenuItem item)
        {
            switch (item.Kind)
            {
                case "group":
                    var children = Links(item.Id);
                    return children.Length == 0 ? null : new(item.Label, "", children);
                case "page":
                    if (!pages.TryGetValue(item.PageId.Value, out var p) ||
                        item.SectionId.HasValue && !p.Blocks.Any(b => b.Id == item.SectionId && !b.Hidden)) return null;
                    var path = doc.Path(p);
                    return new(item.Label, root + (path == "" ? "" : "/" + path) +
                        (item.SectionId.HasValue ? "#section-" + item.SectionId : ""), null, p.Id, item.SectionId);
                case "book":
                    return slugs.TryGetValue(item.BookId.Value, out var slug)
                        ? new(item.Label, root + "/collections/" + Uri.EscapeDataString(slug)) : null;
                default:
                    return item.Url.Length == 0 ? null : new(item.Label, item.Url);
            }
        }
        MenuLink[] Links(Guid? parent) => items.Where(n => n.ParentId == parent)
            .Select(ResolveItem).Where(n => n != null).ToArray();
        return Links(null);
    }
}
