using System.Buffers.Text;
using FixFlow.Application.Organizations;

namespace FixFlow.Application.Tests.Organizations;

public class InviteTokenTests
{
    [Fact]
    public void Issue_IndependentCalls_ReturnDistinctBase64UrlTokens()
    {
        var first = InviteToken.Issue();
        var firstValue = first.GetRawToken();
        var second = InviteToken.Issue();

        Assert.False(string.Equals(firstValue, second.GetRawToken(), StringComparison.Ordinal));
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.Equal(43, firstValue.Length);
        Assert.True(firstValue.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'));
        Assert.Equal(32, Base64Url.DecodeFromChars(firstValue).Length);
        Assert.Equal(InviteToken.ComputeHash(firstValue), first.Hash);
    }

    [Fact]
    public void ComputeHash_EncodedToken_HashesTheExactInput()
    {
        const string encoded = "__________________________________________8";
        const string expected = "225f7e75329dd45aa354975d73987319309393af3a4c6733bc13601a4f1b8796";

        Assert.Equal(expected, InviteToken.ComputeHash(encoded));
        Assert.NotEqual(expected, InviteToken.ComputeHash(encoded + "="));
    }

    [Fact]
    public void ToString_IssuedToken_OmitsTheRawValue()
    {
        var token = InviteToken.Issue();

        Assert.False(token.ToString()!.Contains(token.GetRawToken(), StringComparison.Ordinal));
    }
}
