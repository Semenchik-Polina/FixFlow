using FixFlow.API.IntegrationTests.Fixtures;
using FixFlow.API.IntegrationTests.Persistence.TestModel;
using FixFlow.Application.Identity;
using FixFlow.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.API.IntegrationTests.Persistence;

public class OrganizationPersistenceTests(FixFlowApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Membership_SavedWithRoles_RoundTrips()
    {
        var (organization, user) = await CreateOrganizationAndUserAsync();
        var member = TestCurrentUser.InOrganization(organization);

        var membership = await SaveMembershipAsync(member, user, Role.Manager, Role.Technician);

        await using var reader = api.Persistence.CreateScope(member);
        var saved = await reader.Db.OrganizationMemberships.SingleAsync(m => m.Id == membership.Id, _ct);
        Assert.Equal(organization.Id, saved.OrganizationId);
        Assert.Equal(user.Id, saved.UserId);
        Assert.Equal(MembershipStatus.Active, saved.Status);
        Assert.Equal([Role.Technician, Role.Manager], saved.Roles.Order());
    }

    [Fact]
    public async Task ChangeRoles_RemoveKeepAndAdd_Persists()
    {
        var (organization, user) = await CreateOrganizationAndUserAsync();
        var member = TestCurrentUser.InOrganization(organization);
        var membership = await SaveMembershipAsync(member, user, Role.Manager, Role.Technician);

        await using (var scope = api.Persistence.CreateScope(member))
        {
            var saved = Assert.IsType<OrganizationMembership>(await scope.Db.FindOrganizationMembershipAsync(membership.Id, _ct));
            Assert.Equal([Role.Technician, Role.Manager], saved.Roles.Order());
            saved.ChangeRoles([Role.Technician, Role.Admin]);
            Assert.Same(saved, await scope.Db.FindOrganizationMembershipAsync(membership.Id, _ct));
            Assert.Equal([Role.Technician, Role.Admin], saved.Roles.Order());
            await scope.Db.SaveChangesAsync(_ct);
        }

        await using var reader = api.Persistence.CreateScope(member);
        var roles = await reader.Db.OrganizationMemberships
            .Where(m => m.Id == membership.Id)
            .Select(m => m.Roles)
            .SingleAsync(_ct);
        Assert.Equal([Role.Technician, Role.Admin], roles.Order());
    }

    [Fact]
    public async Task Membership_OfAnotherOrganization_IsInvisible()
    {
        var (organization, user) = await CreateOrganizationAndUserAsync();
        var membership = await SaveMembershipAsync(TestCurrentUser.InOrganization(organization), user, Role.Admin);

        Assert.False(await MembershipExistsAsync(TestCurrentUser.InNewOrganization(), membership.Id));
        Assert.False(await MembershipExistsAsync(TestCurrentUser.WithoutOrganization(), membership.Id));
    }

    [Fact]
    public async Task ChangeRoles_OfMembershipAttachedInAnotherOrganization_Throws()
    {
        var (organization, user) = await CreateOrganizationAndUserAsync();
        var owner = TestCurrentUser.InOrganization(organization);
        var membership = await SaveMembershipAsync(owner, user, Role.Admin);

        await using (var scope = api.Persistence.CreateScope(TestCurrentUser.InNewOrganization()))
        {
            scope.Db.Attach(membership);
            membership.ChangeRoles([Role.Tenant]);

            await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Db.SaveChangesAsync(_ct));
        }

        await using var reader = api.Persistence.CreateScope(owner);
        var saved = await reader.Db.OrganizationMemberships.SingleAsync(m => m.Id == membership.Id, _ct);
        Assert.Equal([Role.Admin], saved.Roles);
    }

    [Fact]
    public async Task Organization_SlugTaken_ViolatesUniqueIndex()
    {
        var slug = TestData.OrganizationSlug();
        await api.Persistence.SaveOrganizationAsync(slug);

        await using var scope = api.Persistence.CreateScope(TestCurrentUser.WithoutOrganization());
        scope.Db.Organizations.Add(Organization.Create(TestData.Name("Org"), slug));

        await DatabaseAssertions.AssertUniqueViolationAsync(
            "ix_organizations_slug", () => scope.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Membership_SecondForSameUserAndOrganization_ViolatesUniqueIndex()
    {
        var (organization, user) = await CreateOrganizationAndUserAsync();
        var member = TestCurrentUser.InOrganization(organization);
        await SaveMembershipAsync(member, user, Role.Tenant);

        await using var scope = api.Persistence.CreateScope(member);
        scope.Db.AddOrganizationMembership(
            OrganizationMembership.Create(user.Id, [Role.Technician], FixFlowApiFactory.SharedNow));

        await DatabaseAssertions.AssertUniqueViolationAsync(
            "ix_organization_memberships_user_id_organization_id", () => scope.Db.SaveChangesAsync(_ct));
    }

    private async Task<(Organization Organization, User User)> CreateOrganizationAndUserAsync()
    {
        var organization = await api.Persistence.SaveOrganizationAsync();

        // Neither is organization-owned, so no organization context is needed
        await using var scope = api.Persistence.CreateScope(TestCurrentUser.WithoutOrganization());
        var user = new User(TestData.Email(), "Test", "User");
        scope.Db.Users.Add(user);
        await scope.Db.SaveChangesAsync(_ct);

        return (organization, user);
    }

    private async Task<OrganizationMembership> SaveMembershipAsync(
        TestCurrentUser member, User user, params Role[] roles)
    {
        await using var scope = api.Persistence.CreateScope(member);
        var membership = OrganizationMembership.Create(user.Id, roles, FixFlowApiFactory.SharedNow);
        scope.Db.AddOrganizationMembership(membership);
        await scope.Db.SaveChangesAsync(_ct);
        return membership;
    }

    private async Task<bool> MembershipExistsAsync(TestCurrentUser caller, Guid membershipId)
    {
        await using var scope = api.Persistence.CreateScope(caller);
        return await scope.Db.OrganizationMemberships.AnyAsync(m => m.Id == membershipId, _ct);
    }
}
