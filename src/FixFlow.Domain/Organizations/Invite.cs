using System.Collections.Frozen;
using NodaTime;

namespace FixFlow.Domain.Organizations;

/// <summary>An invitation to join one organization with a fixed set of roles and an optional tenant unit.</summary>
public sealed class Invite : AggregateRoot, IOrganizationOwned, IAuditable
{
    private static readonly Duration _lifetime = Duration.FromHours(72);

    // For EF Core, and for Create
    private Invite()
    {
        Email = "";
        TokenHash = "";
    }

    /// <summary>The invited email address.</summary>
    public string Email { get; private set; }

    /// <summary>The unit to link at acceptance when the invitation grants Tenant.</summary>
    public Guid? UnitId { get; private set; }

    /// <summary>The digest of the current invite token.</summary>
    public string TokenHash { get; private set; }

    /// <summary>The exclusive deadline for accepting the current token.</summary>
    public Instant ExpiresAt { get; private set; }

    /// <summary>The persisted lifecycle state. A pending invite can pass its deadline.</summary>
    public InviteStatus Status { get; private set; }

    /// <summary>The roles granted at acceptance, without duplicates.</summary>
    public IReadOnlySet<Role> Roles { get; private set; } = FrozenSet<Role>.Empty;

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

    /// <summary>Issues a pending invite. Persistence assigns its organization from the current scope.</summary>
    /// <param name="email">The validated address to invite.</param>
    /// <param name="roles">The roles to grant. Duplicates count once.</param>
    /// <param name="unitId">A unit in the same organization, required exactly when granting Tenant.</param>
    /// <param name="tokenHash">The digest of the issued token.</param>
    /// <param name="actorRoles">The sender's roles in the organization.</param>
    /// <param name="now">The issue time from the application's clock.</param>
    /// <returns>The new pending invite.</returns>
    /// <exception cref="DomainException">The invite's details or requested grants are invalid.</exception>
    public static Invite Create(
        string email, IEnumerable<Role> roles, Guid? unitId, string tokenHash, IEnumerable<Role> actorRoles, Instant now)
    {
        var requested = ValidateRoles(roles);

        EnsureCanGrant(actorRoles, requested.Contains(Role.Admin));

        if (requested.Contains(Role.Tenant))
        {
            if (unitId is null || unitId == Guid.Empty)
            {
                throw new DomainException("An invite that grants Tenant requires a unit.");
            }
        }
        else if (unitId is not null)
        {
            throw new DomainException("Only an invite that grants Tenant can specify a unit.");
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            throw new DomainException("An invite needs an email address.");
        }

        EnsureTokenHash(tokenHash);

        return new Invite
        {
            Email = email,
            UnitId = unitId,
            TokenHash = tokenHash,
            ExpiresAt = now + _lifetime,
            Status = InviteStatus.Pending,
            Roles = requested,
        };
    }

    /// <summary>Accepts a pending invite before its deadline with the current token digest.</summary>
    /// <param name="tokenHash">The digest computed from the presented token.</param>
    /// <param name="now">The acceptance time from the application's clock.</param>
    /// <exception cref="DomainException">The invite is terminal, the deadline has passed, or the digest differs.</exception>
    public void Accept(string tokenHash, Instant now)
    {
        EnsurePending();
        if (now >= ExpiresAt)
        {
            throw new DomainException("This invite has expired.");
        }

        if (!string.Equals(TokenHash, tokenHash, StringComparison.Ordinal))
        {
            throw new DomainException("The token does not match this invite.");
        }

        Status = InviteStatus.Accepted;
    }

    /// <summary>Revokes a pending invite, including one past its deadline.</summary>
    /// <exception cref="DomainException">The invite is terminal.</exception>
    public void Revoke()
    {
        EnsurePending();
        Status = InviteStatus.Revoked;
    }

    /// <summary>Rotates a pending invite's token and starts a fresh 72-hour window, even after expiry.</summary>
    /// <param name="tokenHash">The digest of a newly issued token.</param>
    /// <param name="actorRoles">The sender's current roles in the organization.</param>
    /// <param name="now">The reissue time from the application's clock.</param>
    /// <exception cref="DomainException">The invite is terminal, the grants are unauthorized, or the digest is invalid.</exception>
    public void Resend(string tokenHash, IEnumerable<Role> actorRoles, Instant now)
    {
        EnsurePending();
        EnsureCanGrant(actorRoles, Roles.Contains(Role.Admin));
        EnsureTokenHash(tokenHash);

        if (string.Equals(TokenHash, tokenHash, StringComparison.Ordinal))
        {
            throw new DomainException("Resending an invite requires a new token.");
        }

        ExpiresAt = now + _lifetime;
        TokenHash = tokenHash;
    }

    // Materialization restores the originally granted roles without making a domain change.
    internal void RestoreRoles(IEnumerable<Role> roles) => Roles = ValidateRoles(roles);

    private static FrozenSet<Role> ValidateRoles(IEnumerable<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var requested = roles.ToFrozenSet();
        if (requested.Count == 0 || requested.Any(role => !Enum.IsDefined(role)))
        {
            throw new DomainException("An invite needs at least one valid role and can only grant valid roles.");
        }

        return requested;
    }

    private void EnsurePending()
    {
        if (Status != InviteStatus.Pending)
        {
            throw new DomainException("This invite is no longer pending.");
        }
    }

    private static void EnsureCanGrant(IEnumerable<Role> actorRoles, bool grantsAdmin)
    {
        ArgumentNullException.ThrowIfNull(actorRoles);

        var sender = actorRoles.ToHashSet();
        if (!sender.Contains(Role.Admin) && (grantsAdmin || !sender.Contains(Role.Manager)))
        {
            throw new DomainException("You cannot grant all the roles on this invite.");
        }
    }

    private static void EnsureTokenHash(string tokenHash)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            throw new DomainException("An invite needs a token digest.");
        }
    }
}
