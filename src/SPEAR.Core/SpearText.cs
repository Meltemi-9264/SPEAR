#nullable enable
using System.Collections.Generic;

namespace SPEAR.Core
{
    // UI only. Preserve native labels, config sections and simulation values at their source.
    internal static partial class SpearText
    {
        internal static readonly UiCatalog Catalog = new UiCatalog()
            .With(UiLanguage.SimplifiedChinese, SimplifiedChinese());

        internal static string Get(string? text) => text == null ? string.Empty : Catalog.Get(text, text);

        internal static string Translate(string key, string englishFallback) =>
            Catalog.Get(key, englishFallback);

        internal const string IrLockPrefix = "IR Lock: ";
        internal const string IrRfLockPrefix = "IR/RF Lock: ";
        private static readonly string[] IrLockPrefixes = BuildIrLockPrefixes();

        // The contact may still contain a line rendered in the previous language.
        private static string[] BuildIrLockPrefixes()
        {
            var prefixes = new List<string> { IrLockPrefix.TrimEnd(), IrRfLockPrefix.TrimEnd() };
            foreach (var entries in Catalog.Translations)
            {
                if (entries.TryGetValue(IrLockPrefix, out var ir)) prefixes.Add(ir.TrimEnd());
                if (entries.TryGetValue(IrRfLockPrefix, out var rf)) prefixes.Add(rf.TrimEnd());
            }
            return prefixes.ToArray();
        }

        internal static bool HasIrLockLine(string text)
        {
            if (text.Length == 0) return false;
            foreach (string prefix in IrLockPrefixes)
                if (text.Contains(prefix)) return true;
            return false;
        }
    }
}
