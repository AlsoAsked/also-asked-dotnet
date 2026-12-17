using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AlsoAsked.Testing;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The API key appears in no string form of the client or of any error, its cause chain included.</summary>
public sealed class SecretFormsTests
{
    public static TheoryData<string> Failures() =>
        [
            "authentication",
            "not-found",
            "validation",
            "rate-limit",
            "server",
            "html-gateway",
            "redirect",
            "connection",
            "timeout",
            "outcome-unknown",
            "invalid-argument",
            "configuration-key",
            "configuration-url",
            "wait-timeout",
            "insufficient-plan",
            "insufficient-credits",
            "bad-request",
            "unknown-endpoint",
            "method-not-allowed",
            "key-mismatch",
            "search-deleted",
            "webhook-verification",
            "webhook-malformed",
            "webhook-too-large",
        ];

    private static HttpResponseMessage Status(HttpStatusCode status, string body) =>
        TestClients.Json(status, body, ("X-Request-Id", "req_1"));

    private static async Task<Exception> FailAsync(string name)
    {
        switch (name)
        {
            case "configuration-key":
                return Assert.Throws<ConfigurationException>(() =>
                    new AlsoAskedClient(TestClients.ApiKey + " ")
                );
            case "configuration-url":
                return Assert.Throws<ConfigurationException>(() =>
                    new AlsoAskedClient(
                        TestClients.ApiKey,
                        new AlsoAskedClientOptions { BaseUrl = new Uri("http://example.test/v1.1") }
                    )
                );
            case "webhook-verification":
                return Assert.Throws<WebhookVerificationException>(() =>
                    Webhooks.Verify(
                        WebhookSigner.SampleBody.Span,
                        new Dictionary<string, string>(),
                        new string('a', 96)
                    )
                );
            case "webhook-malformed":
                return Assert.Throws<WebhookMalformedBodyException>(() =>
                    Webhooks.Verify(
                        "[]"u8,
                        WebhookSigner.SignWebhookForTesting(
                            "[]"u8,
                            new string('a', 96),
                            DateTimeOffset.UtcNow
                        ),
                        new string('a', 96)
                    )
                );
            case "webhook-too-large":
                var key = new string('a', 96);
                var body = new byte[16];
                var signed = WebhookSigner.SignWebhookForTesting(body, key, DateTimeOffset.UtcNow);
                return await Assert.ThrowsAsync<WebhookBodyTooLargeException>(() =>
                    Webhooks.VerifyAsync(
                        new MemoryStream(body),
                        new Dictionary<string, string>
                        {
                            ["X-AlsoAsked-Signature"] = signed["x-alsoasked-signature"][0],
                            ["X-AlsoAsked-Timestamp"] = signed["x-alsoasked-timestamp"][0],
                        },
                        key,
                        maxBodyBytes: 8
                    )
                );
            default:
                break;
        }

        using var handler = new StubHandler(
            (request, _) =>
                name switch
                {
                    "authentication" => Task.FromResult(
                        Status(
                            HttpStatusCode.Forbidden,
                            """{"status":"invalid_api_key","message":"The API key provided is invalid."}"""
                        )
                    ),
                    "insufficient-plan" => Task.FromResult(
                        Status(
                            HttpStatusCode.Forbidden,
                            """{"status":"insufficient_plan","message":"Upgrade."}"""
                        )
                    ),
                    "insufficient-credits" => Task.FromResult(
                        Status(
                            HttpStatusCode.PaymentRequired,
                            """{"status":"insufficient_credits","message":"No credits."}"""
                        )
                    ),
                    "bad-request" => Task.FromResult(
                        Status(
                            HttpStatusCode.BadRequest,
                            """{"status":"invalid_body","message":"Bad body."}"""
                        )
                    ),
                    "unknown-endpoint" => Task.FromResult(
                        Status(
                            HttpStatusCode.NotFound,
                            """{"status":"unknown_endpoint","message":"No such endpoint."}"""
                        )
                    ),
                    "method-not-allowed" => Task.FromResult(
                        Status(
                            HttpStatusCode.MethodNotAllowed,
                            """{"status":"method_not_allowed","message":"Not allowed."}"""
                        )
                    ),
                    "key-mismatch" => Task.FromResult(
                        Status(
                            (HttpStatusCode)422,
                            """{"status":"idempotency_key_mismatch","message":"Different search."}"""
                        )
                    ),
                    "search-deleted" => Task.FromResult(
                        Status(
                            HttpStatusCode.OK,
                            TestClients.RunningSearchJson.Replace(
                                "\"deleted\":false",
                                "\"deleted\":true",
                                StringComparison.Ordinal
                            )
                        )
                    ),
                    "not-found" => Task.FromResult(
                        Status(
                            HttpStatusCode.NotFound,
                            """{"status":"not_found","message":"No such search."}"""
                        )
                    ),
                    "validation" => Task.FromResult(
                        Status(
                            (HttpStatusCode)422,
                            """{"status":"validation_error","message":"bad","errors":[{"field":"count","message":"too big"}]}"""
                        )
                    ),
                    "rate-limit" => Task.FromResult(
                        Status(
                            (HttpStatusCode)429,
                            """{"status":"rate_limit_exceeded","message":"slow down"}"""
                        )
                    ),
                    "server" => Task.FromResult(
                        Status(
                            HttpStatusCode.InternalServerError,
                            """{"status":"internal_server","message":"oops"}"""
                        )
                    ),
                    "html-gateway" => Task.FromResult(
                        TestClients.Bytes(
                            HttpStatusCode.BadGateway,
                            "<html>Bad gateway</html>"u8.ToArray(),
                            null
                        )
                    ),
                    "redirect" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)),
                    "timeout" => throw new TaskCanceledException(
                        "timed out",
                        new TimeoutException()
                    ),
                    "wait-timeout" => Task.FromResult(
                        Status(HttpStatusCode.OK, TestClients.RunningSearchJson)
                    ),
                    _ => throw new HttpRequestException(
                        "Connection reset.",
                        new IOException(
                            "reset by peer",
                            new System.Net.Sockets.SocketException(104)
                        )
                    ),
                }
        );
        var client = TestClients.Create(handler);
        var token = TestContext.Current.CancellationToken;
        return await Capture(
            name switch
            {
                "outcome-unknown" => () =>
                    client.PerformSearchAsync(["beans"], cancellationToken: token),
                "search-deleted" => () =>
                    client.WaitForSearchAsync(
                        "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg",
                        cancellationToken: token
                    ),
                "wait-timeout" => () =>
                    client.WaitForSearchAsync(
                        "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg",
                        new RequestOptions { WaitTimeout = TimeSpan.FromMilliseconds(1) },
                        cancellationToken: token
                    ),
                "invalid-argument" => () =>
                    client.GetSearchAsync("not valid!", cancellationToken: token),
                "validation" or "rate-limit" => () =>
                    client.ListSearchesAsync(1, 500, cancellationToken: token),
                _ => () =>
                    client.GetSearchAsync(
                        "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg",
                        cancellationToken: token
                    ),
            }
        );
    }

    private static async Task<Exception> Capture(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception error)
        {
            return error;
        }

        throw new InvalidOperationException("The call didn't fail.");
    }

    private static void AssertNoKey(Exception error, params string[] extraSecrets)
    {
        for (var current = error; current is not null; current = current.InnerException!)
        {
            foreach (var secret in new[] { TestClients.ApiKey }.Concat(extraSecrets))
            {
                Assert.DoesNotContain(secret, current.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain(secret, current.Message, StringComparison.Ordinal);
            }

            if (current.InnerException is null)
            {
                break;
            }
        }
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task AnErrorOfEveryKindLeavesTheKeyOutOfEveryForm(string name)
    {
        var error = await FailAsync(name);
        var signingKey = name.StartsWith("webhook-", StringComparison.Ordinal)
            ? [new string('a', 96)]
            : Array.Empty<string>();

        AssertNoKey(error, signingKey);
        Assert.IsAssignableFrom<AlsoAskedException>(error);
    }

    [Fact]
    public async Task ARealConnectionFailureKeepsItsCauseChainFreeOfTheKey()
    {
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri("http://127.0.0.1:1/v1.1"),
                MaxRetries = 0,
                Environment = ApiEnvironment.Sandbox,
            }
        );

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetAccountAsync(cancellationToken: TestContext.Current.CancellationToken)
        );

        Assert.NotNull(error.InnerException);
        AssertNoKey(error);
    }

    [Fact]
    public void TheClientKeepsTheKeyOutOfToString()
    {
        var client = new AlsoAskedClient(TestClients.ApiKey);
        Assert.DoesNotContain(TestClients.ApiKey, client.ToString(), StringComparison.Ordinal);
    }
}
