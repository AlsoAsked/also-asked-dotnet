namespace AlsoAsked;

/// <summary>The values of <see cref="WebhookVerificationException.Reason"/>.</summary>
public static class WebhookVerificationReason
{
    /// <summary>A signature or timestamp header is missing. The wire value <c>missing_header</c>.</summary>
    public const string MissingHeader = "missing_header";

    /// <summary>The timestamp header isn't 1 to 12 ASCII digits. The wire value <c>invalid_timestamp</c>.</summary>
    public const string InvalidTimestamp = "invalid_timestamp";

    /// <summary>The signature header isn't 96 hexadecimal characters. The wire value <c>invalid_signature_format</c>.</summary>
    public const string InvalidSignatureFormat = "invalid_signature_format";

    /// <summary>The signature doesn't match the body; the usual cause is a body that was parsed and re-serialised. The wire value <c>signature_mismatch</c>.</summary>
    public const string SignatureMismatch = "signature_mismatch";

    /// <summary>The timestamp is outside the allowed window: more than 300 seconds from now. The wire value <c>timestamp_outside_tolerance</c>.</summary>
    public const string TimestampOutsideTolerance = "timestamp_outside_tolerance";
}
