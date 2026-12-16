using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Serialises the one test that mutates the process environment.</summary>
[CollectionDefinition("ProcessEnvironment", DisableParallelization = true)]
public sealed class ProcessEnvironmentFixture { }
