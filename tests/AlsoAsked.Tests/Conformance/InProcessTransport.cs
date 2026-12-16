using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The in-process transport: it consumes scripted exchanges in order, on virtual time.</summary>
internal sealed class InProcessTransport : IAttemptTransport
{
    private const string SandboxKey = "aa-sandbox-conformance0000000000000000000000000000";
    private const string LiveKey = "aa-live-conformance0000000000000000000000000000";

    private readonly JsonNode scenario;
    private readonly VirtualClock clock;
    private readonly string basePath;
    private readonly string apiKey;
    private readonly Seams seams;
    private readonly IReadOnlyDictionary<string, object?> steps;
    private readonly IReadOnlyDictionary<string, string> placeholders;
    private readonly Dictionary<int, List<ScriptedExchange>> laneExchanges = [];
    private readonly Dictionary<int, int> lanePositions = [];
    private readonly Dictionary<string, int> laneByKey = [];
    private readonly Dictionary<int, double> laneStarted = [];
    private int index;

    internal InProcessTransport(
        JsonNode scenario,
        VirtualClock clock,
        string basePath,
        string apiKey,
        Seams seams,
        IReadOnlyDictionary<string, object?>? steps = null,
        IReadOnlyDictionary<string, string>? placeholders = null
    )
    {
        this.scenario = scenario;
        this.clock = clock;
        this.basePath = basePath;
        this.apiKey = apiKey;
        this.seams = seams;
        this.steps = steps ?? new Dictionary<string, object?>(StringComparer.Ordinal);
        this.placeholders = placeholders ?? new Dictionary<string, string>(StringComparer.Ordinal);
        double? lastWindow = null;
        foreach (var spec in scenario.At("exchanges").Items())
        {
            if (spec!.At("request").At("window") is JsonArray window)
            {
                lastWindow = window[0].Num();
            }

            var exchange = new ScriptedExchange(spec.Clone()!, lastWindow ?? 0);
            Exchanges.Add(exchange);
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

    internal List<ScriptedExchange> Exchanges { get; } = [];

    internal List<string> Unexpected { get; } = [];

    /// <summary>Gets each request as it arrived, with the virtual monotonic time (ms): the in-process trace's requests.</summary>
    internal List<LoggedRequest> Log { get; } = [];

    internal int Consumed => index + lanePositions.Values.Sum();

    internal int Remaining => Exchanges.Count - Consumed;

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
            return index < Exchanges.Count ? Exchanges[index++] : null;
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

    private static Dictionary<string, List<string>> LowerHeaders(TransportRequest request)
    {
        var headers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in request.Headers)
        {
            var name = pair.Key.ToLowerInvariant();
            if (!headers.TryGetValue(name, out var list))
            {
                list = [];
                headers[name] = list;
            }

            list.Add(pair.Value);
        }

        return headers;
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

        return [.. pairs.OrderBy(pair => pair.Key, StringComparer.Ordinal)];
    }

    private static string Unescape(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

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
        var headers = LowerHeaders(request);
        headers.TryGetValue("idempotency-key", out var keys);
        var exchange = Next(method, path, keys?.FirstOrDefault());
        if (exchange is null)
        {
            Unexpected.Add($"{method} {absolute}");
            return Simple(418, "{\"message\":\"unexpected\"}");
        }

        var queryText = string.Join(
            "&",
            query.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"
            )
        );
        Log.Add(
            new LoggedRequest(
                $"{method} {path}{(queryText.Length == 0 ? string.Empty : "?" + queryText)}",
                clock.Mono,
                exchange.Lane is { } lane ? laneStarted.GetValueOrDefault(lane) : null
            )
        );
        exchange.Failures.AddRange(
            Check(exchange, method, path, query, headers, request, timeToHeaders)
        );
        return Reply(exchange, timeToHeaders, token);
    }

    private static TransportResponse Simple(int status, string text) =>
        new(status, [], new MemoryStream(Encoding.UTF8.GetBytes(text)), null, null);

    private List<string> Check(
        ScriptedExchange exchange,
        string method,
        string path,
        List<KeyValuePair<string, string>> query,
        Dictionary<string, List<string>> headers,
        TransportRequest request,
        double timeToHeaders
    )
    {
        var problems = new List<string>();
        var expected = exchange.Request;
        if (expected.At("window") is JsonArray window)
        {
            var started = exchange.Lane is { } lane ? laneStarted.GetValueOrDefault(lane) : 0;
            var elapsed = (clock.Mono - started) / 1000;
            if (!(window[0].Num() <= elapsed && elapsed <= window[1].Num()))
            {
                problems.Add(
                    $"request at {elapsed} outside window {window[0].Compact()}..{window[1].Compact()}"
                );
            }
        }

        if (expected.Has("timeToHeaders"))
        {
            var wanted = expected.At("timeToHeaders").Num() ?? 0;
            if (Math.Abs((timeToHeaders / 1000) - wanted) > 0.05)
            {
                problems.Add($"timeToHeaders {timeToHeaders / 1000} != {wanted}");
            }
        }

        if (method != expected.At("method").Str())
        {
            problems.Add($"method {method} != {expected.At("method").Str()}");
        }

        if (path != expected.At("path").Str())
        {
            problems.Add($"path {path} != {expected.At("path").Str()}");
        }

        var wantedQuery = expected
            .At("query")
            .Entries()
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToList();
        var sameQuery =
            wantedQuery.Count == query.Count
            && wantedQuery
                .Zip(query, (want, got) =>
                    want.Key == got.Key && QueryText(want.Value) == got.Value
                )
                .All(same => same);
        if (!sameQuery)
        {
            problems.Add(
                $"query {string.Join("&", query.Select(pair => pair.Key + "=" + pair.Value))} != {expected.At("query").Compact()}"
            );
        }

        CheckBody(problems, expected, request);
        foreach (var (name, wantedValue) in expected.At("headers").At("required").Entries())
        {
            headers.TryGetValue(name.ToLowerInvariant(), out var actual);
            // A required header sent more than once fails even when its first value is right.
            if (actual is { Count: > 1 })
            {
                problems.Add($"header {name} was sent {actual.Count} times");
            }

            problems.AddRange(HeaderProblems(name, actual?.FirstOrDefault(), wantedValue));
        }

        foreach (var name in expected.At("headers").At("forbidden").Strings())
        {
            if (headers.ContainsKey(name.ToLowerInvariant()))
            {
                problems.Add($"forbidden header {name}");
            }
        }

        var headerPairs = headers
            .SelectMany(pair =>
                pair.Value.Select(value => new KeyValuePair<string, string>(pair.Key, value))
            )
            .ToList();
        foreach (var name in expected.At("headers").At("exactlyOnce").Strings())
        {
            problems.AddRange(ExactlyOnceProblems(headerPairs, name));
        }

        exchange.Key = headers.TryGetValue("idempotency-key", out var found)
            ? found.FirstOrDefault()
            : null;
        if (expected.At("sameIdempotencyKeyAs").Str() is { } earlierId)
        {
            var earlier = Exchanges.FirstOrDefault(item => item.Id == earlierId);
            if (earlier is null || earlier.Key != exchange.Key)
            {
                problems.Add($"Idempotency-Key differs from exchange {earlierId}'s");
            }
        }

        return problems;
    }

    private static string QueryText(JsonNode? value) =>
        value.Str() ?? value.NumberText() ?? value.Compact();

    private static void CheckBody(
        List<string> problems,
        JsonNode expected,
        TransportRequest request
    )
    {
        var body = request.Body is null ? string.Empty : Encoding.UTF8.GetString(request.Body);
        var wanted = expected.At("body");
        if (wanted is not null)
        {
            JsonNode? actual = null;
            try
            {
                actual = JsonNode.Parse(body);
            }
            catch (System.Text.Json.JsonException)
            {
                // A body that isn't JSON never equals the expected one.
            }

            if (!Matcher.SameRequestBody(actual, wanted.At("json"), string.Empty))
            {
                problems.Add($"body {body} != {wanted.At("json").Compact()}");
            }
        }
        else if (body.Length > 0)
        {
            problems.Add("unexpected body");
        }
    }

    private List<string> HeaderProblems(string name, string? actual, JsonNode? wanted)
    {
        var text = wanted.Str();
        if (text is not null && text.StartsWith('$'))
        {
            return PlaceholderProblems(name, actual, text);
        }

        if (wanted is JsonObject)
        {
            if (wanted.Has("$ref"))
            {
                return BindingProblems(name, actual, wanted.At("$ref").Str() ?? string.Empty);
            }

            if (wanted.Has("mediaType"))
            {
                var media = actual?.Split(';')[0].Trim();
                return media == wanted.At("mediaType").Str()
                    ? []
                    : [$"header {name} {actual} mediaType {wanted.At("mediaType").Str()}"];
            }

            if (wanted.Has("pattern"))
            {
                return
                    actual is not null
                    && Regex.IsMatch(
                        actual,
                        wanted.At("pattern").Str()!,
                        RegexOptions.CultureInvariant
                    )
                    ? []
                    : [$"header {name} {actual} !~ {wanted.At("pattern").Str()}"];
            }

            if (wanted.Has("$uuid4"))
            {
                return Matcher.IsUuid4(actual) ? [] : [$"header {name} {actual} !~ uuid4"];
            }

            return [$"header {name} has unsupported expectation {wanted.Compact()}"];
        }

        return actual == text ? [] : [$"header {name} {actual} != {wanted.Compact()}"];
    }

    /// <summary>Checks a header's total number of values across every spelling of its name.</summary>
    internal static List<string> ExactlyOnceProblems(
        IEnumerable<KeyValuePair<string, string>> headers,
        string name
    )
    {
        var count = headers.Count(pair =>
            string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)
        );
        return count == 1 ? [] : [$"header {name} was sent {count} times, expected exactly once"];
    }

    /// <summary>Checks that a header occurs once and holds a version 4 UUID.</summary>
    internal static List<string> Uuid4Problems(
        IEnumerable<KeyValuePair<string, string>> headers,
        string name
    )
    {
        var values = headers
            .Where(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        return values.Count == 1 && Matcher.IsUuid4(values[0])
            ? []
            : [$"header {name} {values.FirstOrDefault()} !~ uuid4"];
    }

    private List<string> PlaceholderProblems(string name, string? actual, string text) =>
        text switch
        {
            "$apiKey" => actual == apiKey ? [] : [$"header {name} is not the API key"],
            "$sandboxKey" => actual == SandboxKey
                ? []
                : [$"header {name} {actual} != the sandbox key"],
            "$liveKey" => actual == LiveKey ? [] : [$"header {name} {actual} != the live key"],
            "$uuid4" => Matcher.IsUuid4(actual) ? [] : [$"header {name} {actual} is no UUID"],
            "$any" => actual is not null ? [] : [$"header {name} is missing"],
            "$absent" => actual is null ? [] : [$"header {name} {actual} should be absent"],
            _ when placeholders.TryGetValue(text, out var expected) => actual == expected
                ? []
                : [$"header {name} {actual} != {text}"],
            _ => [$"header {name} has unsupported placeholder {text}"],
        };

    private List<string> BindingProblems(string name, string? actual, string reference)
    {
        var parts = reference.Split('.');
        if (
            parts.Length == 3
            && parts[1] is "error" or "meta"
            && parts[2] == "idempotencyKey"
            && !steps.ContainsKey(parts[0])
            && ExchangeKey(parts[0]) is { } key
        )
        {
            return HeaderEquals(name, actual, key, reference);
        }

        object? resolved;
        try
        {
            resolved = StepCaller.Reference(reference, steps);
        }
        catch (BindingException error)
        {
            return [$"header {name} binding {reference} unresolved: {error.Message}"];
        }

        if (resolved is null)
        {
            return [$"header {name} binding {reference} is null"];
        }

        var expected =
            resolved as string
            ?? Convert.ToString(resolved, CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException(
                $"binding {reference} has no string form for header {name}"
            );
        return HeaderEquals(name, actual, expected, reference);
    }

    private static List<string> HeaderEquals(
        string name,
        string? actual,
        string expected,
        string reference
    ) => actual == expected ? [] : [$"header {name} {actual} != binding {reference}"];

    private string? ExchangeKey(string stepId) =>
        Exchanges
            .LastOrDefault(exchange =>
                exchange.Key is not null && exchange.Spec.At("step").Str() == stepId
            )
            ?.Key;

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
