using System;

namespace AlsoAsked.Internal.Requests;

/// <summary>The API's URL paths.</summary>
internal static class Paths
{
    /// <summary>Returns the path of one search.</summary>
    /// <param name="searchId">The search ID.</param>
    /// <returns>The path, with the ID escaped.</returns>
    internal static string Search(string searchId) => "/search/" + Uri.EscapeDataString(searchId);
}
