using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace AlsoAsked;

/// <summary>The account an API key belongs to.</summary>
public sealed class Account
{
    internal Account() { }

    /// <summary>Gets the account ID.</summary>
    public string Id { get; internal init; } = string.Empty;

    /// <summary>Gets the account holder's name. Left out of <see cref="ToString"/>.</summary>
    public string Name { get; internal init; } = string.Empty;

    /// <summary>Gets the account's email address. Left out of <see cref="ToString"/>.</summary>
    public string Email { get; internal init; } = string.Empty;

    /// <summary>Gets the plan, a <see cref="AlsoAsked.PlanType"/> value; a value this version doesn't know is kept as sent.</summary>
    public string PlanType { get; internal init; } = string.Empty;

    /// <summary>Gets the spendable credits: <see cref="PlanCredits"/> plus <see cref="PayAsYouGoCredits"/>.</summary>
    public long Credits { get; internal init; }

    /// <summary>Gets the credits that come with the plan and reset at <see cref="CreditsResetAt"/> (the wire field <c>web_credits</c>).</summary>
    public long PlanCredits { get; internal init; }

    /// <summary>Gets the pay-as-you-go credits, which don't reset (the wire field <c>api_credits</c>).</summary>
    public long PayAsYouGoCredits { get; internal init; }

    /// <summary>Gets when the plan credits next reset.</summary>
    public DateTimeOffset CreditsResetAt { get; internal init; }

    /// <summary>Gets when the account was registered.</summary>
    public DateTimeOffset RegisteredAt { get; internal init; }

    /// <summary>Gets the response metadata of the call that returned the account.</summary>
    [JsonIgnore]
    public ResponseMeta Meta { get; internal init; } = null!;

    /// <summary>Returns the account ID and plan, never the name or email address.</summary>
    /// <returns>The text.</returns>
    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "Account {0} ({1})", Id, PlanType);
}
