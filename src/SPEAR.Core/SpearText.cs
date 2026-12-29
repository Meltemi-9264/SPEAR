#nullable enable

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
    }
}
