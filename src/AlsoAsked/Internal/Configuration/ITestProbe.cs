namespace AlsoAsked.Internal.Configuration;

/// <summary>What a test observes of a client; null in production.</summary>
internal interface ITestProbe
{
    /// <summary>Called once with the configuration a client resolved.</summary>
    /// <param name="config">The resolved configuration.</param>
    public void ConfigResolved(ClientConfig config);
}
