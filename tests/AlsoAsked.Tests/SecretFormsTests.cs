using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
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
        using var client = TestClients.Create(handler);
        var token = TestContext.Current.CancellationToken;
        return await Capture(
            name switch
            {
                "outcome-unknown" => () =>
                    client.PerformSearchAsync(["beans"], cancellationToken: token),
                "wait-timeout" => () =>
                    client.WaitForSearchAsync(
                        "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg",
                        TimeSpan.FromMilliseconds(1),
                        token
                    ),
                "invalid-argument" => () => client.GetSearchAsync("not valid!", token),
                "validation" or "rate-limit" => () => client.ListSearchesAsync(1, 500, token),
                _ => () => client.GetSearchAsync("k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg", token),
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

    private static void AssertNoKey(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException!)
        {
            Assert.DoesNotContain(TestClients.ApiKey, current.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(TestClients.ApiKey, current.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRETKEYMARKER", current.ToString(), StringComparison.Ordinal);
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

        AssertNoKey(error);
        Assert.IsAssignableFrom<AlsoAskedException>(error);
    }

    [Fact]
    public async Task ARealConnectionFailureKeepsItsCauseChainFreeOfTheKey()
    {
        using var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri("http://127.0.0.1:1/v1.1"),
                MaxRetries = 0,
                Environment = ApiEnvironment.Sandbox,
            }
        );

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.NotNull(error.InnerException);
        AssertNoKey(error);
    }

    [Fact]
    public void TheClientAndEveryExceptionTypeKeepTheKeyOutOfToString()
    {
        using var client = new AlsoAskedClient(TestClients.ApiKey);
        Assert.DoesNotContain(TestClients.ApiKey, client.ToString(), StringComparison.Ordinal);
        var types = typeof(AlsoAskedClient)
            .Assembly.GetExportedTypes()
            .Where(type => typeof(AlsoAskedException).IsAssignableFrom(type) && !type.IsAbstract)
            .ToList();
        Assert.True(types.Count >= 20);
        foreach (var type in types)
        {
            var constructor = type.GetConstructors(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                )
                .First(candidate =>
                    candidate.GetParameters() is { Length: > 0 } parameters
                    && parameters[0].ParameterType == typeof(string)
                );
            var arguments = constructor
                .GetParameters()
                .Select(parameter => parameter.HasDefaultValue ? parameter.DefaultValue : null)
                .ToArray();
            arguments[0] = "The call failed.";
            var error = (Exception)constructor.Invoke(arguments);
            AssertNoKey(error);
            Assert.Contains("The call failed.", error.ToString(), StringComparison.Ordinal);
        }
    }
}
