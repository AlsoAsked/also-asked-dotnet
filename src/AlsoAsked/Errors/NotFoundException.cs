using System;

namespace AlsoAsked;

/// <summary>The search isn't in the search history (404).</summary>
public sealed class NotFoundException : ApiException
{
    internal NotFoundException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
