using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Builds the client a scenario describes, with a pass's seams.</summary>
internal static class ClientFactory
{
    internal static string ReplacePlaceholders(
        string text,
        IReadOnlyDictionary<string, string> placeholders
    )
    {
        var output = text;
        foreach (var (name, value) in placeholders)
        {
            output = output.Replace(name, value, StringComparison.Ordinal);
        }

        return output;
    }

    /// <summary>Builds a client for the scenario's <c>client</c> spec.</summary>
    internal static (AlsoAskedClient Client, ThrowingLogger? Logger) Build(
        JsonNode scenario,
        IReadOnlyDictionary<string, string> placeholders,
        Seams seams,
        HttpClient? httpClient
    )
    {
        var spec = scenario.At("client");
        var key = Corpus.ApiKeyOf(scenario);
        var options = new AlsoAskedClientOptions { HttpClient = httpClient };
        var logger = spec.At("seams").At("logger").Str();
        ThrowingLogger? throwingLogger = null;
        if (logger is not null)
        {
            if (logger == "throwing")
            {
                throwingLogger = new ThrowingLogger();
                options.Logger = throwingLogger;
            }
            else
            {
                throw new InvalidOperationException($"unknown logger seam {logger}");
            }
        }

        var given = spec.At("options");
        foreach (var (name, value) in given.Entries())
        {
            switch (name)
            {
                case "requestTimeout":
                    options.RequestTimeout = TimeSpan.FromMilliseconds(
                        value.SecondsToMilliseconds() ?? 0
                    );
                    break;
                case "maxRetryWait":
                    options.MaxRetryWait = TimeSpan.FromMilliseconds(
                        value.SecondsToMilliseconds() ?? 0
                    );
                    break;
                case "environment":
                    options.Environment = value.Str();
                    break;
                case "maxRetries":
                    options.MaxRetries = (int)(value.Num() ?? 0);
                    break;
                case "userAgentSuffix":
                    options.UserAgentSuffix = value.Str();
                    break;
                case "baseUrl":
                {
                    var text = ReplacePlaceholders(value.Str()!, placeholders);
                    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var parsed))
                    {
                        throw new ConfigurationException("BaseUrl isn't a valid URL.");
                    }

                    options.BaseUrl = parsed;
                    break;
                }
                case "httpClient":
                    break;
                default:
                    throw new InvalidOperationException($"unknown client option {name}");
            }
        }

        if (spec.At("construct").Str() == "fromEnv")
        {
            var baseUrl = spec.At("env").At("ALSOASKED_BASE_URL").Str();
            string? Read(string name) =>
                name switch
                {
                    "ALSOASKED_API_KEY" => key,
                    "ALSOASKED_BASE_URL" => baseUrl is null
                        ? null
                        : ReplacePlaceholders(baseUrl, placeholders),
                    _ => null,
                };
            return (AlsoAskedClient.FromEnvironmentVariables(options, seams, Read), throwingLogger);
        }

        return (new AlsoAskedClient(key, options, seams), throwingLogger);
    }

    /// <summary>Builds the injected HTTP client a scenario's <c>httpClient</c> option names, or null for the SDK's own.</summary>
    internal static HttpClient? InjectedClient(JsonNode scenario) =>
        scenario.At("client").At("options").At("httpClient").Str() switch
        {
            null or "sdk" => null,
            "default" => new HttpClient(),
            "readme-form" => new HttpClient(HttpHandlers.NoRedirect())
            {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            },
            "default-timeout-2s" => new HttpClient { Timeout = TimeSpan.FromSeconds(2) },
            "default-with-headers" => WithHeaders(),
            "marker-header" => MarkerHeader.Client(),
            var other => throw new InvalidOperationException($"unknown httpClient {other}"),
        };

    private static HttpClient WithHeaders()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "injected-client/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html");
        return client;
    }
}
