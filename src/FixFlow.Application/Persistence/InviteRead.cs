using FixFlow.Domain.Organizations;
using NodaTime;

namespace FixFlow.Application.Persistence;

/// <summary>A read-only projection of an invitation and its granted roles.</summary>
public sealed class InviteRead
{
    /// <summary>The invite's ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>The organization that issued the invite.</summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>The recipient's email address.</summary>
    public required string Email { get; init; }

    /// <summary>The unit the invitation grants a tenant, if any.</summary>
    public required Guid? UnitId { get; init; }

    /// <summary>The exclusive acceptance deadline for the current token.</summary>
    public required Instant ExpiresAt { get; init; }

    /// <summary>The invite's original creation time.</summary>
    public required Instant CreatedAt { get; init; }

    /// <summary>The persisted lifecycle state.</summary>
    public required InviteStatus Status { get; init; }

    /// <summary>The roles originally granted by the invite.</summary>
    public required IReadOnlyList<Role> Roles { get; init; }
}
