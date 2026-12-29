#nullable disable
using System;
using SPEAR.Core;
using DynamicEwMod.Data;

namespace DynamicEwMod.UI
{
    // Translate display strings only. Context-specific labels can share the same English fallback.
    internal static partial class EwText
    {
        internal static readonly UiCatalog Catalog = new UiCatalog()
            .With(UiLanguage.SimplifiedChinese, SimplifiedChinese());

        internal static string Translate(string text) => text == null ? null : Catalog.Get(text, text);

        internal static string Translate(string key, string english) => Catalog.Get(key, english);

        internal static string FormatLocks(AutoEwKnob knobs)
        {
            string value = knobs.ToString();
            if (UiLocale.IsEnglish) return value;
            return string.Join(Translate("ew.locks.separator", ", "), Array.ConvertAll(value.Split(new[] { ", " }, StringSplitOptions.None), Translate));
        }

        internal static string FormatArmDetail(string detail)
        {
            const string prefix = "Protected by ";
            const string suffix = " umbrella";
            if (!UiLocale.IsEnglish && detail != null && detail.Length >= prefix.Length + suffix.Length
                && detail.StartsWith(prefix, StringComparison.Ordinal) && detail.EndsWith(suffix, StringComparison.Ordinal))
                return string.Format(Translate("Protected by {0} umbrella"), detail.Substring(prefix.Length, detail.Length - prefix.Length - suffix.Length));
            return Translate(detail);
        }

        // The simulation exports a finished warning. Only adapt known shapes at display time.
        internal static string FormatEmiSummary(string summary)
        {
            if (UiLocale.IsEnglish || string.IsNullOrEmpty(summary)) return summary;
            const string tight = " jamming in tight formation (<1.5 nm) — spread ships >1.5 nm";
            const string marker = " jamming causes -";
            const string end = "% consort radar EMI — spread ships >1.5 nm";
            if (summary.EndsWith(tight, StringComparison.Ordinal))
                return string.Format(Translate("{0}" + tight), summary.Substring(0, summary.Length - tight.Length));
            int index = summary.LastIndexOf(marker, StringComparison.Ordinal);
            int start = index + marker.Length;
            if (index < 0 || !summary.EndsWith(end, StringComparison.Ordinal) || start >= summary.Length - end.Length)
                return summary;
            return string.Format(Translate("{0}" + marker + "{1}" + end), summary.Substring(0, index),
                summary.Substring(start, summary.Length - start - end.Length));
        }

        // Restrict translation to native placeholders so real emitter names stay intact.
        internal static string FormatEmitter(string name)
        {
            switch (name)
            {
                case "Unknown radar":
                case "Unknown jammer":
                case "Unknown seeker":
                case "Unknown datalink":
                case "IR/UV plume":
                    return Translate(name);
                default:
                    return name;
            }
        }
    }
}
