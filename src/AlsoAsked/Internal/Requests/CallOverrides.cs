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
    internal static CallOverrides Create(RequestOptions? options, bool supportsWaitTimeout)
    {
        if (options is null)
        {
            return default;
        }

        if (!supportsWaitTimeout && options.WaitTimeout is not null)
        {
            throw Arguments.Invalid(
                nameof(RequestOptions.WaitTimeout),
                "WaitTimeout is supported only by PerformSearchAsync and WaitForSearchAsync."
            );
        }

        return new(
            Arguments.RequestTimeout(options.RequestTimeout),
            Arguments.MaxRetries(options.MaxRetries),
            Arguments.MaxRetryWait(options.MaxRetryWait)
        );
    }
}
