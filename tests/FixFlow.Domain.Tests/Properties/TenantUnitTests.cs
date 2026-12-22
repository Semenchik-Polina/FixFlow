using FixFlow.Domain.Organizations;
using FixFlow.Domain.Properties;
using NodaTime;

namespace FixFlow.Domain.Tests.Properties;

public class TenantUnitTests
{
    private static readonly Instant _now = Instant.FromUtc(2026, 2, 1, 12, 0);

    [Theory]
    [InlineData(new[] { Role.Tenant })]
    [InlineData(new[] { Role.Tenant, Role.Technician })]
    public void Create_ActiveTenantMembershipBeforeFirstSave_LinksToUnit(Role[] roles)
    {
        var membership = NewMembership(roles);
        var unit = NewUnit();
        // Simulate loading an existing unit while the new membership still awaits the ownership stamp.
        SetOrganization(unit, Guid.CreateVersion7());
        Assert.Equal(Guid.Empty, membership.OrganizationId);

        var link = TenantUnit.Create(membership, unit);

        Assert.Equal(membership.Id, link.MembershipId);
        Assert.Equal(unit.Id, link.UnitId);
        Assert.Equal(Guid.Empty, link.OrganizationId);
        Assert.Equal(7, link.Id.Version);
        Assert.Null(link.DeletedAt);
    }

    [Fact]
    public void Create_MembershipWithoutTenant_Throws() =>
        Assert.Throws<DomainException>(() => TenantUnit.Create(NewMembership([Role.Admin, Role.Technician]), NewUnit()));

    [Fact]
    public void Create_SuspendedTenant_Throws()
    {
        var membership = NewMembership([Role.Tenant]);
        membership.Suspend();

        Assert.Throws<DomainException>(() => TenantUnit.Create(membership, NewUnit()));
    }

    [Fact]
    public void Create_ArchivedUnit_Throws()
    {
        var unit = NewUnit();
        unit.Archive(_now);

        Assert.Throws<DomainException>(() => TenantUnit.Create(NewMembership([Role.Tenant]), unit));
    }

    [Fact]
    public void Create_ReferencesInDifferentOrganizations_Throws()
    {
        var membership = NewMembership([Role.Tenant]);
        var unit = NewUnit();
        SetOrganization(membership, Guid.CreateVersion7());
        SetOrganization(unit, Guid.CreateVersion7());

        Assert.Throws<DomainException>(() => TenantUnit.Create(membership, unit));
    }

    [Fact]
    public void Create_ReferencesInSameOrganization_LinksMembershipToUnit()
    {
        var membership = NewMembership([Role.Tenant]);
        var unit = NewUnit();
        var organizationId = Guid.CreateVersion7();
        SetOrganization(membership, organizationId);
        SetOrganization(unit, organizationId);

        var link = TenantUnit.Create(membership, unit);

        Assert.Equal(membership.Id, link.MembershipId);
        Assert.Equal(unit.Id, link.UnitId);
    }

    [Fact]
    public void Create_NullReference_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => TenantUnit.Create(null!, NewUnit()));
        Assert.Throws<ArgumentNullException>(() => TenantUnit.Create(NewMembership([Role.Tenant]), null!));
    }

    [Fact]
    public void Unlink_RecordsFirstRemoval()
    {
        var link = TenantUnit.Create(NewMembership([Role.Tenant]), NewUnit());

        link.Unlink(_now);

        Assert.Equal(_now, link.DeletedAt);
        Assert.Throws<DomainException>(() => link.Unlink(_now + Duration.FromHours(1)));
        Assert.Equal(_now, link.DeletedAt);
    }

    private static OrganizationMembership NewMembership(Role[] roles) =>
        OrganizationMembership.Create(Guid.CreateVersion7(), roles, _now);

    private static Unit NewUnit() => Unit.Create(Guid.CreateVersion7(), "4B");

    private static void SetOrganization(IOrganizationOwned entity, Guid organizationId) =>
        entity.GetType().GetProperty(nameof(IOrganizationOwned.OrganizationId))!.SetValue(entity, organizationId);
}
