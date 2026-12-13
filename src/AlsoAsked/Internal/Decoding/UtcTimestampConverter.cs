using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AlsoAsked.Internal.Decoding;

/// <summary>
/// Reads a timestamp only from an RFC 3339 date-time with <c>Z</c> or a numeric offset, converted to UTC, its fraction
/// truncated to ticks (CONTRACT.md, "Responses"). Anything else (no offset, a date alone, another format, a date that
/// doesn't exist, a value that isn't a string) reads as if the field were missing, never in the machine's local time.
/// </summary>
internal sealed class UtcTimestampConverter : JsonConverter<DateTimeOffset?>
{
    private static readonly Regex Rfc3339 = new(
        "^(?<year>[0-9]{4})-(?<month>[0-9]{2})-(?<day>[0-9]{2})[Tt](?<hour>[0-9]{2}):(?<minute>[0-9]{2}):(?<second>[0-9]{2})"
            + "(?:\\.(?<fraction>[0-9]+))?(?:[Zz]|(?<sign>[+-])(?<offsetHour>[0-9]{2}):(?<offsetMinute>[0-9]{2}))\\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1)
    );

    public override bool HandleNull => true;

    public override DateTimeOffset? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            reader.Skip();
            return null;
        }

        return Parse(reader.GetString()!);
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset? value,
        JsonSerializerOptions options
    )
    {
        if (value is { } time)
        {
            writer.WriteStringValue(time);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    /// <summary>Returns the UTC time an RFC 3339 date-time names, or null when the text isn't one.</summary>
    internal static DateTimeOffset? Parse(string text)
    {
        var match = Rfc3339.Match(text);
        if (!match.Success)
        {
            return null;
        }

        int Part(string name) =>
            int.Parse(match.Groups[name].Value, NumberStyles.None, CultureInfo.InvariantCulture);

        var (year, month, day) = (Part("year"), Part("month"), Part("day"));
        var (hour, minute, second) = (Part("hour"), Part("minute"), Part("second"));
        if (
            year < 1
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(year, month)
            || hour > 23
            || minute > 59
            || second > 59
        )
        {
            return null;
        }

        var offset = TimeSpan.Zero;
        if (match.Groups["sign"].Success)
        {
            var (offsetHour, offsetMinute) = (Part("offsetHour"), Part("offsetMinute"));
            if (offsetHour > 23 || offsetMinute > 59)
            {
                return null;
            }

            offset = new TimeSpan(offsetHour, offsetMinute, 0);
            if (match.Groups["sign"].Value == "-")
            {
                offset = -offset;
            }
        }

        // Ticks are 100 ns: the first seven digits of the fraction, the rest dropped, never rounded.
        var fraction = match.Groups["fraction"].Value;
        var ticks =
            fraction.Length == 0
                ? 0
                : long.Parse(
                    fraction.Length > 7 ? fraction.Substring(0, 7) : fraction.PadRight(7, '0'),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture
                );
        var local = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
        var utcTicks = local.Ticks + ticks - offset.Ticks;
        return utcTicks < 0 || utcTicks > DateTime.MaxValue.Ticks
            ? null
            : new DateTimeOffset(utcTicks, TimeSpan.Zero);
    }
}
