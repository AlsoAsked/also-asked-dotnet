using System.Collections.Generic;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The server rejected an input (422); <see cref="FieldErrors"/> names each field.</summary>
public sealed class ValidationException : ApiException
{
    internal ValidationException(
        string message,
        ApiDetail detail,
        IReadOnlyList<FieldError> fieldErrors
    )
        : base(message, detail) => FieldErrors = fieldErrors;

    /// <summary>Gets the body's field errors, with wire field names; empty when the body had none.</summary>
    public IReadOnlyList<FieldError> FieldErrors { get; }
}
