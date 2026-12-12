using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Support;

/// <summary>An <see cref="HttpMessageHandler"/> that answers from a function and records what it was sent.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<SeenRequest, CancellationToken, Task<HttpResponseMessage>> answer;

    internal StubHandler(Func<SeenRequest, CancellationToken, Task<HttpResponseMessage>> answer) =>
        this.answer = answer;

    internal StubHandler(Func<SeenRequest, HttpResponseMessage> answer)
        : this((request, _) => Task.FromResult(answer(request))) { }

    internal List<SeenRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            headers[header.Key] = string.Join(", ", header.Value);
        }

        var body = request.Content is null
            ? string.Empty
            : Encoding.UTF8.GetString(
#if ALSOASKED_NET481
                await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false)
#else
                await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)
#endif
            );
        var seen = new SeenRequest(
            request.Method,
            request.RequestUri!,
            headers,
            request.Content?.Headers.ContentType?.ToString(),
            body
        );
        Requests.Add(seen);
        var response = await answer(seen, cancellationToken).ConfigureAwait(false);
        response.RequestMessage ??= request;
        return response;
    }
}
