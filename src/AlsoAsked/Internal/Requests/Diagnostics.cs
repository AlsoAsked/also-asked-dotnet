using System;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Requests;

/// <summary>Human-readable logger lines for request attempts, retries and responses; never secrets or server text.</summary>
internal static class Diagnostics
{
    internal static void Attempt(
        Action<string>? logger,
        RequestSpec spec,
        int attempt,
        double timeout
    ) =>
        logger?.Invoke(
            FormattableString.Invariant(
                $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} (timeout {timeout:0.###} ms)"
            )
        );

    internal static void Response(
        Action<string>? logger,
        RequestSpec spec,
        int attempt,
        Sent sent,
        double elapsed
    )
    {
        if (logger is null)
        {
            return;
        }

        logger(
            sent.Kind == SentKind.None
                ? FormattableString.Invariant(
                    $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} failed in {elapsed:0.###} ms"
                )
                : FormattableString.Invariant(
                    $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} -> {sent.Reply?.Status}{(sent.Kind == SentKind.Partial ? " (partial)" : string.Empty)} in {elapsed:0.###} ms"
                )
        );
    }

    internal static void Retry(
        Action<string>? logger,
        RequestSpec spec,
        int attempt,
        double delay,
        string reason
    ) =>
        logger?.Invoke(
            FormattableString.Invariant(
                $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} retrying in {delay:0.###} ms ({reason})"
            )
        );
}
