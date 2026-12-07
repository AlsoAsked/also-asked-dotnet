using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace AlsoAsked.Tests;

// Each call must bind to one overload without a cast (triage C2): ASP.NET Core's request headers to the generic
// overload, plain string-valued dictionaries to the string overload. An ambiguity fails the build (CS0121).
public sealed class WebhooksOverloadTests
{
    private const string SigningKey = "whsec_example";

    private static readonly byte[] Body = "{}"u8.ToArray();

    [Fact]
    public void VerifyTakesAspNetCoreRequestHeaders()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-AlsoAsked-Signature"] = "t=0,v1=0";

        Assert.Throws<NotImplementedException>(() =>
            Webhooks.Verify(Body, context.Request.Headers, SigningKey)
        );
    }

    [Fact]
    public void VerifyTakesAHeaderDictionary()
    {
        IHeaderDictionary headers = new HeaderDictionary
        {
            ["X-AlsoAsked-Signature"] = new StringValues("t=0,v1=0"),
        };

        Assert.Throws<NotImplementedException>(() => Webhooks.Verify(Body, headers, SigningKey));
    }

    [Fact]
    public void VerifyTakesAStringDictionary()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-AlsoAsked-Signature"] = "t=0,v1=0",
        };

        Assert.Throws<NotImplementedException>(() => Webhooks.Verify(Body, headers, SigningKey));
    }

    [Fact]
    public void VerifyTakesAReadOnlyStringDictionary()
    {
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase
        );

        Assert.Throws<NotImplementedException>(() => Webhooks.Verify(Body, headers, SigningKey));
    }

    [Fact]
    public void VerifyTakesMultiValuedDictionaries()
    {
        var arrays = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var lists = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        Assert.Throws<NotImplementedException>(() => Webhooks.Verify(Body, arrays, SigningKey));
        Assert.Throws<NotImplementedException>(() => Webhooks.Verify(Body, lists, SigningKey));
    }

    [Fact]
    public async Task VerifyAsyncTakesAspNetCoreRequestHeaders()
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Body);

        await Assert.ThrowsAsync<NotImplementedException>(() =>
            Webhooks.VerifyAsync(
                context.Request.Body,
                context.Request.Headers,
                SigningKey,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task VerifyAsyncTakesAStringDictionary()
    {
        using var body = new MemoryStream(Body);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<NotImplementedException>(() =>
            Webhooks.VerifyAsync(
                body,
                headers,
                SigningKey,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
    }
}
