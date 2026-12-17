using System;
using System.Diagnostics.CodeAnalysis;
using AlsoAsked.Internal.Http;
using Microsoft.Extensions.Logging;

namespace AlsoAsked.Internal.Requests;

/// <summary>Human-readable logger lines for request attempts, retries and responses; never secrets or server text.</summary>
internal static class Diagnostics
{
    internal static void Attempt(ILogger? logger, RequestSpec spec, int attempt, double timeout) =>
        Write(
            logger,
            FormattableString.Invariant(
                $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} (timeout {timeout:0.###} ms)"
            )
        );

    internal static void Response(
        ILogger? logger,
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

        Write(
            logger,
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
        ILogger? logger,
        RequestSpec spec,
        int attempt,
        double delay,
        string reason
    ) =>
        Write(
            logger,
            FormattableString.Invariant(
                $"alsoasked: {spec.Method} {spec.Path} attempt {attempt} retrying in {delay:0.###} ms ({reason})"
            )
        );

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A logger exception must never change a call's outcome."
    )]
    private static void Write(ILogger? logger, string message)
    {
        if (logger is null)
        {
            return;
        }

        try
        {
            logger.Log(LogLevel.Debug, new EventId(0), message, null, static (state, _) => state);
        }
        catch (Exception)
        {
            // The logger is optional diagnostics: its failure must not change the call.
        }
    }
}
