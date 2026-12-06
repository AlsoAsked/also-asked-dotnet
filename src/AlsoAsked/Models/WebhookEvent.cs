namespace AlsoAsked;

/// <summary>A verified webhook event.</summary>
public sealed class WebhookEvent
{
    internal WebhookEvent() { }

    /// <summary>Gets the event ID, the same on every retry of a delivery; deduplicate on it. <see langword="null"/> for a v1 body.</summary>
    public string? EventId { get; internal init; }

    /// <summary>Gets the body format, <see cref="WebhookFormat.V11"/> or <see cref="WebhookFormat.V1"/>.</summary>
    public string Format { get; internal init; } = string.Empty;

    /// <summary>Gets the event type from the signed body, a <see cref="WebhookEventType"/> value, or <see langword="null"/> for a v1 body. Branch on <see cref="Search"/>'s status, not on this.</summary>
    public string? Type { get; internal init; }

    /// <summary>Gets the environment from the signed body, <see cref="ApiEnvironment.Live"/> or <see cref="ApiEnvironment.Sandbox"/>, or <see langword="null"/> for a v1 body.</summary>
    public string? Environment { get; internal init; }

    /// <summary>Gets the search the event is about.</summary>
    public Search Search { get; internal init; } = null!;
}
