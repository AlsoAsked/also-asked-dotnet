using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

public sealed class BuildTests
{
    [Fact]
    public void LocaleConstantsHoldTheWireCodes()
    {
        if (!Corpus.Present)
        {
            const string Message =
                "The conformance directory is empty; run `git submodule update --init`.";
            if (Corpus.InCi)
            {
                Assert.Fail(Message);
            }

            Assert.Skip(Message);
        }

        var spec = JsonUtil
            .ReadFile(Path.Combine(Corpus.ConformanceDir, "spec", "locales.json"))
            .At("language")
            .At("codes")
            .Items()
            .Select(item => item.At("code").Str()!)
            .Concat(
                JsonUtil
                    .ReadFile(Path.Combine(Corpus.ConformanceDir, "spec", "locales.json"))
                    .At("region")
                    .At("codes")
                    .Items()
                    .Select(item => item.At("code").Str()!)
            )
            .Order(StringComparer.Ordinal)
            .ToList();
        var actual = new List<string>();
        foreach (var type in new[] { typeof(Language), typeof(Region) })
        {
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.IsLiteral && field.GetRawConstantValue() is string code)
                {
                    actual.Add(code);
                }
            }
        }

        Assert.Equal(spec, actual.Order(StringComparer.Ordinal));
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

#if !ALSOASKED_NET481
    [Fact]
    public void CoverageSourceRootMappingCoversTheLibraryReference()
    {
        var assemblyName = typeof(BuildTests).Assembly.GetName().Name;
        var path = Path.Combine(
            AppContext.BaseDirectory,
            ".msCoverageExtensionSourceRootsMapping_" + assemblyName
        );

        Assert.True(File.Exists(path), $"Expected coverage source-root mapping at {path}.");
        var mapping = File.ReadAllText(path);
        Assert.Contains("AlsoAsked.csproj|", mapping, StringComparison.Ordinal);
    }
#endif
}
