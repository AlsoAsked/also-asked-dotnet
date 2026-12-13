using System;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Errors;

/// <summary>What the SDK knows about one wire error type of <c>contract/errors.json</c>.</summary>
/// <param name="Wire">The body's <c>status</c> string.</param>
/// <param name="Create">Builds the error class the type maps to, from its message, its detail, the reply and the parsed body.</param>
/// <param name="ProvesNoSearchAt">The HTTP status at which a POST /search answered with this type created no search, so no outcome is unknown; 0 for a type that never proves it.</param>
/// <param name="Retryable">Whether the error is retryable whatever the HTTP status.</param>
internal sealed record ErrorType(
    string Wire,
    Func<string, ApiDetail, Reply, TypedBody, ApiException> Create,
    int ProvesNoSearchAt = 0,
    bool Retryable = false
)
{
    /// <summary>Gets a value indicating whether the type proves no search exists when it comes with the right status.</summary>
    internal bool ProvesNoSearch => ProvesNoSearchAt != 0;
}
