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
public record SiteView(string Owner, SiteDocument Document, Dictionary<Guid, List<CollectionCard>> Recipes,
    Dictionary<Guid, List<SiteBook>> Books);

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
    public async Task<SiteView> Resolve(string owner, string name, SiteDocument document, string language)
    {
        var blocks = document.Blocks.Where(b => !b.Hidden).ToArray();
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
        foreach (var b in blocks)
        {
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
            "recipes" or "featured" => recipes[b.Id].Count > 0,
            "books" => books[b.Id].Count > 0,
            "image" => b.PhotoId.HasValue,
            "text" => !string.IsNullOrWhiteSpace(b.Heading + b.Body),
            "about" => b.PhotoId.HasValue || !string.IsNullOrWhiteSpace(b.Heading + b.Body + b.Interests) || b.Links?.Length > 0,
            _ => true
        };
        var resolved = blocks.Where(HasContent).Select(b => b with { RecipeIds = null, BookIds = null }).ToArray();
        return new(name, document with { Blocks = resolved }, recipes, books);
    }
}
