using System;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;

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

    /// <summary>Gets the time to headers of a synchronous POST /search, in milliseconds: the option or its default.</summary>
    internal double SyncPostRequestTimeout => RequestTimeout ?? Defaults.RequestTimeoutSyncPost;

    /// <summary>Gets the time to headers of every other request, in milliseconds: the option or its default.</summary>
    internal double OtherRequestTimeout => RequestTimeout ?? Defaults.RequestTimeoutOther;

    /// <summary>Gets the wait timeout of a call that doesn't give one, in milliseconds.</summary>
    internal double WaitTimeout { get; init; } = Defaults.WaitTimeout;

    internal int MaxRetries { get; init; }

    /// <summary>Gets the longest 429 wait in milliseconds.</summary>
    internal double MaxRetryWait { get; init; }

    internal string UserAgent { get; init; } = default!;

    internal HttpClient? HttpClient { get; init; }

    /// <summary>Gets the optional logging hook for human-readable request diagnostics.</summary>
    internal Action<string>? Logger { get; init; }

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
            Logger = options.Logger,
        };
    }

    private const string UnrecognisedPrefix =
        "The API key's prefix isn't recognised; set BaseUrl to use it.";

    private static ConfigurationException Failure(string message) => new(message);

    private static void ValidateApiKey(string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey))
        {
            throw Failure("The API key is empty.");
        }

        foreach (var character in apiKey!)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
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

    // The rules of CONTRACT.md, "Requests": the standard Uri parser has already resolved the form; the SDK refuses
    // only the scheme and host, userinfo, query or fragment, and a parsed path that is empty or ends in v1.
    private static string ValidateBaseUrl(Uri baseUrl)
    {
        if (!baseUrl.IsAbsoluteUri)
        {
            throw Failure("BaseUrl must be an absolute https URL, except to a loopback host.");
        }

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

        if (baseUrl.Scheme == Uri.UriSchemeHttp && !baseUrl.IsLoopback)
        {
            throw Failure("Plain http base URLs are allowed only to a loopback host.");
        }

        var parsedPath = baseUrl.AbsolutePath;
        var trimmedPath = parsedPath.EndsWith("/", StringComparison.Ordinal)
            ? parsedPath.Substring(0, parsedPath.Length - 1)
            : parsedPath;
        var candidate = baseUrl.GetLeftPart(UriPartial.Authority) + trimmedPath;
        if (trimmedPath.Length == 0)
        {
            throw Failure(
                $"The base URL {candidate} has no path. Include the API version, for example {Defaults.LiveBaseUrl}."
            );
        }

        var lastSegment = trimmedPath.Substring(trimmedPath.LastIndexOf('/') + 1);
        if (lastSegment == "v1")
        {
            throw Failure(
                $"The base URL {candidate} points at API v1, which this SDK doesn't support. Use /v1.1 instead, for example {Defaults.LiveBaseUrl}."
            );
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
