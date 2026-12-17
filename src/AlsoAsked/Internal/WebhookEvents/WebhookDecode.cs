using System;
using System.Collections.Generic;
using System.Text.Json;
using AlsoAsked.Internal.Decoding;

namespace AlsoAsked.Internal.WebhookEvents;

/// <summary>Decodes a verified webhook body into a <see cref="WebhookEvent"/>.</summary>
internal static class WebhookDecode
{
    /// <summary>Decodes the body; a body without <c>event_id</c> came through API v1 and is rejected.</summary>
    internal static WebhookEvent Decode(ReadOnlySpan<byte> raw)
    {
        var envelope = Scan(raw);
        if (!envelope.HasEventId)
        {
            throw new WebhookMalformedBodyException(
                "The webhook body has no event_id: the search was created through API v1, which this SDK doesn't decode."
            );
        }

        var dto = WireReader.ReadSearch(raw.ToArray());

        return new WebhookEvent
        {
            EventId = envelope.EventId,
            Format = WebhookFormat.V11,
            Type = envelope.EventType,
            Environment = envelope.Environment,
            Search = Mapper.ToSearch(dto, null),
        };
    }

    // Reads the whole body once, without building a tree: it must be a JSON object, and the three envelope fields
    // of a v1.1 event sit at its top level.
    private static Envelope Scan(ReadOnlySpan<byte> raw)
    {
        var hasEventId = false;
        string? eventId = null;
        string? eventType = null;
        string? environment = null;
        try
        {
            var reader = new Utf8JsonReader(raw);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                throw new DecodeException("The body is not a JSON object.");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                if (!names.Add(name))
                {
                    throw new DecodeException("The body repeats a property.");
                }

                reader.Read();
                var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                switch (name)
                {
                    case "event_id":
                        if (text is null)
                        {
                            throw new DecodeException("The body's event_id is not a string.");
                        }

                        hasEventId = true;
                        eventId = text;
                        break;
                    case "event_type":
                        eventType = text;
                        break;
                    case "environment":
                        environment = text;
                        break;
                }

                reader.Skip();
            }

            while (reader.Read()) { }
        }
        catch (Exception error)
            when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new DecodeException("The body is not JSON.");
        }

        return new Envelope(hasEventId, eventId, eventType, environment);
    }

    private sealed record Envelope(
        bool HasEventId,
        string? EventId,
        string? EventType,
        string? Environment
    );
}
