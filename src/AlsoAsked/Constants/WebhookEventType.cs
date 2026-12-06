namespace AlsoAsked;

/// <summary>The values of <see cref="WebhookEvent.Type"/>. Branch on the search's status rather than on this.</summary>
public static class WebhookEventType
{
    /// <summary>The search was created. The wire value <c>search_created</c>.</summary>
    public const string SearchCreated = "search_created";

    /// <summary>The search started. The wire value <c>search_started</c>.</summary>
    public const string SearchStarted = "search_started";

    /// <summary>The search completed. The wire value <c>search_succeeded</c>.</summary>
    public const string SearchSucceeded = "search_succeeded";

    /// <summary>The search failed. The wire value <c>search_failed</c>.</summary>
    public const string SearchFailed = "search_failed";
}
