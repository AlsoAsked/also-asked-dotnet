using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>The server rejected an input (422); <see cref="FieldErrors"/> names each field.</summary>
public sealed class ValidationException : ApiException
{
    internal ValidationException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the body's field errors, with wire field names; empty when the body had none.</summary>
    public IReadOnlyList<FieldError> FieldErrors { get; internal init; } = [];
}
