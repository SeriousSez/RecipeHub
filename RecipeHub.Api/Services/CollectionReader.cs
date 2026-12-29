using Microsoft.EntityFrameworkCore;
using RecipeHub.Domain.Entities;
using RecipeHub.Domain.Entities.Recipe;
using RecipeHub.Domain.Responses;
using RecipeHub.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

public record CollectionSummary(Guid Id, string Owner, string Title, string Slug, string Description,
    string Visibility, DateTime CreatedUtc, DateTime ModifiedUtc, bool HasCover, Guid? FirstPhoto,
    int RecipeCount, int? FeaturedPosition, Guid Version);
public record CollectionCard(Guid Id, string Title, string Creator, bool HasPhoto, List<string> Categories = null, bool CreatorPublic = false);
public record RecipeGridBlock(List<CollectionCard> Recipes)
{
    public string Type => "recipeGrid";
    public int Version => 1;
}
public record CollectionPage(CollectionSummary Collection, string Introduction, RecipeGridBlock[] Blocks,
    byte[] Cover = null)
{
    public int SchemaVersion => 1;
}

public sealed class CollectionReader(RecipeHubContext db, IRecipeTranslationService translations)
{
    // Never use the cached catalogue, serialized lists of recipe IDs or stored
    // translations as an authority for membership, visibility or attribution.
    public IQueryable<Recipe> Published => db.Recipes.AsNoTracking().Where(r => r.Creator != null);

    public IQueryable<RecipeCollection> Link(string username, string slug) =>
        db.RecipeCollections.AsNoTracking().Where(c => c.Owner.UserName == username && c.Slug == slug &&
            !db.PublicProfiles.Any(p => p.UserId == c.OwnerId && !p.IsPublic) &&
            (c.Visibility == "public" || c.Visibility == "unlisted"));

    public IQueryable<CollectionSummary> Summaries(IQueryable<RecipeCollection> source)
    {
        var visible = from entry in db.CollectionRecipes
                      join recipe in Published on entry.RecipeId equals recipe.Id
                      select new { entry.CollectionId, entry.Position, recipe.Id, recipe.ImageId };
        return source.Select(c => new CollectionSummary(c.Id, c.Owner.UserName, c.Title, c.Slug, c.Description,
            c.Visibility, c.CreatedUtc, c.ModifiedUtc, c.Cover != null,
            visible.Where(x => x.CollectionId == c.Id && x.ImageId != null).OrderBy(x => x.Position)
                .Select(x => (Guid?)x.Id).FirstOrDefault(),
            visible.Count(x => x.CollectionId == c.Id), c.FeaturedPosition, c.Version));
    }

    public async Task<CollectionPage> Read(IQueryable<RecipeCollection> source, string language, bool owner = false)
    {
        var summary = await Summaries(source).SingleOrDefaultAsync();
        if (summary == null) return null;
        // Recheck the version and access predicate so a concurrent change cannot
        // substitute private metadata or recipes after the initial lookup.
        var current = source.Where(c => c.Version == summary.Version);
        var metadata = await current.Select(c => new { c.Introduction, Cover = owner ? c.Cover : null }).SingleOrDefaultAsync();
        if (metadata == null) return null;

        var cards = await Cards(OrderedRecipes(current), language);
        return new CollectionPage(summary with { RecipeCount = cards.Count }, metadata.Introduction,
            new[] { new RecipeGridBlock(cards) }, metadata.Cover);
    }

    public IQueryable<Recipe> OrderedRecipes(IQueryable<RecipeCollection> books) =>
        from c in books
        from entry in c.Entries
        join recipe in Published on entry.RecipeId equals recipe.Id
        orderby entry.Position
        select recipe;

    public async Task<List<CollectionCard>> Cards(IQueryable<Recipe> recipes, string language, bool categories = false)
    {
        var rows = await recipes.Select(r => new {
            r.Id, r.Title, r.Categories, Creator = r.Creator.UserName,
            CreatorPublic = r.Creator.UserName != null && !db.PublicProfiles.Any(p => p.UserId == r.Creator.Id && !p.IsPublic),
            r.Language, r.LastUpdated, HasPhoto = r.ImageId != null
        }).ToListAsync();
        var localized = await translations.GetAvailableStoredTranslationsAsync(rows.Select(r => new RecipeResponse {
            Id = r.Id, Title = r.Title, Language = r.Language, LastUpdated = r.LastUpdated, Ingredients = new()
        }).ToList(), language);
        return rows.Select(r => new CollectionCard(r.Id,
            localized.GetValueOrDefault(r.Id)?.Title ?? r.Title, r.Creator, r.HasPhoto, categories ? r.Categories : null, r.CreatorPublic)).ToList();
    }
}
