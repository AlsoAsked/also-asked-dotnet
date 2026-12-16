using System;
using System.Globalization;
using System.Linq;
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

    // Loopback is decided on the host as written: localhost, a four-part dotted-decimal 127.x.y.z or [::1]. Uri.Host
    // reads 127.1 as 127.0.0.1, so the host comes from the text.
    private static bool IsLoopback(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || host == "[::1]")
        {
            return true;
        }

        var parts = host.Split('.');
        return parts.Length == 4
            && parts[0] == "127"
            && parts.All(part =>
                part.Length is > 0 and <= 3
                && part.All(character => character is >= '0' and <= '9')
                && (part.Length == 1 || part[0] != '0')
                && int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture) <= 255
            );
    }

    /// <summary>Returns the authority of an absolute URL as written: what follows <c>//</c>, up to the path.</summary>
    private static string AuthorityAsWritten(string text)
    {
        var start = text.IndexOf("//", StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        start += 2;
        var end = text.IndexOfAny(['/', '?', '#'], start);
        return end < 0 ? text.Substring(start) : text.Substring(start, end - start);
    }

    /// <summary>Returns the host of an authority as written, without userinfo or port; an IPv6 host keeps its brackets.</summary>
    private static string HostAsWritten(string authority)
    {
        var host = authority.Substring(authority.LastIndexOf('@') + 1);
        if (host.StartsWith("[", StringComparison.Ordinal))
        {
            var close = host.IndexOf(']');
            return close < 0 ? host : host.Substring(0, close + 1);
        }

        var colon = host.IndexOf(':');
        return colon < 0 ? host : host.Substring(0, colon);
    }

    // The rules of CONTRACT.md, "Requests": checked on the text as given (Uri trims whitespace and normalises the
    // host), after one trailing slash is removed. No message repeats userinfo or holds the key, and the base URL is
    // quoted only once userinfo is ruled out.
    private static string ValidateBaseUrl(Uri baseUrl)
    {
        var original = baseUrl.OriginalString;
        if (original.Length == 0 || IsSpace(original[0]) || IsSpace(original[original.Length - 1]))
        {
            throw Failure("BaseUrl must not have leading or trailing whitespace.");
        }

        foreach (var character in original)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                throw Failure("The base URL must not contain whitespace or control characters.");
            }
        }

        if (original.IndexOf('\\') >= 0)
        {
            throw Failure("The base URL must use forward slashes, not backslashes.");
        }

        if (!baseUrl.IsAbsoluteUri)
        {
            throw Failure("BaseUrl must be an absolute https URL, except to a loopback host.");
        }

        if (baseUrl.Scheme != Uri.UriSchemeHttps && baseUrl.Scheme != Uri.UriSchemeHttp)
        {
            throw Failure("BaseUrl must be an https URL, except to a loopback host.");
        }

        var authority = AuthorityAsWritten(original);
        var host = ValidateAuthority(baseUrl, authority);
        var text = baseUrl.AbsoluteUri;
        var candidate = text.EndsWith("/", StringComparison.Ordinal)
            ? text.Substring(0, text.Length - 1)
            : text;

        // The path as written: Uri may tidy it, and the rules are about what the caller gave.
        var path = original.Substring(
            original.IndexOf("//", StringComparison.Ordinal) + 2 + authority.Length
        );
        ValidatePath(path, candidate);

        // Requests go to the path Uri rewrote (a dot segment, an escaped letter, a backslash), so the rules hold for
        // that one too.
        ValidatePath(baseUrl.AbsolutePath, candidate);
        if (baseUrl.Scheme == Uri.UriSchemeHttp && !IsLoopback(host))
        {
            throw Failure("Plain http base URLs are allowed only to a loopback host.");
        }

        return candidate;
    }

    /// <summary>Refuses userinfo, a query or a fragment, a host that is empty or not ASCII, and a port outside 1 to 65535; returns the host as written.</summary>
    private static string ValidateAuthority(Uri baseUrl, string authority)
    {
        var original = baseUrl.OriginalString;
        if (!string.IsNullOrEmpty(baseUrl.UserInfo) || authority.IndexOf('@') >= 0)
        {
            throw Failure(
                "BaseUrl must not hold a user name or password; the API key goes in the apiKey argument."
            );
        }

        if (
            baseUrl.Query.Length > 0
            || baseUrl.Fragment.Length > 0
            || original.IndexOfAny(['?', '#']) >= 0
        )
        {
            throw Failure("BaseUrl must not have a query or a fragment.");
        }

        var host = HostAsWritten(authority);
        if (host.Length == 0 || baseUrl.Host.Length == 0 || host.Any(character => character > '~'))
        {
            throw Failure(
                "BaseUrl must name a host in ASCII; use the punycode (xn--) form of a host."
            );
        }

        if (baseUrl.Port is < 1 or > 65535 || HasEmptyPort(authority, host))
        {
            throw Failure("BaseUrl must give a port from 1 to 65535.");
        }

        return host;
    }

    // System.Uri accepts "host:" and reports the scheme's default port, so the port is read from the text as given.
    private static bool HasEmptyPort(string authority, string host) =>
        authority.Substring(authority.LastIndexOf('@') + 1) == host + ":";

    /// <summary>Refuses a path that is empty, has an empty or dot segment, or ends in <c>v1</c>, once one trailing slash is removed.</summary>
    private static void ValidatePath(string path, string candidate)
    {
        var trimmedPath = path.EndsWith("/", StringComparison.Ordinal)
            ? path.Substring(0, path.Length - 1)
            : path;
        if (trimmedPath.Length == 0)
        {
            throw Failure(
                $"The base URL {candidate} has no path. Include the API version, for example {Defaults.LiveBaseUrl}."
            );
        }

        var segments = trimmedPath.Substring(1).Split('/');
        if (segments.Any(segment => segment.Length == 0))
        {
            throw Failure($"The base URL {candidate} has an empty path segment (//).");
        }

        if (segments[segments.Length - 1] == "v1")
        {
            throw Failure(
                $"The base URL {candidate} points at API v1, which this SDK doesn't support. Use /v1.1 instead, for example {Defaults.LiveBaseUrl}."
            );
        }

        if (segments.Any(IsDotSegment))
        {
            throw Failure(
                $"The base URL {candidate} must not contain dot segments; the SDK never resolves them."
            );
        }
    }

    // A `.` or `..` segment, raw or percent-encoded (`%2e`).
    private static bool IsDotSegment(string segment)
    {
        var decoded = segment.Replace("%2e", ".").Replace("%2E", ".");
        return decoded is "." or "..";
    }

    // Uri ignores surrounding whitespace, which the SDK never trims: a space, a tab, a line break or any other
    // whitespace or control character at either end is refused.
    private static bool IsSpace(char character) =>
        char.IsWhiteSpace(character) || char.IsControl(character);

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
