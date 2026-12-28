using System;
using System.Collections.Generic;

namespace RecipeHub.Domain.Entities;

public sealed class RecipeCollection
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; }
    public User Owner { get; set; }
    public string Title { get; set; }
    public string Slug { get; set; }
    public string Description { get; set; }
    public string Introduction { get; set; }
    public string Visibility { get; set; } = "private";
    public byte[] Cover { get; set; }
    public int? FeaturedPosition { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public Guid Version { get; set; }
    public List<CollectionRecipe> Entries { get; set; } = new();
}

public sealed class CollectionRecipe
{
    public Guid CollectionId { get; set; }
    public Guid RecipeId { get; set; }
    public Recipe.Recipe Recipe { get; set; }
    public int Position { get; set; }
}

// The legacy catalogue consists entirely of published recipes. A marker
// withdraws one without changing its source, attribution or memberships.
public sealed class PrivateRecipe
{
    public Guid RecipeId { get; set; }
}
