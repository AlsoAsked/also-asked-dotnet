using System;
using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace AlsoAsked.Tests;

public sealed class StubTests
{
    [Fact]
    public void LocaleConstantsHoldTheWireCodes()
    {
        Assert.Equal("zh-CN", Language.ZhCN);
        Assert.Equal("gb", Region.Gb);
    }

    [Fact]
    public void TestsRunAgainstTheExpectedBuild()
    {
        var framework = typeof(AlsoAskedClient)
            .Assembly.GetCustomAttribute<TargetFrameworkAttribute>()
            ?.FrameworkName;
#if ALSOASKED_NETSTANDARD_BUILD
        Assert.Equal(".NETStandard,Version=v2.0", framework);
#else
        Assert.Equal(".NETCoreApp,Version=v10.0", framework);
#endif
    }

    [Fact]
    public void ClientIsAStub()
    {
        Assert.Throws<NotImplementedException>(() => new AlsoAskedClient("aa-sandbox-example"));
    }
}
