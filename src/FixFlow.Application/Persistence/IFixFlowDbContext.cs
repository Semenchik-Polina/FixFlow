using FixFlow.Application.Identity;
using FixFlow.Domain.Organizations;
using FixFlow.Domain.Properties;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace FixFlow.Application.Persistence;

/// <summary>
/// The database as handlers see it (plan P13): no repositories, just the DbContext behind an interface, because
/// Application can't reference Infrastructure. Each module adds its <c>DbSet</c>s here as it lands.
/// <see cref="SaveChangesAsync"/> also dispatches the domain events (ADR 0005), and turns a stale row version into
/// <see cref="Errors.ConcurrencyConflictException"/> and a unique violation into
/// <see cref="Errors.UniqueConstraintViolationException"/>.
/// </summary>
/// <remarks>
/// Every set here is organization-owned, or global by design and on a short list (plan P22). There is no set of
/// <see cref="Identity.User"/>: users have no organization filter, so they are reached through queries scoped to the
/// organization, or to the caller (<see cref="OwnAccount"/>). Every query that isn't a set is on a named list with its
/// reason. A model test checks both.
/// </remarks>
public interface IFixFlowDbContext
{
    /// <summary>Every organization: they are the boundary, found by slug before any organization context exists.</summary>
    DbSet<Organization> Organizations { get; }

    /// <summary>The request's organization's memberships and their roles, for reads.</summary>
    IQueryable<OrganizationMembershipRead> OrganizationMemberships { get; }

    /// <summary>The request's organization's properties that aren't archived (organization and soft-delete filters).</summary>
    DbSet<Property> Properties { get; }

    /// <summary>
    /// The request's organization's units that aren't archived (organization and soft-delete filters). The filters
    /// don't look at the property: a unit of an archived property stays visible, so load the property first.
    /// </summary>
    DbSet<Unit> Units { get; }

    /// <summary>The caller's own account: one row when signed in, none for an anonymous caller.</summary>
    IQueryable<User> OwnAccount { get; }

    /// <summary>
    /// The caller's own memberships in every organization, active or not, each with its roles; none for an anonymous
    /// caller. The one query without the organization filter: a user's memberships decide which organizations they
    /// may enter, so they are read before any organization context exists (<c>/me</c>, T1.5). EF Core turns the
    /// filter off for the whole query, so join it to <see cref="Organizations"/> and its own roles only: any
    /// organization-owned set joined in would be read across every organization.
    /// </summary>
    IQueryable<OrganizationMembershipRead> OwnMemberships { get; }

    /// <summary>Tracks a new membership and its roles for insertion in the current organization.</summary>
    void AddOrganizationMembership(OrganizationMembership membership);

    /// <summary>Loads a membership with its roles for changes in the current organization.</summary>
    Task<OrganizationMembership?> FindOrganizationMembershipAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>For a command that saves more than once in one transaction (<c>BeginTransactionAsync</c>).</summary>
    DatabaseFacade Database { get; }

    /// <summary>Once a save throws, the unit of work is over: saving again throws. Retry in a new request.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
