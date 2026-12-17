using System;
using System.Text.Json;
using AlsoAsked.Internal.Decoding;

namespace AlsoAsked.Internal.WebhookEvents;

/// <summary>Decodes a verified webhook body into a <see cref="WebhookEvent"/>.</summary>
internal static class WebhookDecode
{
    /// <summary>Decodes the body; a body without <c>event_id</c> came through API v1 and is rejected.</summary>
    internal static WebhookEvent Decode(ReadOnlySpan<byte> raw)
    {
        using var document = WireReader.ParseObject(raw.ToArray());
        var root = document.RootElement;
        if (!root.TryGetProperty("event_id", out var eventIdElement))
        {
            throw new WebhookMalformedBodyException(
                "The webhook body has no event_id: the search was created through API v1, which this SDK doesn't decode."
            );
        }

        if (eventIdElement.ValueKind != JsonValueKind.String)
        {
            throw new DecodeException("The body's event_id is not a string.");
        }

        return new WebhookEvent
        {
            EventId = eventIdElement.GetString()!,
            Format = WebhookFormat.V11,
            Type = Text(root, "event_type"),
            Environment = Text(root, "environment"),
            Search = WireReader.DecodeSearch(root, null),
        };
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
