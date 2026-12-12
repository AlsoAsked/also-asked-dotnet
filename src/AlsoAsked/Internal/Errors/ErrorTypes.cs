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
        new("missing_api_key", (message, _, _) => new AuthenticationException(message)),
        new("api_access_disabled", (message, _, _) => new AuthenticationException(message)),
        new("invalid_api_key", (message, _, _) => new AuthenticationException(message)),
        new("insufficient_plan", (message, _, _) => new InsufficientPlanException(message)),
        new(
            "insufficient_credits",
            (message, _, _) => new InsufficientCreditsException(message),
            ProvesNoSearch: true
        ),
        new(
            "invalid_body",
            (message, _, _) => new BadRequestException(message),
            ProvesNoSearch: true
        ),
        new("not_found", (message, _, _) => new NotFoundException(message)),
        new("unknown_endpoint", (message, _, _) => new UnknownEndpointException(message)),
        new("method_not_allowed", (message, reply, _) =>
            new MethodNotAllowedException(message) { Allow = reply.Header("Allow") }
        ),
        new(
            "validation",
            (message, _, body) => new ValidationException(message) { FieldErrors = body.Errors },
            ProvesNoSearch: true
        ),
        new(
            "idempotency_key_mismatch",
            (message, _, _) => new IdempotencyKeyMismatchException(message),
            ProvesNoSearch: true
        ),
        new(
            "rate_limit_exceeded",
            (message, _, _) => new RateLimitException(message),
            Retryable: true
        ),
        new("internal_server", (message, _, _) => new ServerException(message), Retryable: true),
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
