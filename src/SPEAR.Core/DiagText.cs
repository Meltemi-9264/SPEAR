#nullable enable

namespace SPEAR.Core
{
    internal static partial class DiagText
    {
        internal static readonly UiCatalog Catalog = new UiCatalog()
            .With(UiLanguage.SimplifiedChinese, SimplifiedChinese());

        internal static string Get(string? text) => text == null ? string.Empty : Catalog.Get(text, text);

        internal static string NavigationProfile(string badge) =>
            !UiLocale.IsEnglish ? badge.Replace(" (Early)", Get(" (Early)")) : badge;

        internal static string NavigationStatus(string badge, float errorMeters)
        {
            if (UiLocale.IsEnglish || badge.Length == 0) return badge;
            string template = badge.Replace(errorMeters.ToString("F0") + "m]", "{0:F0}m]");
            string translated = Catalog.Get(template, template);
            return translated == template ? badge : string.Format(translated, errorMeters);
        }

        internal static string Flag(bool value) => Catalog.Get(value ? "Yes" : "No", value.ToString());
    }
}
