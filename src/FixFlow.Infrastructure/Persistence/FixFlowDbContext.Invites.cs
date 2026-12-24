using FixFlow.Application.Persistence;
using FixFlow.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Infrastructure.Persistence;

public partial class FixFlowDbContext
{
    private DbSet<Invite> InviteEntities => Set<Invite>();
    private DbSet<InviteRoleRow> InviteRoleRows => Set<InviteRoleRow>();

    /// <inheritdoc />
    public IQueryable<InviteRead> Invites => InviteEntities.AsNoTracking().Select(invite => new InviteRead
    {
        Id = invite.Id,
        OrganizationId = invite.OrganizationId,
        Email = invite.Email,
        UnitId = invite.UnitId,
        ExpiresAt = invite.ExpiresAt,
        CreatedAt = invite.CreatedAt,
        Status = invite.Status,
        Roles = InviteRoleRows.Where(row => row.InviteId == invite.Id).Select(row => row.Role).ToList(),
    });

    /// <inheritdoc />
    public void AddInvite(Invite invite)
    {
        InviteEntities.Add(invite);
        InviteRoleRows.AddRange(invite.Roles.Select(role => new InviteRoleRow(invite.Id, role)));
    }

    /// <inheritdoc />
    public async Task<Invite?> FindInviteAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await InviteEntities.AsTracking().Where(invite => invite.Id == id)
            .Select(invite => new
            {
                Invite = invite,
                Roles = InviteRoleRows.Where(row => row.InviteId == invite.Id).Select(row => row.Role).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return null;
        }

        if (result.Invite.Roles.Count == 0)
        {
            result.Invite.RestoreRoles(result.Roles);
        }

        return result.Invite;
    }

    private void ConfigureInviteRoleRows(ModelBuilder builder)
    {
        var roles = builder.Entity<InviteRoleRow>();
        roles.ToTable("invite_roles", Schemas.Organizations);
        roles.HasKey(row => new { row.InviteId, row.Role });
        roles.HasOne(row => row.Invite).WithMany().HasForeignKey(row => row.InviteId)
            .OnDelete(DeleteBehavior.Cascade);
        roles.HasQueryFilter(QueryFilters.Organization, row => row.Invite.OrganizationId == CurrentOrganizationId);
    }

    private sealed class InviteRoleRow(Guid inviteId, Role role)
    {
        public Guid InviteId { get; private set; } = inviteId;
        public Role Role { get; private set; } = role;
        public Invite Invite { get; private set; } = null!;
    }
}
