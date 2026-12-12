using System.Collections.Generic;
using System.Linq;
using Xunit.Sdk;
using Xunit.v3;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Runs the test that writes and checks the results file after every other test of its class.</summary>
public sealed class ResultsLastOrderer : ITestCaseOrderer
{
    public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(
        IReadOnlyCollection<TTestCase> testCases
    )
        where TTestCase : notnull, ITestCase =>
        [
            .. testCases.OrderBy(testCase =>
                (testCase as IXunitTestCase)?.TestMethod.MethodName
                == nameof(ConformanceTests.ResultsFileSatisfiesTheContractCheck)
                    ? 1
                    : 0
            ),
        ];
}
