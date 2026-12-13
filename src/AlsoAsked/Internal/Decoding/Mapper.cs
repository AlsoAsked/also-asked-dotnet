using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace AlsoAsked.Internal.Decoding;

/// <summary>A body that doesn't decode into the model it should.</summary>
internal sealed class DecodeException : Exception
{
    internal DecodeException(string message, Exception? inner = null)
        : base(message, inner) { }
}

/// <summary>Maps wire shapes to the public models, applying the contract's "Missing decodes to" rules.</summary>
internal static class Mapper
{
    private static readonly DateTimeOffset Epoch = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static Account DecodeAccount(byte[] body, ResponseMeta meta)
    {
        var dto = Read(body, WireContext.Default.AccountDto);
        return new Account
        {
            Id = RequireId(dto.Id),
            Name = dto.Name ?? string.Empty,
            Email = dto.Email ?? string.Empty,
            PlanType = dto.PlanType ?? string.Empty,
            Credits = dto.Credits ?? 0,
            PlanCredits = dto.WebCredits ?? 0,
            PayAsYouGoCredits = dto.ApiCredits ?? 0,
            CreditsResetAt = dto.CreditsResetAt ?? Epoch,
            RegisteredAt = dto.RegisteredAt ?? Epoch,
            Meta = meta,
        };
    }

    internal static SearchPage DecodePage(byte[] body, ResponseMeta meta)
    {
        var dto = Read(body, WireContext.Default.SearchPageDto);
        var results = new List<SearchSummary>();
        foreach (var item in dto.Results ?? [])
        {
            if (item is null)
            {
                continue;
            }

            results.Add(ToSummary(item));
        }

        return new SearchPage
        {
            Results = results.AsReadOnly(),
            Total = dto.Total ?? 0,
            Page = dto.Page ?? 0,
            Meta = meta,
        };
    }

    internal static Search DecodeSearch(byte[] body, ResponseMeta? meta)
    {
        var dto = Read(body, WireContext.Default.SearchDto);
        return ToSearch(dto, meta);
    }

    internal static Search ToSearch(SearchDto dto, ResponseMeta? meta)
    {
        var queries = new List<Query>();
        foreach (var item in dto.Queries ?? [])
        {
            if (item is null)
            {
                continue;
            }

            queries.Add(ToQuery(item));
        }

        return new Search
        {
            Id = RequireId(dto.Id),
            Language = dto.Language,
            Region = dto.Region,
            Coordinates = ToCoordinates(dto.Latitude, dto.Longitude),
            Status = dto.Status,
            Deleted = dto.Deleted ?? false,
            Depth = dto.Depth,
            Cached = dto.Cached,
            CreatedAt = dto.CreatedAt ?? Epoch,
            UpdatedAt = dto.UpdatedAt ?? Epoch,
            CachedAt = dto.CachedAt,
            Queries = queries.AsReadOnly(),
            QueriesPresent = dto.Queries is not null,
            Meta = meta,
        };
    }

    private static SearchSummary ToSummary(SearchSummaryDto dto)
    {
        var terms = new List<string>();
        foreach (var term in dto.Terms ?? [])
        {
            terms.Add(term ?? string.Empty);
        }

        return new SearchSummary
        {
            Id = RequireId(dto.Id),
            Language = dto.Language,
            Region = dto.Region,
            Coordinates = ToCoordinates(dto.Latitude, dto.Longitude),
            Status = dto.Status,
            Deleted = dto.Deleted ?? false,
            Depth = dto.Depth,
            Cached = dto.Cached,
            CreatedAt = dto.CreatedAt ?? Epoch,
            UpdatedAt = dto.UpdatedAt ?? Epoch,
            CachedAt = dto.CachedAt,
            Terms = terms.AsReadOnly(),
        };
    }

    private static Query ToQuery(QueryDto dto) =>
        new()
        {
            Term = dto.Term ?? string.Empty,
            Status = dto.Status ?? string.Empty,
            LanguageFallback = dto.LanguageFallback,
            RegionFallback = dto.RegionFallback,
            Results = ToResults(dto.Results),
        };

    private static ReadOnlyCollection<Result> ToResults(List<ResultDto?>? source)
    {
        var results = new List<Result>();
        foreach (var item in source ?? [])
        {
            if (item is null)
            {
                continue;
            }

            results.Add(
                new Result
                {
                    Question = item.Question ?? string.Empty,
                    Position = (item.Position ?? []).AsReadOnly(),
                    AnswerExcerpt = item.AnswerExcerpt,
                    AnswerHref = item.AnswerHref,
                    AnswerPageTitle = item.AnswerPageTitle,
                    AiOverview = item.AiOverview ?? false,
                    AiOverviewHrefs = Strings(item.AiOverviewHrefs),
                    AiOverviewPageTitles = Strings(item.AiOverviewPageTitles),
                    Results = ToResults(item.Results),
                }
            );
        }

        return results.AsReadOnly();
    }

    private static ReadOnlyCollection<string> Strings(List<string?>? source)
    {
        var list = new List<string>();
        foreach (var item in source ?? [])
        {
            list.Add(item ?? string.Empty);
        }

        return list.AsReadOnly();
    }

    private static Coordinates? ToCoordinates(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lon ? new Coordinates(lat, lon) : null;

    private static string RequireId(string? id) =>
        string.IsNullOrEmpty(id) ? throw new DecodeException("The body has no id.") : id!;

    private static T Read<T>(
        byte[] body,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo
    )
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(body, typeInfo)
                ?? throw new DecodeException("The body is not a JSON object.");
        }
        catch (JsonException error)
        {
            throw new DecodeException("The body doesn't decode.", error);
        }
    }
}
