using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AlsoAsked.Internal.Decoding;

// The wire shapes. Every scalar is nullable so a missing or null field never fails the decode; the mappers apply
// the contract's "Missing decodes to" rules. Unknown fields are ignored.

internal sealed class ResultDto
{
    [JsonPropertyName("question")]
    public string? Question { get; set; }

    [JsonPropertyName("position")]
    public List<int>? Position { get; set; }

    [JsonPropertyName("answer_excerpt")]
    public string? AnswerExcerpt { get; set; }

    [JsonPropertyName("answer_href")]
    public string? AnswerHref { get; set; }

    [JsonPropertyName("answer_page_title")]
    public string? AnswerPageTitle { get; set; }

    [JsonPropertyName("ai_overview")]
    public bool? AiOverview { get; set; }

    [JsonPropertyName("ai_overview_hrefs")]
    public List<string?>? AiOverviewHrefs { get; set; }

    [JsonPropertyName("ai_overview_page_titles")]
    public List<string?>? AiOverviewPageTitles { get; set; }

    [JsonPropertyName("results")]
    public List<ResultDto?>? Results { get; set; }
}

internal sealed class QueryDto
{
    [JsonPropertyName("term")]
    public string? Term { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("language_fallback")]
    public bool? LanguageFallback { get; set; }

    [JsonPropertyName("region_fallback")]
    public bool? RegionFallback { get; set; }

    [JsonPropertyName("results")]
    public List<ResultDto?>? Results { get; set; }
}

internal sealed class SearchDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("latitude")]
    public double? Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("deleted")]
    public bool? Deleted { get; set; }

    [JsonPropertyName("depth")]
    public int? Depth { get; set; }

    [JsonPropertyName("cached")]
    public bool? Cached { get; set; }

    [JsonPropertyName("created_at")]
    public System.DateTimeOffset? CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public System.DateTimeOffset? UpdatedAt { get; set; }

    [JsonPropertyName("cached_at")]
    public System.DateTimeOffset? CachedAt { get; set; }

    [JsonPropertyName("queries")]
    public List<QueryDto?>? Queries { get; set; }
}

internal sealed class SearchSummaryDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("latitude")]
    public double? Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("deleted")]
    public bool? Deleted { get; set; }

    [JsonPropertyName("depth")]
    public int? Depth { get; set; }

    [JsonPropertyName("cached")]
    public bool? Cached { get; set; }

    [JsonPropertyName("created_at")]
    public System.DateTimeOffset? CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public System.DateTimeOffset? UpdatedAt { get; set; }

    [JsonPropertyName("cached_at")]
    public System.DateTimeOffset? CachedAt { get; set; }

    [JsonPropertyName("terms")]
    public List<string?>? Terms { get; set; }
}

internal sealed class SearchPageDto
{
    [JsonPropertyName("results")]
    public List<SearchSummaryDto?>? Results { get; set; }

    [JsonPropertyName("total")]
    public long? Total { get; set; }

    [JsonPropertyName("page")]
    public long? Page { get; set; }
}

internal sealed class AccountDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("plan_type")]
    public string? PlanType { get; set; }

    [JsonPropertyName("credits")]
    public long? Credits { get; set; }

    [JsonPropertyName("web_credits")]
    public long? WebCredits { get; set; }

    [JsonPropertyName("api_credits")]
    public long? ApiCredits { get; set; }

    [JsonPropertyName("credits_reset_at")]
    public System.DateTimeOffset? CreditsResetAt { get; set; }

    [JsonPropertyName("registered_at")]
    public System.DateTimeOffset? RegisteredAt { get; set; }
}

[JsonSourceGenerationOptions(
    AllowDuplicateProperties = false,
    Converters = [typeof(UtcTimestampConverter)],
    PropertyNameCaseInsensitive = false,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
)]
[JsonSerializable(typeof(SearchDto))]
[JsonSerializable(typeof(SearchPageDto))]
[JsonSerializable(typeof(AccountDto))]
internal sealed partial class WireContext : JsonSerializerContext;
