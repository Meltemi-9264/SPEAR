#nullable enable
using System;
using System.Collections.Generic;

namespace SPEAR.Core
{
    internal enum UiLanguage { English, SimplifiedChinese }

    // Only the game adapter reads the native options and resource handler.
    internal static class UiLocale
    {
        private static readonly Dictionary<string, UiLanguage> Aliases =
            new Dictionary<string, UiLanguage>(StringComparer.OrdinalIgnoreCase)
            {
                { "cn", UiLanguage.SimplifiedChinese },
                { "zh-CN", UiLanguage.SimplifiedChinese },
                { "zh-Hans", UiLanguage.SimplifiedChinese }
            };

        internal static UiLanguage Current { get; private set; } = UiLanguage.English;
        internal static bool IsEnglish => Current == UiLanguage.English;

        internal static bool SelectLanguage(string? code)
        {
            var next = code != null && Aliases.TryGetValue(code, out var language)
                ? language : UiLanguage.English;
            if (Current == next) return false;
            Current = next;
            return true;
        }
    }

    // A module may omit a language or provide a partial translation.
    internal sealed class UiCatalog
    {
        private readonly Dictionary<UiLanguage, IReadOnlyDictionary<string, string>> _entries =
            new Dictionary<UiLanguage, IReadOnlyDictionary<string, string>>();

        internal UiCatalog With(UiLanguage language, IReadOnlyDictionary<string, string> entries)
        {
            _entries.Add(language, entries);
            return this;
        }

        internal IEnumerable<IReadOnlyDictionary<string, string>> Translations => _entries.Values;

        internal string Get(string key, string english) =>
            !UiLocale.IsEnglish && _entries.TryGetValue(UiLocale.Current, out var entries)
                && entries.TryGetValue(key, out var value) ? value : english;
    }
}
