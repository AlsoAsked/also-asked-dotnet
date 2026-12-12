using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The <c>requires</c> conditions of the manifest, decided for .NET and for .NET Framework.</summary>
public sealed class RequirementTests
{
    private const string NoResend =
        "the HTTP stack doesn't resend a request after a connection reset";
    private const string RawRetryAfter = "the HTTP stack gives the raw Retry-After header text";
    private const string NoRedirect = "the stack's default HTTP client doesn't follow a redirect";

    [Theory]
    [InlineData(NoResend, false, true)]
    [InlineData(NoResend, true, false)]
    [InlineData(RawRetryAfter, false, true)]
    [InlineData(RawRetryAfter, true, false)]
    [InlineData(NoRedirect, false, false)]
    [InlineData(NoRedirect, true, false)]
    [InlineData("brotli is importable", false, false)]
    [InlineData("a condition no runner knows", true, true)]
    public void EachConditionHoldsOrNotOnEachRuntime(
        string requirement,
        bool netFramework,
        bool holds
    )
    {
        Assert.Equal(holds, Corpus.RuntimeMeets(requirement, netFramework));
    }

    [Fact]
    public void TheManifestsConditionsMakeExactlyTheExpectedCasesNotApplicable()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        List<string> NotApplicable(bool netFramework) =>
            Corpus
                .Manifest.SelectMany(entry =>
                    (entry.Cases.Count == 0 ? [null] : entry.Cases.Select(c => (ManifestCase?)c))
                        .Where(c =>
                            Corpus.UnmetRequirement(entry, c, netFramework) is not null
                            && (entry.OnlyFor?.Contains("dotnet") ?? true)
                            && (c?.OnlyFor?.Contains("dotnet") ?? true)
                        )
                        .Select(c => c is null ? entry.Id : $"{entry.Id}#{c.Name}")
                )
                .Order(System.StringComparer.Ordinal)
                .ToList();

        var dotnet = NotApplicable(false);
        var framework = NotApplicable(true);

        Assert.Equal(["requests/secrets-redaction#injected"], dotnet);
        Assert.Equal(
            [
                "edge/reset-on-get-search",
                "faults/reset-before-write",
                "idempotency/first-request-never-arrived",
                "lifecycle/poll-faults-after-success",
                "rate-limits/malformed-retry-after#asctime",
                "rate-limits/malformed-retry-after#imf-fixdate-without-gmt",
                "rate-limits/malformed-retry-after#rfc850",
                "requests/secrets-redaction#injected",
                "requests/secrets-redaction#readme-form",
                "requests/secrets-redaction#sdk",
                "wire/reset-after-write",
                "wire/reset-before-write",
            ],
            framework
        );
    }
}
