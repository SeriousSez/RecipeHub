using System;

namespace RecipeHub.Domain.Entities.Plan;

// A confirmed, private serving snapshot, independent of catalogue edits and publication.
public sealed class WeeklyMeal
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; }
    public DateTime PlannedDate { get; set; }
    public string MealSlot { get; set; }
    public string Document { get; set; }
}
