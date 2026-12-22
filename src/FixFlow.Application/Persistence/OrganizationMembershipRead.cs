using FixFlow.Domain.Organizations;

namespace FixFlow.Application.Persistence;

/// <summary>A read-only projection of a membership and its granted roles.</summary>
public sealed class OrganizationMembershipRead
{
    public required Guid Id { get; init; }

    public required Guid UserId { get; init; }

    public required Guid OrganizationId { get; init; }

    public required MembershipStatus Status { get; init; }

    public required IReadOnlyList<Role> Roles { get; init; }
}
