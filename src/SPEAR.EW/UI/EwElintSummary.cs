#nullable disable
using System;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using static DynamicEwMod.UI.EwText;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Pure formatting and filtering helpers for the ELINT intercepts & journal panel.
    /// Zero Unity/Noesis dependencies so it can be unit-tested offline.
    /// </summary>
    internal static class EwElintSummary
    {
        internal static string FormatSummary(
            ReceiverTier tier,
            float reception,
            int liveCount,
            int locks,
            int launches,
            int pitbulls,
            int maws,
            bool hasTrackless,
            bool hasNativeWarning)
        {
            bool effectiveTrackless = hasTrackless || pitbulls > 0 || maws > 0;
            string extra = "";
            if (pitbulls > 0) extra += string.Format(Translate(" · {0} PITBULL"), pitbulls);
            if (maws > 0) extra += string.Format(Translate(" · {0} MAWS"), maws);
            // Suppress misleading "Native warning" once EwWarningManager owns live trackless rows or a launch is tracked.
            string warning = launches == 0 && !effectiveTrackless && hasNativeWarning ? Translate(" · Native warning") : "";
            string label = tier == ReceiverTier.EarlyDigital ? Translate("Early digital") : Translate(tier.ToString());
            return string.Format(Translate("{0} · Look-through {1:0%} · {2} live · {3} LOCK · {4} LAUNCH{5}{6}"), label, reception, liveCount, locks, launches, extra, warning);
        }

        internal static int StrengthBars(string strengthLabel)
        {
            if (string.Equals(strengthLabel, "Strong", StringComparison.OrdinalIgnoreCase)) return 4;
            if (string.Equals(strengthLabel, "Medium", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(strengthLabel, "Weak", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        internal static bool ShouldShowRow(bool isLive, bool isAlert, int filterMode, bool alertsOnly)
        {
            switch (filterMode)
            {
                case (int)JournalView.Live:
                    if (!isLive) return false;
                    break;
                case (int)JournalView.History:
                    if (isLive) return false;
                    break;
                case (int)JournalView.All:
                    break;
                default:
                    return false;
            }

            return !alertsOnly || isAlert;
        }
    }
}
