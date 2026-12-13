using System;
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
        // GetDateTime leaves the kind Unspecified exactly when the text has no offset, however it was written or
        // escaped; every other form keeps the offset it carries.
        var local = reader.GetDateTime();
        return local.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(local, TimeSpan.Zero)
            : reader.GetDateTimeOffset();
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options
    ) => writer.WriteStringValue(value);
}
