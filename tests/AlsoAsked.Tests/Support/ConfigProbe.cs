using System;
using AlsoAsked.Internal.Configuration;

namespace AlsoAsked.Tests.Support;

/// <summary>A probe that hands the resolved configuration to a callback.</summary>
internal sealed class ConfigProbe(Action<ClientConfig> onResolved) : ITestProbe
{
    public void ConfigResolved(ClientConfig config) => onResolved(config);
}
