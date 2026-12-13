using System.Collections.Generic;
using System.Linq;

namespace AlsoAsked.Internal.Errors;

/// <summary>
/// The one list of the contract's typed API errors: the class each wire type maps to, whether it proves a POST
/// /search created nothing, and whether it is retryable by its type. A test compares it with
/// <c>conformance/contract/errors.json</c>.
/// </summary>
internal static class ErrorTypes
{
    private static readonly ErrorType[] Known =
    [
        new("missing_api_key", (message, detail, _, _) =>
            new AuthenticationException(message, detail)
        ),
        new("api_access_disabled", (message, detail, _, _) =>
            new AuthenticationException(message, detail)
        ),
        new("invalid_api_key", (message, detail, _, _) =>
            new AuthenticationException(message, detail)
        ),
        new("insufficient_plan", (message, detail, _, _) =>
            new InsufficientPlanException(message, detail)
        ),
        new(
            "insufficient_credits",
            (message, detail, _, _) => new InsufficientCreditsException(message, detail),
            ProvesNoSearchAt: 402
        ),
        new(
            "invalid_body",
            (message, detail, _, _) => new BadRequestException(message, detail),
            ProvesNoSearchAt: 400
        ),
        new("not_found", (message, detail, _, _) => new NotFoundException(message, detail)),
        new("unknown_endpoint", (message, detail, _, _) =>
            new UnknownEndpointException(message, detail)
        ),
        new("method_not_allowed", (message, detail, reply, _) =>
            new MethodNotAllowedException(message, detail, reply.Header("Allow"))
        ),
        new(
            "validation",
            (message, detail, _, body) => new ValidationException(message, detail, body.Errors),
            ProvesNoSearchAt: 422
        ),
        new(
            "idempotency_key_mismatch",
            (message, detail, _, _) => new IdempotencyKeyMismatchException(message, detail),
            ProvesNoSearchAt: 422
        ),
        new(
            "rate_limit_exceeded",
            (message, detail, _, _) => new RateLimitException(message, detail),
            Retryable: true
        ),
        new(
            "internal_server",
            (message, detail, _, _) => new ServerException(message, detail),
            Retryable: true
        ),
    ];

    private static readonly Dictionary<string, ErrorType> ByWire = Known.ToDictionary(
        type => type.Wire,
        System.StringComparer.Ordinal
    );

    /// <summary>Gets every typed error the SDK knows.</summary>
    internal static IReadOnlyCollection<ErrorType> All => Known;

    /// <summary>Returns the entry for a body's <c>status</c>, or null for no type or a type the SDK doesn't know.</summary>
    internal static ErrorType? Find(string? wire) =>
        wire is not null && ByWire.TryGetValue(wire, out var type) ? type : null;
}
