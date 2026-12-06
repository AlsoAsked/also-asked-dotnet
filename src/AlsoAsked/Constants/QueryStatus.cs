namespace AlsoAsked;

/// <summary>The values of <see cref="Query.Status"/>. The property keeps any other value as sent, so a switch on it needs a default arm.</summary>
public static class QueryStatus
{
    /// <summary>The term succeeded; it can still have no results. The wire value <c>success</c>.</summary>
    public const string Success = "success";

    /// <summary>The term has no results. The wire value <c>no_results</c>.</summary>
    public const string NoResults = "no_results";

    /// <summary>The term failed. The wire value <c>error</c>.</summary>
    public const string Error = "error";
}
