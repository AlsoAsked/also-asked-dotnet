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
    public void TheManifestsConditionsLeaveOutExactlyTheExpectedSocketPasses()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        List<string> LeftOut(bool netFramework) =>
            Corpus
                .Manifest.SelectMany(entry =>
                    (entry.Cases.Count == 0 ? [null] : entry.Cases.Select(c => (ManifestCase?)c))
                        .Where(c =>
                            (entry.OnlyFor?.Contains("dotnet") ?? true)
                            && (c?.OnlyFor?.Contains("dotnet") ?? true)
                        )
                        .SelectMany(c =>
                            Corpus
                                .LeftOutPasses(entry, c, netFramework)
                                .Keys.Select(pass =>
                                    $"{(c is null ? entry.Id : $"{entry.Id}#{c.Name}")} {pass}"
                                )
                        )
                )
                .Order(System.StringComparer.Ordinal)
                .ToList();

        var dotnet = LeftOut(false);
        var framework = LeftOut(true);

        // A condition leaves out only the socket pass: the in-process pass, and every negative control, always run.
        Assert.Equal(["requests/secrets-redaction#injected socket"], dotnet);
        Assert.Equal(
            [
                "clock/429-sleep-returns-late-after-ambiguous-post socket",
                "edge/reset-on-get-search socket",
                "faults/failures-on-delete-search#429-then-two-lost socket",
                "faults/failures-on-delete-search#three-lost socket",
                "faults/failures-on-delete-search#typed-500-then-two-lost socket",
                "faults/failures-on-get-search#429-then-two-lost socket",
                "faults/failures-on-get-search#three-lost socket",
                "faults/failures-on-get-search#typed-500-then-two-lost socket",
                "faults/failures-on-iterate-searches-page-2#429-then-two-lost socket",
                "faults/failures-on-iterate-searches-page-2#three-lost socket",
                "faults/failures-on-iterate-searches-page-2#typed-500-then-two-lost socket",
                "faults/failures-on-list-searches#429-then-two-lost socket",
                "faults/failures-on-list-searches#three-lost socket",
                "faults/failures-on-list-searches#typed-500-then-two-lost socket",
                "faults/failures-on-perform-search-poll#three-lost socket",
                "faults/failures-on-perform-search-poll#typed-500-then-two-lost socket",
                "faults/reset-after-answered-attempt socket",
                "faults/reset-before-write socket",
                "idempotency/first-request-never-arrived socket",
                "lifecycle/delete-confirming-get-retried#get-reset-then-deleted socket",
                "lifecycle/poll-fails-after-retried-post#three-resets socket",
                "lifecycle/poll-faults-after-success socket",
                "rate-limits/malformed-retry-after#asctime socket",
                "rate-limits/malformed-retry-after#imf-fixdate-without-gmt socket",
                "rate-limits/malformed-retry-after#impossible-date socket",
                "rate-limits/malformed-retry-after#rfc850 socket",
                "rate-limits/malformed-retry-after#wrong-weekday socket",
                "rate-limits/retry-after-with-malformed-date-header#rfc850-date socket",
                "requests/secrets-redaction#injected socket",
                "requests/secrets-redaction#readme-form socket",
                "requests/secrets-redaction#sdk socket",
                "wire/reset-after-write socket",
                "wire/reset-before-write socket",
            ],
            framework
        );
    }

    [Fact]
    public void ANegativeControlLeavesOutNoPassEvenWithAnUnmetCondition()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        ManifestEntry Entry(string tag) =>
            new("controls/example", "example.json", [tag], null, NoRedirect, []);

        Assert.Equal(["socket"], Corpus.LeftOutPasses(Entry("synthetic"), null).Keys);
        Assert.Empty(Corpus.LeftOutPasses(Entry("negative-control"), null));
    }
}
