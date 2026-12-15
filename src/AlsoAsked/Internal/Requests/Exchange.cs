using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Requests;

/// <summary>One logical request's retry state, owned by the retry loop that sends the spec.</summary>
internal sealed class Exchange
{
    internal Exchange(RequestSpec spec) => Spec = spec;

    internal RequestSpec Spec { get; }

    internal List<string> RequestIds { get; } = [];

    internal List<string> RayIds { get; } = [];

    internal int AttemptNumber { get; set; }

    internal int RetryNumber { get; private set; }

    internal int ConflictAttempt { get; set; }

    /// <summary>Gets or sets how many 429s in a row this request has had, restarting after any other response.</summary>
    internal int RateLimitRun { get; set; }

    /// <summary>Gets or sets a value indicating whether any earlier attempt ended with an unknown outcome.</summary>
    internal bool SawUncertainFailure { get; set; }

    internal DateTimeOffset? LastAttemptAt { get; set; }

    internal DateTimeOffset? LastResponseAt { get; set; }

    /// <summary>Gets or sets what the last attempt produced: an outcome-unknown error a deadline ends takes it as its cause.</summary>
    internal Sent? LastSent { get; set; }

    /// <summary>Gets the request's last response, whole or not: an error without a response of its own takes its metadata.</summary>
    internal Reply? LastReply { get; private set; }

    internal bool IsPost => Spec.Method == "POST";

    internal bool IsPoll => Spec.Search?.Poll == true;

    internal SearchState? SearchState => Spec.Search?.State;

    internal string? SearchId => SearchState?.SearchId;

    /// <summary>Gets the search POST whose outcome is unknown, so a failure of this request must say so.</summary>
    internal PendingPost? AmbiguousPost
    {
        get
        {
            var state = SearchState;
            var key = Spec.IdempotencyKeyHeader;
            return state is { Ambiguous: true } && key is not null
                ? new PendingPost(state, key)
                : null;
        }
    }

    /// <summary>Returns the facts that identify this request in an error message.</summary>
    internal RequestIdentity Identity() =>
        new()
        {
            RequestIds = [.. RequestIds],
            RayIds = [.. RayIds],
            Method = Spec.Method,
            Path = Spec.Path,
            LastResponseAt = LastResponseAt,
            LastAttemptAt = LastAttemptAt,
        };

    /// <summary>Records a response: its request and Ray IDs, and the response itself as the request's last.</summary>
    internal void Record(Reply reply)
    {
        LastReply = reply;
        if (reply.RequestId is { } requestId)
        {
            RequestIds.Add(requestId);
        }

        if (reply.ObservedRayId is { } rayId)
        {
            RayIds.Add(rayId);
        }
    }

    /// <summary>Spends one retry; returns false, with nothing spent, when <c>MaxRetries</c> retries are used.</summary>
    internal bool UseRetry()
    {
        if (RetryNumber >= Spec.MaxRetries)
        {
            return false;
        }

        RetryNumber++;
        return true;
    }

    /// <summary>Marks a POST as having an unknown outcome: the server may have the search.</summary>
    internal void MarkAmbiguous()
    {
        if (IsPost)
        {
            SearchState?.MarkAmbiguous();
        }
    }
}
