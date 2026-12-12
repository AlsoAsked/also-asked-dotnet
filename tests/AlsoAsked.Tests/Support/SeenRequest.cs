using System;
using System.Collections.Generic;
using System.Net.Http;

namespace AlsoAsked.Tests.Support;

/// <summary>What a stub handler saw of one request, copied while the request was live.</summary>
internal sealed record SeenRequest(
    HttpMethod Method,
    Uri Uri,
    IReadOnlyDictionary<string, string> Headers,
    string? ContentType,
    string Body
);
