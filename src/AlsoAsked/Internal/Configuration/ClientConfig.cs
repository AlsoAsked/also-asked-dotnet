using System;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AlsoAsked.Internal.Configuration;

/// <summary>The configuration a client resolved: validated, with the defaults applied.</summary>
internal sealed class ClientConfig
{
    internal string ApiKey { get; init; } = default!;

    internal string? Environment { get; init; }

    /// <summary>Gets the base URL with no trailing slash.</summary>
    internal string BaseUrl { get; init; } = default!;

    /// <summary>Gets the configured request timeout in milliseconds, or null for the per-request defaults.</summary>
    internal double? RequestTimeout { get; init; }

    internal int MaxRetries { get; init; }

    /// <summary>Gets the longest 429 wait in milliseconds.</summary>
    internal double MaxRetryWait { get; init; }

    internal string UserAgent { get; init; } = default!;

    internal HttpClient? HttpClient { get; init; }

    /// <summary>Validates the key and the options and applies the defaults.</summary>
    internal static ClientConfig Create(string? apiKey, AlsoAskedClientOptions options)
    {
        ValidateApiKey(apiKey);
        var key = apiKey!;
        var requestTimeout = ValidateDuration(
            "RequestTimeout",
            options.RequestTimeout,
            aboveZero: true
        );
        var maxRetryWait = ValidateDuration("MaxRetryWait", options.MaxRetryWait, aboveZero: false)
            ?? Defaults.MaxRetryWait;
        var maxRetries = options.MaxRetries ?? Defaults.MaxRetries;
        if (maxRetries < 0)
        {
            throw Failure("MaxRetries must be zero or more.");
        }

        ValidateUserAgentSuffix(options.UserAgentSuffix);
        var environment = ResolveEnvironment(key, options);
        string baseUrl;
        if (options.BaseUrl is null)
        {
            baseUrl = environment switch
            {
                ApiEnvironment.Live => Defaults.LiveBaseUrl,
                ApiEnvironment.Sandbox => Defaults.SandboxBaseUrl,
                _ => throw Failure(UnrecognisedPrefix),
            };
        }
        else
        {
            baseUrl = ValidateBaseUrl(options.BaseUrl);
        }

        return new ClientConfig
        {
            ApiKey = key,
            Environment = environment,
            BaseUrl = baseUrl,
            RequestTimeout = requestTimeout,
            MaxRetries = maxRetries,
            MaxRetryWait = maxRetryWait,
            UserAgent = BuildUserAgent(options.UserAgentSuffix),
            HttpClient = options.HttpClient,
        };
    }

    private const string UnrecognisedPrefix =
        "The API key's prefix isn't recognised; set BaseUrl to use it.";

    private static ConfigurationException Failure(string message, Exception? inner = null) =>
        new(message, inner);

    private static bool IsControl(char value) => char.IsControl(value);

    private static void ValidateApiKey(string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey))
        {
            throw Failure("The API key is empty.");
        }

        foreach (var character in apiKey!)
        {
            if (char.IsWhiteSpace(character) || IsControl(character))
            {
                throw Failure("The API key contains whitespace or control characters.");
            }

            if (character is < ' ' or > '~')
            {
                throw Failure("The API key contains characters outside printable ASCII.");
            }
        }
    }

    private static void ValidateUserAgentSuffix(string? suffix)
    {
        if (suffix is null)
        {
            return;
        }

        foreach (var character in suffix)
        {
            if (character is < ' ' or > '~')
            {
                throw Failure("UserAgentSuffix must be printable ASCII.");
            }
        }
    }

    private static double? ValidateDuration(string name, TimeSpan? value, bool aboveZero)
    {
        if (value is null)
        {
            return null;
        }

        var span = value.Value;
        if (span < TimeSpan.Zero || (aboveZero && span == TimeSpan.Zero))
        {
            throw Failure($"{name} must be {(aboveZero ? "above zero" : "zero or more")}.");
        }

        return span.TotalMilliseconds;
    }

    private static string? InferEnvironment(string apiKey)
    {
        if (apiKey.StartsWith("aa-live-", StringComparison.Ordinal))
        {
            return ApiEnvironment.Live;
        }

        return apiKey.StartsWith("aa-sandbox-", StringComparison.Ordinal)
            ? ApiEnvironment.Sandbox
            : null;
    }

    private static string? ResolveEnvironment(string apiKey, AlsoAskedClientOptions options)
    {
        var inferred = InferEnvironment(apiKey);
        var given = options.Environment;
        if (given is null)
        {
            return inferred;
        }

        if (given != ApiEnvironment.Live && given != ApiEnvironment.Sandbox)
        {
            throw Failure("Environment must be \"live\" or \"sandbox\".");
        }

        if (inferred is not null && inferred != given)
        {
            throw Failure($"The API key is for {inferred}, not {given}.");
        }

        if (inferred is null && options.BaseUrl is null)
        {
            throw Failure(UnrecognisedPrefix);
        }

        return given;
    }

    private static bool IsLoopback(Uri uri)
    {
        var host = uri.Host;
        if (
            host.StartsWith("[", StringComparison.Ordinal)
            && host.EndsWith("]", StringComparison.Ordinal)
        )
        {
            host = host.Substring(1, host.Length - 2);
        }

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host == "::1"
            || Regex.IsMatch(
                host,
                @"^127(?:\.[0-9]{1,3}){3}\z",
                RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
                TimeSpan.FromSeconds(1)
            );
    }

    private static string ValidateBaseUrl(Uri baseUrl)
    {
        if (!baseUrl.IsAbsoluteUri)
        {
            throw Failure("BaseUrl must be an absolute https URL, except to a loopback host.");
        }

        var text = baseUrl.AbsoluteUri;
        var candidate = text.EndsWith("/", StringComparison.Ordinal)
            ? text.Substring(0, text.Length - 1)
            : text;
        if (baseUrl.Scheme != Uri.UriSchemeHttps && baseUrl.Scheme != Uri.UriSchemeHttp)
        {
            throw Failure("BaseUrl must be an https URL, except to a loopback host.");
        }

        if (!string.IsNullOrEmpty(baseUrl.UserInfo))
        {
            throw Failure(
                "BaseUrl must not hold a user name or password; the API key goes in the apiKey argument."
            );
        }

        if (baseUrl.Query.Length > 0 || baseUrl.Fragment.Length > 0)
        {
            throw Failure("BaseUrl must not have a query or a fragment.");
        }

        if (baseUrl.AbsolutePath is "/" or "")
        {
            throw Failure(
                $"The base URL {candidate} has no path. Include the API version, for example {Defaults.LiveBaseUrl}."
            );
        }

        if (baseUrl.Scheme == Uri.UriSchemeHttp && !IsLoopback(baseUrl))
        {
            throw Failure("Plain http base URLs are allowed only to a loopback host.");
        }

        return candidate;
    }

    private static string BuildUserAgent(string? suffix)
    {
        var agent = $"also-asked-dotnet/{SdkVersion()} ({RuntimeToken()})";
        return string.IsNullOrEmpty(suffix) ? agent : $"{agent} {suffix}";
    }

    private static string SdkVersion()
    {
        var informational = typeof(ClientConfig)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (string.IsNullOrEmpty(informational))
        {
            return "0.0.0";
        }

        var plus = informational!.IndexOf('+');
        return plus < 0 ? informational : informational.Substring(0, plus);
    }

    private static string RuntimeToken()
    {
        var description = RuntimeInformation.FrameworkDescription;
        var space = description.LastIndexOf(' ');
        var version = space < 0 ? "0.0" : description.Substring(space + 1);
        var name = description.StartsWith(".NET Framework", StringComparison.Ordinal)
            ? "dotnetframework"
            : "dotnet";
        return $"{name}/{version}";
    }
}
