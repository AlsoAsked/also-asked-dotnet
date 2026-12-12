using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked.Internal.Requests;

/// <summary>The search call's request body, decoding and state updates.</summary>
internal static class SearchFlow
{
    /// <summary>Writes the POST /search body: the inputs the caller set, then <c>async</c>.</summary>
    internal static byte[] WriteBody(
        IReadOnlyList<string> terms,
        SearchOptions options,
        bool asynchronous
    )
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("terms");
            foreach (var term in terms)
            {
                writer.WriteStringValue(term);
            }

            writer.WriteEndArray();
            if (options.Language is not null)
            {
                writer.WriteString("language", options.Language);
            }

            if (options.Region is not null)
            {
                writer.WriteString("region", options.Region);
            }

            if (options.Depth is { } depth)
            {
                writer.WriteNumber("depth", depth);
            }

            if (options.Fresh is { } fresh)
            {
                writer.WriteBoolean("fresh", fresh);
            }

            if (options.NotifyWebhooks is { } notify)
            {
                writer.WriteBoolean("notify_webhooks", notify);
            }

            if (options.Coordinates is { } coordinates)
            {
                writer.WriteNumber("latitude", coordinates.Latitude);
                writer.WriteNumber("longitude", coordinates.Longitude);
            }

            writer.WriteBoolean("async", asynchronous);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Copies the options the caller passed, without the idempotency key, for the error that carries them.</summary>
    internal static SearchInputs InputsOf(IReadOnlyList<string> terms, SearchOptions options) =>
        new(
            terms,
            new SearchOptions
            {
                Language = options.Language,
                Region = options.Region,
                Depth = options.Depth,
                Fresh = options.Fresh,
                NotifyWebhooks = options.NotifyWebhooks,
                Coordinates = options.Coordinates,
            }
        );

    /// <summary>
    /// Decides whether a POST asks for an asynchronous search: whenever a limit it can read is below the server's
    /// synchronous wait plus a margin.
    /// </summary>
    internal static Func<double, bool> AsyncDecider(Bound waitBound) =>
        effectiveTimeout =>
            effectiveTimeout < Defaults.ServerSynchronousWait + Defaults.AsyncFirstMargin
            || waitBound.Remaining() < Defaults.ServerSynchronousWait + Defaults.AsyncFirstMargin;

    // Decodes a successful body, turning a body that doesn't decode into an unexpected-response error.
    internal static T DecodeOrUnexpected<T>(
        RequestErrors errors,
        Outcome outcome,
        Func<byte[], T> decode,
        string? resendKey = null
    )
    {
        try
        {
            return decode(outcome.Reply.Body);
        }
        catch (DecodeException error)
        {
            throw errors.Unexpected(
                outcome.Reply,
                outcome.Exchange,
                new UnexpectedDetail { Cause = error, ResendKey = resendKey }
            );
        }
    }

    internal static Account ReadAccount(RequestErrors errors, Outcome outcome) =>
        DecodeOrUnexpected(errors, outcome, body => Mapper.DecodeAccount(body, outcome.Meta));

    internal static SearchPage ReadPage(RequestErrors errors, Outcome outcome) =>
        DecodeOrUnexpected(errors, outcome, body => Mapper.DecodePage(body, outcome.Meta));

    internal static Search ReadSearch(RequestErrors errors, Outcome outcome) =>
        DecodeOrUnexpected(errors, outcome, body => Mapper.DecodeSearch(body, outcome.Meta));

    /// <summary>Reads the response of POST /search and updates the search state.</summary>
    internal static (Search Search, bool Finished) StartedSearch(
        RequestErrors errors,
        Outcome outcome,
        SearchState state,
        bool wait
    )
    {
        var search = DecodeOrUnexpected(
            errors,
            outcome,
            body => Mapper.DecodeSearch(body, outcome.Meta),
            state.Ambiguous ? state.IdempotencyKey : null
        );
        if (search.IsDeleted)
        {
            if (!wait)
            {
                return (search, true);
            }

            throw errors.DeletedError(
                search.Id,
                state.IdempotencyKey,
                outcome.Exchange.Identity(),
                outcome.Meta,
                whileWaiting: false
            );
        }

        state.Started(search, outcome.Meta);
        return (search, !wait || search.IsComplete);
    }

    /// <summary>Reads a poll's response and updates the search state; returns null while the search still runs.</summary>
    internal static Search? PolledSearch(RequestErrors errors, Outcome outcome, SearchState state)
    {
        var search = ReadSearch(errors, outcome);
        state.Polled(search, outcome.Meta);
        if (search.IsDeleted)
        {
            throw errors.DeletedError(
                search.Id,
                state.IdempotencyKey,
                outcome.Exchange.Identity(),
                outcome.Meta,
                whileWaiting: true
            );
        }

        if (!search.IsComplete)
        {
            return null;
        }

        return search.WithMeta(
            state.Replayed
                ? new ResponseMeta
                {
                    RequestId = outcome.Meta.RequestId,
                    RayId = outcome.Meta.RayId,
                    Credits = outcome.Meta.Credits,
                    RateLimit = outcome.Meta.RateLimit,
                    IdempotencyKey = outcome.Meta.IdempotencyKey,
                    Replayed = true,
                }
                : outcome.Meta
        );
    }

    /// <summary>Builds the error of a wait that outlived its bound.</summary>
    internal static Exception WaitTimedOut(
        RequestErrors errors,
        SearchState state,
        string searchId
    ) =>
        errors.WaitTimeoutError(
            searchId,
            state.IdempotencyKey,
            state.LastSearch,
            state.LastIdentity,
            state.LastMeta,
            null
        );
}
