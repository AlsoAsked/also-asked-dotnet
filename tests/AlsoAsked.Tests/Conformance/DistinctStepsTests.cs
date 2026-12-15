using System;
using System.Collections.Generic;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The <c>distinctSteps</c> expectation of a scenario.</summary>
public sealed class DistinctStepsTests
{
    [Fact]
    public void EqualValuesFail()
    {
        var steps = new Dictionary<string, object?>
        {
            ["s1"] = "2b5d3c1e-8f4a-4c6b-9d2e-1a3f5b7c9d0e",
            ["s2"] = "2b5d3c1e-8f4a-4c6b-9d2e-1a3f5b7c9d0e",
        };

        var failures = OutcomeChecker.CheckDistinctSteps(["s1", "s2"], steps);

        Assert.NotEmpty(failures);
    }

    [Fact]
    public void DistinctUuidsPass()
    {
        var steps = new Dictionary<string, object?>
        {
            ["s1"] = "2b5d3c1e-8f4a-4c6b-9d2e-1a3f5b7c9d0e",
            ["s2"] = "6e8f0a2b-4c6d-4e8f-a0b2-c4d6e8f0a2b4",
        };

        Assert.Empty(OutcomeChecker.CheckDistinctSteps(["s1", "s2"], steps));
    }

    [Fact]
    public void AListedStepWithoutAValueFails()
    {
        var steps = new Dictionary<string, object?>
        {
            ["s1"] = "2b5d3c1e-8f4a-4c6b-9d2e-1a3f5b7c9d0e",
            ["s2"] = new InvalidOperationException("no value"),
            ["s3"] = null,
        };

        Assert.NotEmpty(OutcomeChecker.CheckDistinctSteps(["missing"], steps));
        Assert.NotEmpty(OutcomeChecker.CheckDistinctSteps(["s2"], steps));
        Assert.NotEmpty(OutcomeChecker.CheckDistinctSteps(["s3"], steps));
    }
}
