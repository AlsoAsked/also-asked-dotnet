using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tools.SandboxSmoke;

/// <summary>Counts the requests that pass through it.</summary>
internal sealed class CountingHandler : DelegatingHandler
{
    private int count;

    internal CountingHandler()
        : base(new SocketsHttpHandler { AllowAutoRedirect = false }) { }

    internal int Count => Volatile.Read(ref count);

    internal void Reset() => Interlocked.Exchange(ref count, 0);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Interlocked.Increment(ref count);
        return base.SendAsync(request, cancellationToken);
    }
}
