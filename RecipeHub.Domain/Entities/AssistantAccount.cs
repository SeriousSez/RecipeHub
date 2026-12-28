using System;

namespace RecipeHub.Domain.Entities;

// One predefined client per installation, one active authorization per account.
// Tokens, OAuth state and PKCE verifiers are never stored here.
public sealed class AssistantAccount
{
    public string OwnerId { get; set; }
    public string Preferences { get; set; }
    public string Grant { get; set; }
}

public sealed class AssistantDraft
{
    public string OwnerId { get; set; }
    public Guid OperationId { get; set; }
    public Guid GrantId { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public bool Approved { get; set; }
    public string Document { get; set; }
}
