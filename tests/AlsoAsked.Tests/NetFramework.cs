#if ALSOASKED_NET481
// The APIs the linked tests use that .NET Framework 4.8.1 lacks, as the extension methods and types the tests call
// them by (tests/AlsoAsked.Tests.Net481 compiles this file beside tests/AlsoAsked.Tests/**; no other build defines
// ALSOASKED_NET481).
using System;
using System.Collections.Generic;
using System.Linq;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace AlsoAsked.Tests
{
    internal static class NetFramework
    {
        internal static IOrderedEnumerable<T> Order<T>(
            this IEnumerable<T> source,
            IComparer<T> comparer
        ) => source.OrderBy(item => item, comparer);

        internal static bool Contains(
            this string text,
            string value,
            StringComparison comparison
        ) => text.IndexOf(value, comparison) >= 0;

        internal static bool Contains(this string text, char value) => text.IndexOf(value) >= 0;

        internal static bool StartsWith(this string text, char value) =>
            text.Length > 0 && text[0] == value;

        internal static bool EndsWith(this string text, char value) =>
            text.Length > 0 && text[text.Length - 1] == value;

        internal static string Replace(
            this string text,
            string oldValue,
            string newValue,
            StringComparison comparison
        ) =>
            comparison == StringComparison.Ordinal
                ? text.Replace(oldValue, newValue)
                : throw new NotSupportedException();

        internal static bool TryAdd<TKey, TValue>(
            this Dictionary<TKey, TValue> dictionary,
            TKey key,
            TValue value
        )
            where TKey : notnull
        {
            if (dictionary.ContainsKey(key))
            {
                return false;
            }

            dictionary.Add(key, value);
            return true;
        }

        internal static TValue? GetValueOrDefault<TKey, TValue>(
            this Dictionary<TKey, TValue> dictionary,
            TKey key
        )
            where TKey : notnull => dictionary.TryGetValue(key, out var value) ? value : default;

        internal static TValue? GetValueOrDefault<TKey, TValue>(
            this IReadOnlyDictionary<TKey, TValue> dictionary,
            TKey key
        )
            where TKey : notnull => dictionary.TryGetValue(key, out var value) ? value : default;

        internal static void Deconstruct<TKey, TValue>(
            this KeyValuePair<TKey, TValue> pair,
            out TKey key,
            out TValue value
        )
        {
            key = pair.Key;
            value = pair.Value;
        }
    }
}
#endif
