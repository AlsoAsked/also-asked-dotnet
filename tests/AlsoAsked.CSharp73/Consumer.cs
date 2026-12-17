using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace AlsoAsked.CSharp73
{
    /// <summary>
    /// Calls a .NET Framework project on C# 7.3 makes. The build is the check: init-only setters fail with CS8370, and
    /// an ambiguous webhook overload with CS0121.
    /// </summary>
    public static class Consumer
    {
        private static readonly string[] Terms = { "coffee" };

        private static readonly string[] SignatureValues = { "t=0,v1=0" };

        /// <summary>Sets the client options in an object initialiser.</summary>
        /// <returns>The client.</returns>
        public static AlsoAskedClient CreateClient()
        {
            var options = new AlsoAskedClientOptions
            {
                Environment = ApiEnvironment.Sandbox,
                BaseUrl = new Uri("https://sandbox.alsoaskedapi.com/v1.1"),
                RequestTimeout = TimeSpan.FromSeconds(30),
                MaxRetries = 2,
                MaxRetryWait = TimeSpan.FromSeconds(60),
                UserAgentSuffix = "consumer/1.0",
            };
            options.MaxRetries = 3;
            return new AlsoAskedClient("aa-sandbox-example", options);
        }

        /// <summary>Sets the search options in an object initialiser and after it.</summary>
        /// <param name="client">The client.</param>
        /// <returns>The search.</returns>
        public static Task<Search> StartSearch(AlsoAskedClient client)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            var options = new SearchOptions
            {
                Language = Language.En,
                Region = Region.Gb,
                Depth = 2,
                Fresh = false,
                NotifyWebhooks = true,
                IdempotencyKey = "order-1234",
            };
            options.Depth = 3;
            return client.StartSearchAsync(Terms, options);
        }

        /// <summary>Passes per-call overrides in a C# 7.3 object initialiser.</summary>
        /// <param name="client">The client.</param>
        /// <returns>The account.</returns>
        public static Task<Account> GetAccount(AlsoAskedClient client)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            var requestOptions = new RequestOptions
            {
                RequestTimeout = TimeSpan.FromSeconds(30),
                MaxRetries = 2,
                MaxRetryWait = TimeSpan.FromSeconds(60),
            };
            requestOptions.MaxRetries = 3;
            return client.GetAccountAsync(requestOptions);
        }

        /// <summary>Verifies with string-valued and multi-valued headers.</summary>
        /// <param name="rawBody">The body.</param>
        /// <param name="signingKey">The signing key.</param>
        /// <returns>The events.</returns>
        public static WebhookEvent[] Verify(byte[] rawBody, string signingKey)
        {
            var single = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "X-AlsoAsked-Signature", "t=0,v1=0" },
            };
            var multiple = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "X-AlsoAsked-Signature", SignatureValues },
            };
            return new[]
            {
                Webhooks.Verify(rawBody, single, signingKey),
                Webhooks.Verify(rawBody, multiple, signingKey),
            };
        }

        /// <summary>Verifies a stream with string-valued and multi-valued headers.</summary>
        /// <param name="body">The body.</param>
        /// <param name="signingKey">The signing key.</param>
        /// <returns>The event.</returns>
        public static async Task<WebhookEvent> VerifyAsync(Stream body, string signingKey)
        {
            IReadOnlyDictionary<string, string> single = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase
            );
            IReadOnlyDictionary<string, IReadOnlyList<string>> multiple = new Dictionary<
                string,
                IReadOnlyList<string>
            >(StringComparer.OrdinalIgnoreCase);
            await Webhooks.VerifyAsync(body, multiple, signingKey).ConfigureAwait(false);
            return await Webhooks.VerifyAsync(body, single, signingKey).ConfigureAwait(false);
        }
    }
}
