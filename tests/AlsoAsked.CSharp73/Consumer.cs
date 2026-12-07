using System;
using System.Threading.Tasks;

namespace AlsoAsked.CSharp73
{
    /// <summary>
    /// Calls a .NET Framework project on C# 7.3 makes. The build is the check: init-only setters fail with
    /// CS8370.
    /// </summary>
    public static class Consumer
    {
        private static readonly string[] Terms = { "coffee" };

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
    }
}
