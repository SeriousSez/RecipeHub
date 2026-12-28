using System;

namespace RecipeHub.Domain.Entities;

// The two original slots remain readable. Archive stores older publications, newest first.
public sealed class ProfileSite
{
    public string OwnerId { get; set; }
    public Guid Version { get; set; }
    public string Draft { get; set; }
    public Guid? PublishedVersion { get; set; }
    public Guid? PreviousVersion { get; set; }
    public string Published { get; set; }
    public DateTime? PublishedUtc { get; set; }
    public DateTime? PreviousUtc { get; set; }
    public string Archive { get; set; }
    public string Redirects { get; set; }
    public string Previous { get; set; }
}

public sealed class ProfilePhoto
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Alt { get; set; }
    public string Caption { get; set; }
    public byte[] Jpeg { get; set; }
}
