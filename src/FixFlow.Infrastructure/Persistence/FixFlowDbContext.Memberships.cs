using FixFlow.Application.Persistence;
using FixFlow.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Infrastructure.Persistence;

public partial class FixFlowDbContext
{
    private DbSet<OrganizationMembership> Memberships => Set<OrganizationMembership>();
    private DbSet<MembershipRoleRow> MembershipRoleRows => Set<MembershipRoleRow>();

    public IQueryable<OrganizationMembershipRead> OrganizationMemberships => ReadMemberships(Memberships);

    // IgnoreQueryFilters: only the caller's memberships and their roles are read. They decide which organizations
    // the caller may enter, so this lookup has to work before the organization context is established.
    public IQueryable<OrganizationMembershipRead> OwnMemberships =>
        ReadMemberships(Memberships.IgnoreQueryFilters([QueryFilters.Organization]).Where(m => m.UserId == CurrentUserId));

    public void AddOrganizationMembership(OrganizationMembership membership) => Memberships.Add(membership);

    public async Task<OrganizationMembership?> FindOrganizationMembershipAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await Memberships.AsTracking().Where(membership => membership.Id == id)
            .Select(membership => new
            {
                Membership = membership,
                Rows = MembershipRoleRows.Where(row => row.MembershipId == membership.Id).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return null;
        }

        // A newly materialized membership needs its roles. A tracked membership may already have pending role changes.
        if (result.Membership.Roles.Count == 0)
        {
            result.Membership.RestoreRoles(result.Rows.Select(row => row.Role));
        }

        return result.Membership;
    }

    private IQueryable<OrganizationMembershipRead> ReadMemberships(IQueryable<OrganizationMembership> memberships) =>
        memberships.Select(membership => new OrganizationMembershipRead
        {
            Id = membership.Id,
            UserId = membership.UserId,
            OrganizationId = membership.OrganizationId,
            Status = membership.Status,
            Roles = MembershipRoleRows.Where(row => row.MembershipId == membership.Id).Select(row => row.Role).ToList(),
        });

    private void ConfigureMembershipRoleRows(ModelBuilder builder)
    {
        var roles = builder.Entity<MembershipRoleRow>();
        roles.ToTable("membership_roles", Schemas.Organizations);
        roles.HasKey(row => new { row.MembershipId, row.Role });
        roles.HasOne(row => row.Membership).WithMany().HasForeignKey(row => row.MembershipId)
            .OnDelete(DeleteBehavior.Cascade);
        roles.HasQueryFilter(QueryFilters.Organization, row => row.Membership.OrganizationId == CurrentOrganizationId);
    }

    private void SynchronizeMembershipRoles()
    {
        // desired state
        var memberships = ChangeTracker.Entries<OrganizationMembership>()
            .Where(entry => entry.State != EntityState.Deleted && entry.Entity.Roles.Count != 0)
            .ToList();
        if (memberships.Count == 0)
        {
            return;
        }

        // current state
        var trackedRows = ChangeTracker.Entries<MembershipRoleRow>()
            .Where(entry => entry.State != EntityState.Deleted)
            .Select(entry => entry.Entity)
            .ToLookup(row => row.MembershipId);

        foreach (var entry in memberships)
        {
            var membership = entry.Entity;
            var rows = trackedRows[membership.Id];
            var current = rows.Select(row => row.Role).ToHashSet();
            if (membership.Roles.SetEquals(current))
            {
                continue;
            }

            // Changing only a role can leave the membership row itself Unchanged, which skips the usual ownership check on that row.
            if (entry.State != EntityState.Added && membership.OrganizationId != CurrentOrganizationId)
            {
                throw new InvalidOperationException("Membership roles can only be saved for the organization of the request.");
            }

            MembershipRoleRows.RemoveRange(rows.Where(row => !membership.HasRole(row.Role)));
            MembershipRoleRows.AddRange(membership.Roles.Except(current).Select(role => new MembershipRoleRow(membership.Id, role)));
        }
    }

    private sealed class MembershipRoleRow(Guid membershipId, Role role)
    {
        public Guid MembershipId { get; private set; } = membershipId;
        public Role Role { get; private set; } = role;
        public OrganizationMembership Membership { get; private set; } = null!;
    }
}
