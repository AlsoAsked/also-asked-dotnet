using System;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Errors;

/// <summary>What the SDK knows about one wire error type of <c>contract/errors.json</c>.</summary>
/// <param name="Wire">The body's <c>status</c> string.</param>
/// <param name="Create">Builds the error class the type maps to, from its message, its detail, the reply and the parsed body.</param>
/// <param name="ProvesNoSearch">Whether a POST /search answered with it created no search, so no outcome is unknown.</param>
/// <param name="Retryable">Whether the error is retryable whatever the HTTP status.</param>
internal sealed record ErrorType(
    string Wire,
    Func<string, ApiDetail, Reply, TypedBody, ApiException> Create,
    bool ProvesNoSearch = false,
    bool Retryable = false
);
