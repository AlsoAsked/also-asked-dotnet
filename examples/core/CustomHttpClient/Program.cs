// snippet:start custom_http_client op.getAccount option.httpClient
using System.Net;
using AlsoAsked;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);

// Don't add a resilience handler (for example AddStandardResilienceHandler, which Aspire
// ServiceDefaults adds to every factory client): its 10-second attempt timeout is invisible to
// the SDK, cuts a synchronous one-term PerformSearchAsync POST short, and makes the SDK resend
// the search asynchronously. The SDK retries by the API's own rules.
builder
    .Services.AddHttpClient("alsoasked")
    .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() =>
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.All,
        }
    )
    .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton(services =>
    AlsoAskedClient.FromEnvironmentVariables(
        new AlsoAskedClientOptions
        {
            HttpClient = services
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("alsoasked"),
        }
    )
);

// The factory logs every request at Information, with the URL; keep that out of this example's output.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

using var host = builder.Build();
var client = host.Services.GetRequiredService<AlsoAskedClient>();
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
// snippet:end
