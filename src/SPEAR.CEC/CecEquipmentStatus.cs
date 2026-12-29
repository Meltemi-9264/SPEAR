using DiagText = SPEAR.Core.DiagText;

namespace SPEAR.CEC
{
    // One observation per sensor slot. Do not deduplicate by profile or infer link health.
    internal struct CecEquipmentStatus
    {
        internal int On, Off, Inoperable, Destroyed, Unknown;
        internal int Known => On + Off + Inoperable + Destroyed;

        internal enum State { On, Off, Inoperable, Destroyed }

        internal static State Classify(bool on, bool inoperable, bool destroyed)
            => destroyed ? State.Destroyed : inoperable ? State.Inoperable : on ? State.On : State.Off;

        internal void Add(State state)
        {
            switch (state)
            {
                case State.Destroyed: Destroyed++; break;
                case State.Inoperable: Inoperable++; break;
                case State.On: On++; break;
                case State.Off: Off++; break;
            }
        }

        internal string Summary()
        {
            if (Known == 0) return DiagText.Get("Sensor state unknown");
            string counts = string.Format(DiagText.Get("{0} sensor entries\n{1} on   |   {2} off\n{3} inoperable   |   {4} destroyed"), Known, On, Off, Inoperable, Destroyed);
            return Unknown == 0 ? counts : counts + string.Format(DiagText.Get("\n{0} unknown"), Unknown);
        }

        internal static string GameSummary(int? entries, int? tier)
        {
            string count = entries?.ToString() ?? DiagText.Get("Unknown");
            string configured = !tier.HasValue ? DiagText.Get("Unknown") : tier.Value < 0 ? DiagText.Get("Fallback (no configured tier)") : tier.Value.ToString();
            return string.Format(DiagText.Get("<b>Game configuration</b>  |  Records: {0}  |  Game tier: {1}"), count, configured);
        }

        internal static string ActivityLabel(int? count, int active)
        {
            if (!count.HasValue) return DiagText.Get("Unknown");
            if (count.Value == 0) return DiagText.Get("N/A");
            return string.Format(DiagText.Get("{0}/{1} Active"), active, count.Value);
        }

        internal static string ReachLabel(float miles)
        {
            if (float.IsPositiveInfinity(miles)) return DiagText.Get("Unlimited (Fallback assumption)");
            if (miles <= 0f) return DiagText.Get("Unknown");
            return string.Format(DiagText.Get("{0:F1} nmi (Fallback estimate)"), miles);
        }
    }
}
