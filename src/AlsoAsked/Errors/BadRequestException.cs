using System;

namespace AlsoAsked;

/// <summary>The request body wasn't valid JSON (400).</summary>
public sealed class BadRequestException : ApiException
{
    internal BadRequestException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
