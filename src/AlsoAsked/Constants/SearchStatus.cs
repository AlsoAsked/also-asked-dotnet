namespace AlsoAsked;

/// <summary>The values of <see cref="Search.Status"/>. The property keeps any other value as sent, so a switch on it needs a default arm.</summary>
public static class SearchStatus
{
    /// <summary>Queueing. The wire value <c>queueing</c>.</summary>
    public const string Queueing = "queueing";

    /// <summary>Pending. The wire value <c>pending</c>.</summary>
    public const string Pending = "pending";

    /// <summary>Running. The wire value <c>running</c>.</summary>
    public const string Running = "running";

    /// <summary>Fetching results. The wire value <c>fetching</c>.</summary>
    public const string Fetching = "fetching";

    /// <summary>Complete, with an error. The wire value <c>error</c>.</summary>
    public const string Error = "error";

    /// <summary>Complete, with no results. The wire value <c>no_results</c>.</summary>
    public const string NoResults = "no_results";

    /// <summary>Complete. Some queries can still have the status <c>error</c>. The wire value <c>success</c>.</summary>
    public const string Success = "success";
}
