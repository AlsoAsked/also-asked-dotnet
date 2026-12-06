namespace AlsoAsked;

/// <summary>The environments an API key belongs to. Named <c>ApiEnvironment</c> because <c>Environment</c> would clash with <see cref="System.Environment"/>.</summary>
public static class ApiEnvironment
{
    /// <summary>The live API, for <c>aa-live-</c> keys. The wire value <c>live</c>.</summary>
    public const string Live = "live";

    /// <summary>The sandbox, for <c>aa-sandbox-</c> keys. The wire value <c>sandbox</c>.</summary>
    public const string Sandbox = "sandbox";
}
