using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The in-process transport: it consumes scripted exchanges in order, on virtual time, and records what it saw.</summary>
internal sealed class InProcessTransport : IAttemptTransport
{
    private readonly JsonNode scenario;
    private readonly VirtualClock clock;
    private readonly string basePath;
    private readonly Seams seams;
    private readonly List<ScriptedExchange> exchanges = [];
    private readonly Dictionary<int, List<ScriptedExchange>> laneExchanges = [];
    private readonly Dictionary<int, int> lanePositions = [];
    private readonly Dictionary<string, int> laneByKey = [];
    private readonly Dictionary<int, double> laneStarted = [];
    private int index;

    internal InProcessTransport(JsonNode scenario, VirtualClock clock, string basePath, Seams seams)
    {
        this.scenario = scenario;
        this.clock = clock;
        this.basePath = basePath;
        this.seams = seams;
        double? lastWindow = null;
        foreach (var spec in scenario.At("exchanges").Items())
        {
            if (spec!.At("request").At("window") is JsonArray window)
            {
                lastWindow = window[0].Num();
            }

            var exchange = new ScriptedExchange(spec.Clone()!, lastWindow ?? 0);
            exchanges.Add(exchange);
            if (exchange.Lane is { } lane)
            {
                if (!laneExchanges.TryGetValue(lane, out var list))
                {
                    list = [];
                    laneExchanges[lane] = list;
                }

                list.Add(exchange);
                lanePositions[lane] = 0;
            }
        }
    }

    /// <summary>Gets each request as it arrived: the raw trace the central checker reads.</summary>
    internal List<LoggedRequest> Log { get; } = [];

    internal int Consumed => index + lanePositions.Values.Sum();

    public Task<TransportResponse> SendAsync(
        TransportRequest request,
        double timeToHeaders,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return Task.FromResult(Send(request, timeToHeaders, cancellationToken));
        }
        catch (Exception error)
        {
            return Task.FromException<TransportResponse>(error);
        }
    }

    private ScriptedExchange? Next(string method, string path, string? key)
    {
        if (laneExchanges.Count == 0)
        {
            return index < exchanges.Count ? exchanges[index++] : null;
        }

        var lanes = laneExchanges.Keys.OrderBy(lane => lane).ToList();
        int? chosen = null;
        if (key is null)
        {
            foreach (var candidate in lanes)
            {
                var position = lanePositions[candidate];
                var list = laneExchanges[candidate];
                if (
                    position < list.Count
                    && list[position].Request.At("method").Str() == method
                    && list[position].Request.At("path").Str() == path
                )
                {
                    chosen = candidate;
                    break;
                }
            }
        }
        else if (laneByKey.TryGetValue(key, out var bound))
        {
            chosen = bound;
        }
        else
        {
            foreach (var candidate in lanes)
            {
                if (
                    lanePositions[candidate] < laneExchanges[candidate].Count
                    && !laneByKey.ContainsValue(candidate)
                )
                {
                    chosen = candidate;
                    laneByKey[key] = candidate;
                    break;
                }
            }
        }

        if (chosen is not { } lane)
        {
            return null;
        }

        var at = lanePositions[lane];
        if (at >= laneExchanges[lane].Count)
        {
            return null;
        }

        lanePositions[lane] = at + 1;
        laneStarted.TryAdd(lane, clock.Mono);
        return laneExchanges[lane][at];
    }

    private static List<KeyValuePair<string, string>> QueryPairs(Uri uri)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        var query = uri.Query.TrimStart('?');
        if (query.Length == 0)
        {
            return pairs;
        }

        foreach (var part in query.Split('&'))
        {
            var equals = part.IndexOf('=');
            var name = equals < 0 ? part : part.Substring(0, equals);
            var value = equals < 0 ? string.Empty : part.Substring(equals + 1);
            pairs.Add(new KeyValuePair<string, string>(Unescape(name), Unescape(value)));
        }

        return pairs;
    }

    private static string Unescape(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    private static string? HeaderValue(
        IEnumerable<KeyValuePair<string, string>> headers,
        string name
    ) =>
        headers
            .FirstOrDefault(pair =>
                string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)
            )
            .Value;

    private static (JsonNode? Body, bool Present) BodyJson(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return (null, false);
        }

        try
        {
            return (JsonNode.Parse(Encoding.UTF8.GetString(bytes)), true);
        }
        catch (JsonException)
        {
            return (null, true);
        }
    }

    private TransportResponse Send(
        TransportRequest request,
        double timeToHeaders,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        var method = request.Method.Method;
        var absolute = request.Uri.AbsolutePath;
        var path = absolute.Length > basePath.Length ? absolute.Substring(basePath.Length) : "/";
        var query = QueryPairs(request.Uri);
        var exchange = Next(method, path, HeaderValue(request.Headers, "Idempotency-Key"));
        var body = BodyJson(request.Body);
        double? laneStartedAt = exchange?.Lane is { } lane
            ? laneStarted.GetValueOrDefault(lane) / 1000
            : null;
        Log.Add(
            new LoggedRequest(
                exchange?.Id,
                method,
                path,
                absolute,
                query,
                request.Headers,
                body.Body,
                body.Present,
                timeToHeaders / 1000,
                clock.Mono / 1000,
                laneStartedAt
            )
        );
        if (exchange is null)
        {
            return Simple(418, "{\"message\":\"unexpected\"}");
        }

        return Reply(exchange, timeToHeaders, token);
    }

    private static TransportResponse Simple(int status, string text) =>
        new(status, [], new MemoryStream(Encoding.UTF8.GetBytes(text)), null, null);

    private TransportResponse Reply(
        ScriptedExchange exchange,
        double timeToHeaders,
        CancellationToken token
    )
    {
        var reply = exchange.Reply;
        var fault = reply.At("fault").Str();
        if (fault == "timeout")
        {
            clock.Advance(timeToHeaders, token);
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("scripted timeout");
        }

        if (fault is "reset-before-write" or "reset-after-write")
        {
            throw new IOException("scripted reset");
        }

        var delay = (reply.At("delayHeaders").Num() ?? 0) * 1000;
        if (delay > 0)
        {
            clock.Advance(Math.Min(delay, timeToHeaders), token);
            token.ThrowIfCancellationRequested();
            if (delay >= timeToHeaders)
            {
                throw new TimeoutException("The scripted headers came after the time to headers.");
            }
        }

        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var pair in reply.At("headers").Items())
        {
            var item = (JsonArray)pair!;
            pairs.Add(new KeyValuePair<string, string>(item[0].Str()!, item[1].Str()!));
        }

        var omitted = reply
            .At("omitHeaders")
            .Strings()
            .Select(name => name.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);
        if (
            !omitted.Contains("date")
            && !pairs.Any(pair =>
                string.Equals(pair.Key, "Date", StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            var start =
                Corpus.ParseTime(scenario.At("clock").At("start").Str() ?? "2026-12-01T12:00:00Z")
                * 1000;
            var at = start + clock.ServerOffset + (exchange.DateOffsetSeconds * 1000);
            pairs.Add(
                new(
                    "Date",
                    new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero)
                        .AddMilliseconds(at)
                        .ToString("R", CultureInfo.InvariantCulture)
                )
            );
        }

        var status = (int)(reply.At("status").Num() ?? 200);
        var body = Corpus.ReplyBody(reply);
        var encoding = reply.At("encoding");
        if (encoding is not null)
        {
            body = Corpus.ReadBodyFile(encoding.At("file").Str()!);
            if (fault == "short-encoded-body")
            {
                body = Cut(body, encoding.At("cut"));
            }
            else if (fault == "bad-encoding")
            {
                body =
                [
                    .. body.AsSpan(0, body.Length / 2),
                    .. Enumerable
                        .Repeat(Encoding.ASCII.GetBytes("\0not-gzip-data"), 8)
                        .SelectMany(chunk => chunk),
                ];
            }

            pairs.Add(new("Content-Encoding", encoding.At("contentEncoding").Str()!));
        }

        var gap = (reply.At("bodyGap").Num() ?? 0) * 1000;
        var failAfter = fault == "truncated-body" ? body.Length / 2 : -1;
        var stream = new ScriptedBodyStream(
            status is 204 or 304 ? [] : body,
            clock,
            () => Math.Min(seams.BodyInactivityLimit, clock.UntilNextBound()),
            gap,
            failAfter
        );
        return new TransportResponse(status, pairs, stream, null, null);
    }

    private static byte[] Cut(byte[] body, JsonNode? cut)
    {
        if (cut.Has("keep"))
        {
            return body.Take((int)(body.Length * (cut.At("keep").Num() ?? 1))).ToArray();
        }

        return body.Take(body.Length - (int)(cut.At("dropTail").Num() ?? 0)).ToArray();
    }
}
