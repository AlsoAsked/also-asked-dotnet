using System;
using System.Runtime.InteropServices;
using AlsoAsked.Internal.Validation;

namespace AlsoAsked.Internal.Requests;

/// <summary>Validated per-call overrides of the client's timeout and retry options.</summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct CallOverrides(
    double? RequestTimeout,
    int? MaxRetries,
    double? MaxRetryWait
)
{
    internal static CallOverrides Create(
        TimeSpan? requestTimeout,
        int? maxRetries,
        TimeSpan? maxRetryWait
    ) =>
        new(
            Arguments.RequestTimeout(requestTimeout),
            Arguments.MaxRetries(maxRetries),
            Arguments.MaxRetryWait(maxRetryWait)
        );
}
