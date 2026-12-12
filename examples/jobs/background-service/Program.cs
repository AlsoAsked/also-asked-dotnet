// snippet:start queue_job op.performSearch helper.newIdempotencyKey
using System.Threading.Channels;
using AlsoAsked;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<ConsoleLifetimeOptions>(options =>
    options.SuppressStatusMessages = true
);
builder.Services.AddSingleton(_ => AlsoAskedClient.FromEnvironmentVariables());
builder.Services.AddSingleton(Channel.CreateUnbounded<SearchJob>());
builder.Services.AddHostedService<SearchWorker>();
using var host = builder.Build();

// Create the key when the job is created and store it with the job. A redelivered job passes the same key,
// so the search is replayed, not charged twice.
var client = host.Services.GetRequiredService<AlsoAskedClient>();
var jobs = host.Services.GetRequiredService<Channel<SearchJob>>();
await jobs.Writer.WriteAsync(
    new SearchJob(["When to plant out broad beans?"], client.NewIdempotencyKey())
);
jobs.Writer.Complete();

await host.RunAsync();

internal sealed record SearchJob(IReadOnlyList<string> Terms, string IdempotencyKey);

internal sealed class SearchWorker(
    AlsoAskedClient client,
    Channel<SearchJob> jobs,
    IHostApplicationLifetime lifetime,
    ILogger<SearchWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in jobs.Reader.ReadAllAsync(stoppingToken))
        {
            var search = await client.PerformSearchAsync(
                job.Terms,
                new SearchOptions { IdempotencyKey = job.IdempotencyKey },
                cancellationToken: stoppingToken
            );
            logger.LogInformation("{SearchId}: {Status}", search.Id, search.Status);
        }
        lifetime.StopApplication();
    }
}
// snippet:end
