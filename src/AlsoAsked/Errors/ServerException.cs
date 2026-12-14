using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The API failed with a typed server error (500). The request that got it created no charged search, or its incomplete terms were set to error and refunded. Retryable, but not from <see cref="AlsoAskedClient.PerformSearchAsync"/> once the search exists (see <see cref="AlsoAskedException.Retryable"/>).</summary>
public sealed class ServerException : ApiException
{
    internal ServerException(string message, ApiDetail detail)
        : base(message, detail) { }
}
