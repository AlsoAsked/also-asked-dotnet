namespace AlsoAsked;

/// <summary>The values of <see cref="WebhookEvent.Format"/>.</summary>
public static class WebhookFormat
{
    /// <summary>A v1 body, from a search made through API v1; parsed best-effort, with no event ID. The wire value <c>v1</c>.</summary>
    public const string V1 = "v1";

    /// <summary>A v1.1 body, with an event ID, type and environment. The wire value <c>v1.1</c>.</summary>
    public const string V11 = "v1.1";
}
