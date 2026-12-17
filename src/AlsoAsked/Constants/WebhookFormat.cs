namespace AlsoAsked;

/// <summary>The values of <see cref="WebhookEvent.Format"/>.</summary>
public static class WebhookFormat
{
    /// <summary>A v1.1 body, with an event ID, type and environment. The wire value <c>v1.1</c>.</summary>
    public const string V11 = "v1.1";

    /// <summary>Kept for compatibility; API v1 bodies aren't decoded and <see cref="WebhookEvent.Format"/> is always v1.1.</summary>
    public const string V1 = "v1";
}
