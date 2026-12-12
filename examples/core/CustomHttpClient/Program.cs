// snippet:start custom_http_client op.getAccount option.httpClient
using AlsoAsked;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder
    .Services.AddHttpClient("alsoasked")
    .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() =>
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        }
    )
    .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton(services =>
{
    var http = services.GetRequiredService<IHttpClientFactory>().CreateClient("alsoasked");
    return AlsoAskedClient.FromEnvironmentVariables(
        new AlsoAskedClientOptions { HttpClient = http }
    );
});

// The factory logs every request at Information, with the URL; keep that out of this example's output.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

using var host = builder.Build();
var client = host.Services.GetRequiredService<AlsoAskedClient>();
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
// snippet:end
