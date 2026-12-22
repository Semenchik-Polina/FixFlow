using FixFlow.Domain.Organizations;
using NodaTime;

namespace FixFlow.Domain.Properties;

/// <summary>Links a tenant's membership to a unit in the same organization.</summary>
public sealed class TenantUnit : Entity, IOrganizationOwned, IAuditable, ISoftDeletable
{
    private TenantUnit(Guid membershipId, Guid unitId)
    {
        MembershipId = membershipId;
        UnitId = unitId;
    }

    // For EF Core
    private TenantUnit()
    {
    }

    /// <summary>The tenant's membership in this organization.</summary>
    public Guid MembershipId { get; private set; }

    /// <summary>The unit assigned to the tenant.</summary>
    public Guid UnitId { get; private set; }

    /// <inheritdoc />
    public Guid OrganizationId { get; private set; }

    /// <inheritdoc />
    public Instant CreatedAt { get; private set; }

    /// <inheritdoc />
    public Guid? CreatedBy { get; private set; }

    /// <inheritdoc />
    public Instant? UpdatedAt { get; private set; }

    /// <inheritdoc />
    public Guid? UpdatedBy { get; private set; }

    /// <inheritdoc />
    public Instant? DeletedAt { get; private set; }

    /// <summary>Creates a link. Persistence assigns its organization from the current scope.</summary>
    /// <param name="membership">An active Tenant membership, which can be awaiting its first save.</param>
    /// <param name="unit">An active unit in the same organization.</param>
    /// <returns>The new tenant-unit link.</returns>
    /// <exception cref="DomainException">Either reference is ineligible or their known organizations differ.</exception>
    public static TenantUnit Create(OrganizationMembership membership, Unit unit)
    {
        ArgumentNullException.ThrowIfNull(membership);
        ArgumentNullException.ThrowIfNull(unit);

        if (membership.Status != MembershipStatus.Active || !membership.HasRole(Role.Tenant))
        {
            throw new DomainException("A tenant-unit link requires an active Tenant membership.");
        }

        if (unit.DeletedAt is not null)
        {
            throw new DomainException("An archived unit cannot be linked to a tenant.");
        }

        if (membership.OrganizationId != Guid.Empty && unit.OrganizationId != Guid.Empty
            && membership.OrganizationId != unit.OrganizationId)
        {
            throw new DomainException("The membership and unit must belong to the same organization.");
        }

        return new TenantUnit(membership.Id, unit.Id);
    }

    /// <summary>Soft-deletes the link, keeping its audit history.</summary>
    /// <param name="at">The time the tenant was unlinked.</param>
    /// <exception cref="DomainException">The link was already removed.</exception>
    public void Unlink(Instant at)
    {
        if (DeletedAt is not null)
        {
            throw new DomainException("This tenant-unit link has already been removed.");
        }

        DeletedAt = at;
    }
}
