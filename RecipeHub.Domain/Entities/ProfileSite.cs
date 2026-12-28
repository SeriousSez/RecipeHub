using System;

namespace RecipeHub.Domain.Entities;

// Exactly one private working copy and two published snapshots per cook.
public sealed class ProfileSite
{
    public string OwnerId { get; set; }
    public Guid Version { get; set; }
    public string Draft { get; set; }
    public Guid? PublishedVersion { get; set; }
    public Guid? PreviousVersion { get; set; }
    public string Published { get; set; }
    public string Previous { get; set; }
}

public sealed class ProfilePhoto
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public byte[] Jpeg { get; set; }
}
