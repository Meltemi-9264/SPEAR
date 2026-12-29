using System;
using System.Collections.Generic;
using System.Linq;
using SPEAR.Core;
using System.Text.RegularExpressions;
using DynamicEwMod.Data;
using DynamicEwMod.UI;

namespace EwCalibrationTest
{
    internal static partial class Program
    {
        private static void CheckLocalization()
        {
            try
            {
                UiLocale.SelectLanguage("cn");
                Assert(UiLocale.SelectLanguage(null) && UiLocale.IsEnglish, "Null language", "Return to English");
                UiLocale.SelectLanguage("cn");
                Assert(UiLocale.SelectLanguage("") && UiLocale.IsEnglish, "Empty language", "Return to English");
                Assert(!UiLocale.SelectLanguage(null) && EwText.Translate("EW") == "EW", "EW fallback", "No redundant refresh");
                Assert(UiLocale.SelectLanguage("cn") && EwText.Translate("EW") == "电战", "EW native language", "cn");
                Assert(!UiLocale.SelectLanguage("zh-CN"), "EW same language", "Avoid redundant rebuilds");
                Assert(EwText.Translate("FUTURE_TOKEN") == "FUTURE_TOKEN" && EwText.Translate(null) == null, "EW unknown keys", "Preserve raw values");
                Assert(EwText.FormatArmDetail("Protected by EW umbrella") == "受EW防空火力掩护", "EW unit name", "Keep embedded names verbatim");
                Assert(EwText.FormatLocks(AutoEwKnob.Surge | AutoEwKnob.RadarPosture) == "雷达模式、超载干扰", "EW flags", "Composite locks");
                Assert(EwText.Translate("LOCK") == "锁定" && EwElintSummary.StrengthBars("Strong") == 4, "EW ELINT", "Only translate displayed states");
                Assert(EwText.FormatEmitter("TRACK") == "TRACK" && EwText.FormatEmitter("Unknown radar") == "未知雷达", "EW emitter names", "Only translate placeholders");
                Assert(EwText.Translate("MAP") == "地图" && EwText.Translate("HOSTILE") == "敌方", "EW panels", "Orbit and profile labels");
                string warning = "EW jamming causes -17% consort radar EMI — spread ships >1.5 nm";
                Assert(EwText.FormatEmiSummary(warning).StartsWith("EW的干扰使友舰雷达效能降低17%"), "EW warning", "Preserve name and loss");
                Assert(EwText.FormatEmiSummary("future status") == "future status", "EW warning fallback", "Preserve new messages");
                Assert(SPEAR.Core.SpearText.Translate("pillar.status.built_in_active", "Built-in active") == "内置模块已启用", "SPEAR settings", "Stable status key with independent English fallback");
                Assert(SPEAR.Core.SpearText.Translate("future.label", "New label") == "New label", "SPEAR settings fallback", "Do not expose an unknown display key");
                Assert(SPEAR.Core.SpearText.Translate("pillar.name.ew", "EW") == "电子战", "SPEAR pillar label", "Use a stable display key");
                Assert(SPEAR.Core.DiagText.NavigationStatus(" [INS DRIFT 127m]", 127.1f) == " [惯导漂移 127米]", "Navigation", "Preserve rounded error");
                Assert(SPEAR.Core.DiagText.NavigationStatus(" [FUTURE 127m]", 127f) == " [FUTURE 127m]", "Navigation", "Unknown fallback");
                Assert(SPEAR.Core.DiagText.Get("Laser pod masked by aircraft body") == "机体遮挡激光吊舱", "Laser", "Block reason");
                Assert(SPEAR.Core.SpearText.Get("Manual") == "手动" && SPEAR.Core.SpearText.Get("Auto-SM") == "自动（仅拦截导弹）", "Doctrine", "Option labels");
                Assert(string.Format(SPEAR.Core.DiagText.Get("Active seeker (Pitbull), bearing {0}!"), "005") == "导弹主动导引头开机，方位 005！", "Warning", "Preserve bearing");
                const string radar = "Selected Unit: {0} — Equipped Radars:";
                Assert(string.Format(SPEAR.Core.DiagText.Get(radar), "Clear") == "所选单位：Clear · 已安装雷达", "Diagnostics", "Preserve names");
                Assert(!UiLocale.SelectLanguage("ZH-Hans"), "Language alias", "Do not reset views");
                Assert(EwText.Translate("ew.rail.title", "EW") == "电子战" && EwText.Translate("EW") == "电战", "Context keys", "Distinct labels with one English fallback");
                var partial = new UiCatalog();
                Assert(partial.Get("ui.title", "Title") == "Title", "Missing language", "Use English in untranslated modules");
                partial.With(UiLanguage.SimplifiedChinese, new Dictionary<string, string> { { "ui.title", "标题" } });
                Assert(partial.Get("ui.title", "Updated title") == "标题", "Stable key", "English wording is independent");
                Assert(EwText.Translate("future.label", "New label") == "New label", "Partial catalog", "Never show internal key");
                foreach (var catalog in new[] { EwText.Catalog, SpearText.Catalog, DiagText.Catalog })
                    foreach (var entries in catalog.Translations) ValidateCatalog(entries);
                Assert(UiLocale.SelectLanguage("fr") && EwText.Translate("EW") == "EW" && SPEAR.Core.DiagText.Get(radar) == radar && SPEAR.Core.SpearText.Get("Radar") == "Radar", "Unsupported language", "English fallback");
                Assert(EwText.Translate("ew.rail.title", "EW") == "EW" && DiagText.Flag(true) == "True", "English labels", "Preserve original English display");
            }
            finally
            {
                UiLocale.SelectLanguage("en");
            }
        }

        private static void ValidateCatalog(IReadOnlyDictionary<string, string> catalog)
        {
            foreach (var entry in catalog)
            {
                string[] Fields(string text) => Regex.Matches(text, @"\{[^}]+\}").Cast<Match>().Select(m => m.Value).OrderBy(x => x).ToArray();
                string[] Tags(string text) => Regex.Matches(text, @"</?(?:color(?:=[^>]+)?|b|i)>").Cast<Match>().Select(m => m.Value).ToArray();
                if (!Tags(entry.Key).SequenceEqual(Tags(entry.Value)) || !Fields(entry.Key).SequenceEqual(Fields(entry.Value)) || string.IsNullOrWhiteSpace(entry.Value))
                    throw new InvalidOperationException("Invalid UI translation for " + entry.Key);
                string.Format(entry.Value, Enumerable.Repeat<object>(1.5, 12).ToArray());
            }
        }
    }
}
