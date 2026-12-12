using System;
using System.Collections.Generic;
using System.Globalization;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The key seam: the scenario's <c>keys</c> in order, or real UUIDs when it has none.</summary>
internal sealed class KeySeam
{
    private readonly IReadOnlyList<string>? values;
    private int asked;

    internal KeySeam(IReadOnlyList<string>? values) => this.values = values;

    internal string Next()
    {
        asked++;
        if (values is null)
        {
            return Guid.NewGuid().ToString();
        }

        return asked <= values.Count
            ? values[asked - 1]
            : "overflow-key-" + asked.ToString("0000", CultureInfo.InvariantCulture);
    }

    internal IEnumerable<string> Failures()
    {
        if (values is not null && asked > values.Count)
        {
            yield return $"the SDK asked for {asked} keys, but the scenario lists {values.Count}";
        }
    }
}
