using FixFlow.Application.Persistence;
using FixFlow.Domain;
using FixFlow.Domain.Organizations;
using FixFlow.Domain.Properties;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Infrastructure.Persistence;

public partial class FixFlowDbContext
{
    private async Task ValidateInviteAndTenantUnitReferencesAsync(CancellationToken cancellationToken)
    {
        var links = ChangeTracker.Entries<TenantUnit>()
            .Where(entry => entry.State == EntityState.Added
                || entry.Property(link => link.MembershipId).IsModified
                || entry.Property(link => link.UnitId).IsModified)
            .Select(entry => entry.Entity)
            .ToList();
        var membershipIds = links.Select(link => link.MembershipId).ToHashSet();
        var unitIds = ChangeTracker.Entries<Invite>()
            .Where(entry => entry.State == EntityState.Added || entry.Property(invite => invite.UnitId).IsModified)
            .Select(entry => entry.Entity.UnitId)
            .OfType<Guid>()
            .Concat(links.Select(link => link.UnitId))
            .ToHashSet();

        // IgnoreQueryFilters: this verifies ownership, including archived units. Eligibility is a separate domain rule.
        var units = Units.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        await ValidateOrganizationReferencesAsync(unitIds, units, cancellationToken);
        await ValidateOrganizationReferencesAsync(membershipIds, Memberships, cancellationToken);
    }

    private async Task ValidateOrganizationReferencesAsync<TEntity>(
        HashSet<Guid> ids, IQueryable<TEntity> principals, CancellationToken cancellationToken)
        where TEntity : Entity, IOrganizationOwned
    {
        if (ids.Count == 0)
        {
            return;
        }

        var organizationId = CurrentOrganizationId
            ?? throw new InvalidOperationException("Saving organization references needs an organization context.");

        // A principal added in this save may still be waiting for the ownership interceptor to stamp its organization.
        ids.ExceptWith(ChangeTracker.Entries<TEntity>()
            .Where(entry => entry.State == EntityState.Added
                && (entry.Entity.OrganizationId == Guid.Empty || entry.Entity.OrganizationId == organizationId))
            .Select(entry => entry.Entity.Id));

        if (ids.Count != 0 && await principals.CountAsync(entity => ids.Contains(entity.Id), cancellationToken) != ids.Count)
        {
            throw new InvalidOperationException($"A referenced {typeof(TEntity).Name} must belong to the current organization.");
        }
    }
}
