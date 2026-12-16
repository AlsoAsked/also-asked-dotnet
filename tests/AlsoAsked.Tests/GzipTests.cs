using System;
using System.IO;
using System.Text;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The gzip decoder's member framing: concatenation, trailing bytes and corrupt trailers.</summary>
public sealed class GzipTests
{
    [Fact]
    public void ConcatenatedMembersDecodeAsOneBody()
    {
        var body = Concat(TestClients.Gzip("hello "), TestClients.Gzip("world"));

        var decoded = Gzip.Decode(body, body.Length);

        Assert.Equal("hello world", Encoding.UTF8.GetString(decoded));
    }

    [Fact]
    public void TrailingBytesAfterACompleteMemberAreIgnored()
    {
        var member = TestClients.Gzip(TestClients.SearchJson);
        var body = Concat(member, new byte[] { 0, 0, 0, 0, 1, 2, 3 });

        var decoded = Gzip.Decode(body, body.Length);

        Assert.Equal(TestClients.SearchJson, Encoding.UTF8.GetString(decoded));
    }

    [Fact]
    public void TrailingBytesIgnoredOnlyAfterACompleteMember()
    {
        var body = TestClients.Gzip(TestClients.SearchJson);
        var wrongMagic = (byte[])body.Clone();
        wrongMagic[0] = 0;

        Assert.Throws<InvalidDataException>(() => Gzip.Decode(wrongMagic, wrongMagic.Length));
    }

    [Fact]
    public void ACorruptTrailerInASecondMemberFails()
    {
        var first = TestClients.Gzip("hello ");
        var second = TestClients.Gzip("world");
        second[second.Length - 6] ^= 0xFF;
        var body = Concat(first, second);

        Assert.Throws<InvalidDataException>(() => Gzip.Decode(body, body.Length));
    }

    [Fact]
    public void ACutShortMemberFails()
    {
        var member = TestClients.Gzip(TestClients.SearchJson);
        var body = new byte[member.Length - 8];
        Array.Copy(member, body, body.Length);

        Assert.Throws<InvalidDataException>(() => Gzip.Decode(body, body.Length));
    }

    private static byte[] Concat(byte[] first, byte[] second)
    {
        var combined = new byte[first.Length + second.Length];
        first.CopyTo(combined, 0);
        second.CopyTo(combined, first.Length);
        return combined;
    }
}
