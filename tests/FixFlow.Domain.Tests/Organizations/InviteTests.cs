using FixFlow.Domain.Organizations;
using NodaTime;
using NodaTime.Testing;

namespace FixFlow.Domain.Tests.Organizations;

public class InviteTests
{
    private const string Email = "invitee@example.test";
    private const string TokenHash = "fixture-a";
    private const string NewTokenHash = "fixture-b";

    private static readonly Instant _start = Instant.FromUtc(2026, 2, 1, 12, 0);

    [Fact]
    public void Create_ManagerGrantsMixedRoles_KeepsDetailsAndCountsDuplicatesOnce()
    {
        var clock = new FakeClock(_start);
        var unitId = Guid.CreateVersion7();
        var invite = Invite.Create(Email, [Role.Manager, Role.Tenant, Role.Technician, Role.Tenant], unitId,
            TokenHash, [Role.Manager, Role.Technician], clock.GetCurrentInstant());

        Assert.Equal(Email, invite.Email);
        Assert.Equal(unitId, invite.UnitId);
        Assert.Equal([Role.Tenant, Role.Technician, Role.Manager], RolesOf(invite));
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(InviteStatus.Pending, invite.Status);
        Assert.Equal(_start + Duration.FromHours(72), invite.ExpiresAt);
        Assert.Equal(Guid.Empty, invite.OrganizationId);
    }

    [Theory]
    [InlineData(new[] { Role.Admin })]
    [InlineData(new[] { Role.Manager, Role.Admin, Role.Tenant })]
    public void Create_AdminGrantsAllRoles(Role[] actorRoles)
    {
        var clock = new FakeClock(_start);
        var invite = Invite.Create(Email, [Role.Tenant, Role.Technician, Role.Manager, Role.Admin],
            Guid.CreateVersion7(), TokenHash, actorRoles, clock.GetCurrentInstant());

        Assert.Equal([Role.Tenant, Role.Technician, Role.Manager, Role.Admin], RolesOf(invite));
    }

    [Fact]
    public void Create_ManagerCannotGrantASetContainingAdmin()
    {
        var clock = new FakeClock(_start);

        Assert.Throws<DomainException>(() =>
            Invite.Create(Email, [Role.Manager, Role.Admin], null, TokenHash, [Role.Manager], clock.GetCurrentInstant()));
    }

    [Theory]
    [InlineData(new Role[0])]
    [InlineData(new[] { Role.Tenant })]
    [InlineData(new[] { Role.Technician })]
    [InlineData(new[] { Role.Tenant, Role.Technician })]
    public void Create_ActorWithoutManagerOrAdmin_CannotGrantRoles(Role[] actorRoles)
    {
        var clock = new FakeClock(_start);

        Assert.Throws<DomainException>(() =>
            Invite.Create(Email, [Role.Technician], null, TokenHash, actorRoles, clock.GetCurrentInstant()));
    }

    [Theory]
    [InlineData(new Role[0])]
    [InlineData(new[] { Role.Technician, (Role)42 })]
    public void Create_EmptyOrUndefinedRequestedRoles_Throws(Role[] roles)
    {
        var clock = new FakeClock(_start);

        Assert.Throws<DomainException>(() =>
            Invite.Create(Email, roles, null, TokenHash, [Role.Admin], clock.GetCurrentInstant()));
    }

    [Theory]
    [InlineData("", TokenHash)]
    [InlineData(Email, " ")]
    public void Create_MissingEmailOrHash_Throws(string email, string tokenHash)
    {
        var clock = new FakeClock(_start);

        Assert.Throws<DomainException>(() =>
            Invite.Create(email, [Role.Technician], null, tokenHash, [Role.Admin], clock.GetCurrentInstant()));
    }

    [Theory]
    [InlineData(new[] { Role.Tenant })]
    [InlineData(new[] { Role.Tenant, Role.Technician })]
    public void Create_GrantIncludesTenant_RequiresOneNonemptyUnit(Role[] roles)
    {
        var clock = new FakeClock(_start);
        var now = clock.GetCurrentInstant();
        var unitId = Guid.CreateVersion7();

        Assert.Throws<DomainException>(() => Invite.Create(Email, roles, null, TokenHash, [Role.Manager], now));
        Assert.Throws<DomainException>(() => Invite.Create(Email, roles, Guid.Empty, TokenHash, [Role.Manager], now));
        Assert.Equal(unitId, Invite.Create(Email, roles, unitId, TokenHash, [Role.Manager], now).UnitId);
    }

    [Theory]
    [InlineData(new[] { Role.Technician })]
    [InlineData(new[] { Role.Technician, Role.Manager })]
    public void Create_GrantOmitsTenant_RequiresNoUnit(Role[] roles)
    {
        var clock = new FakeClock(_start);
        var now = clock.GetCurrentInstant();

        Assert.Null(Invite.Create(Email, roles, null, TokenHash, [Role.Manager], now).UnitId);
        Assert.Throws<DomainException>(() => Invite.Create(Email, roles, Guid.Empty, TokenHash, [Role.Manager], now));
        Assert.Throws<DomainException>(() =>
            Invite.Create(Email, roles, Guid.CreateVersion7(), TokenHash, [Role.Manager], now));
    }

    [Theory]
    [InlineData(2, 1, 0, -1)]
    [InlineData(2, 1, 0, 0)]
    [InlineData(2, 1, 0, 1)]
    [InlineData(3, 7, 1, -1)]
    [InlineData(3, 7, 1, 0)]
    [InlineData(3, 7, 1, 1)]
    [InlineData(10, 31, -1, -1)]
    [InlineData(10, 31, -1, 0)]
    [InlineData(10, 31, -1, 1)]
    public void Accept_AtExpiryBoundary_UsesElapsedHours(
        int month, int day, int offsetChangeHours, int nanosecondsFromExpiry)
    {
        var zone = DateTimeZoneProviders.Tzdb["America/New_York"];
        var start = Instant.FromUtc(2026, month, day, 12, 0);
        var clock = new FakeClock(start);
        var invite = Issue(clock);
        var lifetime = Duration.FromHours(72);
        var deadline = start + lifetime;

        Assert.Equal(offsetChangeHours * 3600, zone.GetUtcOffset(deadline).Seconds - zone.GetUtcOffset(start).Seconds);
        Assert.Equal(deadline, invite.ExpiresAt);
        clock.Advance(lifetime + Duration.FromNanoseconds(nanosecondsFromExpiry));

        if (nanosecondsFromExpiry < 0)
        {
            invite.Accept(TokenHash, clock.GetCurrentInstant());
            Assert.Equal(InviteStatus.Accepted, invite.Status);
        }
        else
        {
            Assert.Throws<DomainException>(() => invite.Accept(TokenHash, clock.GetCurrentInstant()));
            Assert.Equal(InviteStatus.Pending, invite.Status);
        }

        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(deadline, invite.ExpiresAt);
    }

    [Fact]
    public void Accept_WrongHash_LeavesInvitePending()
    {
        var clock = new FakeClock(_start);
        var invite = Issue(clock);
        var deadline = invite.ExpiresAt;

        Assert.Throws<DomainException>(() => invite.Accept(NewTokenHash, clock.GetCurrentInstant()));

        Assert.Equal(InviteStatus.Pending, invite.Status);
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(deadline, invite.ExpiresAt);
        invite.Accept(TokenHash, clock.GetCurrentInstant());
        Assert.Equal(InviteStatus.Accepted, invite.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(73)]
    public void Revoke_PendingInvite_KeepsHashAndDeadline(int elapsedHours)
    {
        var clock = new FakeClock(_start);
        var invite = Issue(clock);
        clock.Advance(Duration.FromHours(elapsedHours));

        invite.Revoke();

        Assert.Equal(InviteStatus.Revoked, invite.Status);
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(_start + Duration.FromHours(72), invite.ExpiresAt);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(73)]
    public void Resend_PendingInvite_RotatesHashAndResetsLifetime(int elapsedHours)
    {
        var clock = new FakeClock(_start);
        var unitId = Guid.CreateVersion7();
        var invite = Invite.Create(Email, [Role.Tenant, Role.Technician], unitId, TokenHash,
            [Role.Manager], clock.GetCurrentInstant());
        var inviteId = invite.Id;
        clock.Advance(Duration.FromHours(elapsedHours));

        invite.Resend(NewTokenHash, [Role.Manager], clock.GetCurrentInstant());

        Assert.Equal(inviteId, invite.Id);
        Assert.Equal(Email, invite.Email);
        Assert.Equal(unitId, invite.UnitId);
        Assert.Equal([Role.Tenant, Role.Technician], RolesOf(invite));
        Assert.Equal(InviteStatus.Pending, invite.Status);
        Assert.Equal(NewTokenHash, invite.TokenHash);
        Assert.Equal(clock.GetCurrentInstant() + Duration.FromHours(72), invite.ExpiresAt);
        Assert.Throws<DomainException>(() => invite.Accept(TokenHash, clock.GetCurrentInstant()));

        clock.Advance(Duration.FromHours(72) - Duration.FromNanoseconds(1));
        invite.Accept(NewTokenHash, clock.GetCurrentInstant());
        Assert.Equal(InviteStatus.Accepted, invite.Status);
    }

    [Theory]
    [InlineData(TokenHash)]
    [InlineData(" ")]
    public void Resend_InvalidReplacementHash_LeavesInviteUnchanged(string replacement)
    {
        var clock = new FakeClock(_start);
        var invite = Issue(clock);
        clock.Advance(Duration.FromHours(1));

        Assert.Throws<DomainException>(() => invite.Resend(replacement, [Role.Manager], clock.GetCurrentInstant()));

        Assert.Equal(InviteStatus.Pending, invite.Status);
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(_start + Duration.FromHours(72), invite.ExpiresAt);
    }

    [Fact]
    public void Resend_RequiresAuthorityToGrantTheWholeRoleSet()
    {
        var clock = new FakeClock(_start);
        var invite = Invite.Create(Email, [Role.Technician, Role.Admin], null, TokenHash,
            [Role.Admin], clock.GetCurrentInstant());
        clock.Advance(Duration.FromHours(1));
        var now = clock.GetCurrentInstant();

        Assert.Throws<DomainException>(() => invite.Resend(NewTokenHash, [Role.Manager, Role.Technician], now));
        Assert.Throws<DomainException>(() => invite.Resend(NewTokenHash, [Role.Technician], now));
        Assert.Equal(InviteStatus.Pending, invite.Status);
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(_start + Duration.FromHours(72), invite.ExpiresAt);

        invite.Resend(NewTokenHash, [Role.Admin], now);
        Assert.Equal(NewTokenHash, invite.TokenHash);
        Assert.Equal(now + Duration.FromHours(72), invite.ExpiresAt);
    }

    [Theory]
    [InlineData(InviteStatus.Accepted)]
    [InlineData(InviteStatus.Revoked)]
    public void TerminalInvite_RejectsEveryTransitionAndKeepsItsHash(InviteStatus terminalStatus)
    {
        var clock = new FakeClock(_start);
        var invite = Issue(clock);
        if (terminalStatus == InviteStatus.Accepted)
        {
            invite.Accept(TokenHash, clock.GetCurrentInstant());
        }
        else
        {
            invite.Revoke();
        }

        clock.Advance(Duration.FromHours(1));
        var now = clock.GetCurrentInstant();

        Assert.Throws<DomainException>(() => invite.Accept(TokenHash, now));
        Assert.Throws<DomainException>(invite.Revoke);
        Assert.Throws<DomainException>(() => invite.Resend(NewTokenHash, [Role.Admin], now));

        Assert.Equal(terminalStatus, invite.Status);
        Assert.Equal(TokenHash, invite.TokenHash);
        Assert.Equal(_start + Duration.FromHours(72), invite.ExpiresAt);
    }

    private static Invite Issue(FakeClock clock) =>
        Invite.Create(Email, [Role.Technician], null, TokenHash, [Role.Manager], clock.GetCurrentInstant());

    private static Role[] RolesOf(Invite invite) => [.. invite.Roles.Order()];
}
