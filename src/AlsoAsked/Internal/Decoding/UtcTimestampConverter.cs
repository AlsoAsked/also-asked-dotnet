using System;
using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AlsoAsked.Internal.Decoding;

/// <summary>Reads an ISO 8601 timestamp, taking one with no offset as UTC rather than the machine's local time.</summary>
internal sealed class UtcTimestampConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        var parsed = reader.GetDateTimeOffset();
        var text = reader.HasValueSequence
            ? reader.ValueSequence.ToArray()
            : reader.ValueSpan.ToArray();
        return HasOffset(text)
            ? parsed
            : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(), DateTimeKind.Utc));
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options
    ) => writer.WriteStringValue(value);

    private static bool HasOffset(byte[] text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        var last = text[text.Length - 1];
        if (last is (byte)'Z' or (byte)'z')
        {
            return true;
        }

        return text.Length >= 6
            && text[text.Length - 3] == (byte)':'
            && text[text.Length - 6] is (byte)'+' or (byte)'-';
    }
}
