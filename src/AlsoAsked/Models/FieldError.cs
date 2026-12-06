namespace AlsoAsked;

/// <summary>One field's problem in a <see cref="ValidationException"/>.</summary>
public sealed class FieldError
{
    internal FieldError() { }

    /// <summary>Gets the wire field name, such as <c>terms.0</c> or <c>depth</c>, or <see langword="null"/> when the problem isn't tied to a field.</summary>
    public string? Field { get; internal init; }

    /// <summary>Gets the server's message for the field.</summary>
    public string Message { get; internal init; } = string.Empty;
}
