using MyBudget.Data;

namespace MyBudget.Features.Sharing.Domain;

/// <summary>
/// A pending invitation to share the inviter's entire budget. Accepting it creates one
/// <see cref="BudgetShare"/> row. The token is 256 bits of randomness; only its SHA-256 hash is stored.
/// Invitations expire after 7 days and are single-use.
/// </summary>
public sealed class BudgetInvitation
{
    public Guid Id { get; set; }

    /// <summary>The user offering budget access.</summary>
    public string InviterUserId { get; set; } = default!;

    /// <summary>Normalised lower-case email address the invitation was sent to.</summary>
    public string InviteeEmail { get; set; } = default!;

    /// <summary>Base64 SHA-256 hash of the raw invitation token. Lookup on accept is by hash.</summary>
    public string TokenHash { get; set; } = default!;

    /// <summary>The role the invitee receives on accept.</summary>
    public BudgetRole GrantedRole { get; set; } = BudgetRole.Editor;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }
    public string? AcceptedByUserId { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public AppUser Inviter { get; set; } = default!;

    public bool IsActive(DateTimeOffset now) =>
        AcceptedAt is null && RevokedAt is null && ExpiresAt > now;
}
