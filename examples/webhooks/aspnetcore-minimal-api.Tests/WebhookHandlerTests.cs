using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Channels;
using AlsoAsked.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AspNetCoreMinimalApi.Tests;

/// <summary>The README's webhook handler, built in memory and sent bodies signed with <see cref="WebhookSigner"/>.</summary>
public sealed class WebhookHandlerTests : IDisposable
{
    private const string SigningKey =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private readonly string? previousApiKey = Environment.GetEnvironmentVariable(
        "ALSOASKED_API_KEY"
    );
    private readonly string? previousSigningKey = Environment.GetEnvironmentVariable(
        "ALSOASKED_WEBHOOK_SIGNING_KEY"
    );
    private readonly WebApplicationFactory<Program> factory;

    public WebhookHandlerTests()
    {
        // The handler reads both at start-up and builds its client from the environment.
        Environment.SetEnvironmentVariable(
            "ALSOASKED_API_KEY",
            "aa-sandbox-" + new string('0', 40)
        );
        Environment.SetEnvironmentVariable("ALSOASKED_WEBHOOK_SIGNING_KEY", SigningKey);
        factory = new WebApplicationFactory<Program>();
    }

    public void Dispose()
    {
        factory.Dispose();
        Environment.SetEnvironmentVariable("ALSOASKED_API_KEY", previousApiKey);
        Environment.SetEnvironmentVariable("ALSOASKED_WEBHOOK_SIGNING_KEY", previousSigningKey);
    }

    private static byte[] Body(string environment) =>
        Encoding.UTF8.GetBytes(
            Encoding
                .UTF8.GetString(WebhookSigner.SampleBody.Span)
                .Replace(
                    "\"environment\":\"live\"",
                    $"\"environment\":\"{environment}\"",
                    StringComparison.Ordinal
                )
        );

    private async Task<HttpStatusCode> PostAsync(
        byte[] body,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? headers
    )
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/alsoasked")
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        foreach (
            var (name, values) in headers
                ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        )
        {
            request.Headers.TryAddWithoutValidation(name, values);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private List<string> Queued()
    {
        var queue = factory.Services.GetRequiredService<Channel<string>>();
        var ids = new List<string>();
        while (queue.Reader.TryRead(out var id))
        {
            ids.Add(id);
        }

        return ids;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Signed(
        byte[] body,
        DateTimeOffset? at = null
    ) => WebhookSigner.SignWebhookForTesting(body, SigningKey, at ?? DateTimeOffset.UtcNow);

    [Fact]
    public async Task AValidEventOfThisEnvironmentIsQueuedAndAcknowledged()
    {
        var body = Body("sandbox");

        var status = await PostAsync(body, Signed(body));

        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Equal([SearchId], Queued());
    }

    [Fact]
    public async Task ATamperedBodyIsRejectedAndNotQueued()
    {
        var body = Body("sandbox");
        var headers = Signed(body);
        body[^3] ^= 0x01;

        var status = await PostAsync(body, headers);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AStaleEventIsRejectedAndNotQueued()
    {
        var body = Body("sandbox");

        var status = await PostAsync(body, Signed(body, DateTimeOffset.UtcNow.AddMinutes(-10)));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task ADeliveryWithoutSignatureHeadersIsRejected()
    {
        var status = await PostAsync(Body("sandbox"), null);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AnEventOfTheOtherEnvironmentIsAcknowledgedAndIgnored()
    {
        var body = Body("live");

        var status = await PostAsync(body, Signed(body));

        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AnAuthenticBodyThatIsNotAnEventIsAcknowledgedSoItIsNotRedelivered()
    {
        var body = "[]"u8.ToArray();

        var status = await PostAsync(body, Signed(body));

        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Empty(Queued());
    }
}
