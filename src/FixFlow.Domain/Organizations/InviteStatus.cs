namespace FixFlow.Domain.Organizations;

/// <summary>The lifecycle states of an <see cref="Invite"/>.</summary>
public enum InviteStatus
{
    /// <summary>May be accepted before its deadline, or resent or revoked.</summary>
    Pending,

    /// <summary>The recipient accepted the invite.</summary>
    Accepted,

    /// <summary>The organization revoked the invite.</summary>
    Revoked,
}
