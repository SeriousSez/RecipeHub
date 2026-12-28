using System;

namespace RecipeHub.Domain.Entities.Grocery
{
    public sealed class ShoppingList
    {
        public Guid Id { get; set; }
        public string OwnerId { get; set; }
        public long Version { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime ModifiedUtc { get; set; }
    }

    public sealed class ShoppingContribution
    {
        public Guid ListId { get; set; }
        public Guid ItemId { get; set; }
        public Guid? IngredientId { get; set; }
        public string Name { get; set; }
        public decimal Amount { get; set; }
        public string AmountType { get; set; }
        public string Source { get; set; }
        public string SourceWeek { get; set; }
        public Guid? SourceRecipeId { get; set; }
        public Guid? RecipeIngredientId { get; set; }
        public string SourceRecipeTitle { get; set; }
        public string SourceRecipeCreator { get; set; }
        public string Occurrences { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public DateTime? OriginalCreated { get; set; }
        public Guid? SnapshotId { get; set; }
        public int? LineNumber { get; set; }
        public Guid Stamp { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime ModifiedUtc { get; set; }
        public DateTime? DeletedUtc { get; set; }
    }

    public sealed class ShoppingOperation
    {
        public Guid ListId { get; set; }
        public Guid OperationId { get; set; }
        public string Kind { get; set; }
        public string RequestHash { get; set; }
        public long Version { get; set; }
        public Guid? SnapshotId { get; set; }
        public string Digest { get; set; }
        public string AcceptedLines { get; set; }
        public DateTime CreatedUtc { get; set; }
    }
}
