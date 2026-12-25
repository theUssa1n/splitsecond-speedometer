using System;

namespace SpeedoSetup.Core
{
    /// <summary>Speed element position for one HUD camera section.</summary>
    public sealed class SectionRule
    {
        public readonly string Name;   // section leaf, e.g. "Splitscreen Horizontal"
        public readonly string X;      // 'Speed Element X' (text, written verbatim)
        public readonly string Y;      // 'Speed Element Y'

        public SectionRule(string name, string x, string y) { Name = name; X = x; Y = y; }
    }

    public static class Rules
    {
        public const string SectionRoot = "/RaceSetupHUD/";
        public const string EnableKey = "Enable Speed Element";
        public const string XKey = "Speed Element X";
        public const string YKey = "Speed Element Y";

        // Tuned in-game with speedo_dev (F8 export). HUD elements are resolution-independent,
        // so the same values apply to every game mode and every resolution.
        public static readonly SectionRule[] All =
        {
            new SectionRule("Chase",                  "0.060",  "0.225"),
            new SectionRule("Bonnet",                 "-0.250", "0.765"),
            new SectionRule("Bumper",                 "-0.250", "0.765"),
            new SectionRule("TruckChase",             "0.060",  "0.225"),
            new SectionRule("Splitscreen Horizontal", "-0.200", "0.920"),
            new SectionRule("Splitscreen Vertical",   "0.050",  "0.680"),
        };

        /// <summary>
        /// Rule for a header line, only when it is exactly "/RaceSetupHUD/&lt;name&gt;:"
        /// (trailing blanks allowed). Other roots with the same leaf are not matched.
        /// </summary>
        public static SectionRule FindByHeader(string line)
        {
            if (line == null || !line.StartsWith(SectionRoot, StringComparison.Ordinal)) return null;
            string t = line.TrimEnd(' ', '\t', '\r', '\n');
            if (t.Length <= SectionRoot.Length || t[t.Length - 1] != ':') return null;
            string leaf = t.Substring(SectionRoot.Length, t.Length - SectionRoot.Length - 1);
            foreach (SectionRule r in All)
                if (leaf == r.Name) return r;
            return null;
        }
    }
}
