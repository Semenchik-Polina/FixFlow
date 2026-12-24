using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace FixFlow.Application.Organizations;

/// <summary>A newly issued invite token for delivery and its digest for persistence.</summary>
public sealed class InviteToken
{
    private readonly string _value;

    private InviteToken(string value)
    {
        _value = value;
        Hash = ComputeHash(value);
    }

    /// <summary>The length of the lowercase hexadecimal SHA-256 digest.</summary>
    public const int HashLength = 64;

    /// <summary>Exposes the encoded token for delivery to the invitee.</summary>
    /// <returns>The raw Base64url token.</returns>
    public string GetRawToken() => _value;

    /// <summary>The digest to pass to the invite aggregate.</summary>
    public string Hash { get; }

    /// <summary>Issues a URL-safe token from 32 random bytes.</summary>
    /// <returns>A new token and its digest.</returns>
    public static InviteToken Issue() => new(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)));

    /// <summary>Hashes the exact UTF-8 bytes of the encoded token for issue and lookup.</summary>
    /// <param name="value">The encoded token.</param>
    /// <returns>The lowercase hexadecimal SHA-256 digest.</returns>
    public static string ComputeHash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
