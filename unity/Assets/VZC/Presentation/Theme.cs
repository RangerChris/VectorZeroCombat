// HUD/console + team color tokens (§8.6), ported from render/ui.ts + render tokens.
// Pure: hex parsing only; the Unity renderer converts Rgb → engine colors.

using VZC.Presentation; // for Rgb

namespace VZC.Presentation
{
    public static class Theme
    {
        public static readonly Rgb Bg = Hex("#060a12");
        public static readonly Rgb Text = Hex("#cfe3f5");
        public static readonly Rgb Dim = Hex("#7c93ac");
        public static readonly Rgb Bright = Hex("#f4f8ff");
        public static readonly Rgb Accent = Hex("#41c4ff");
        public static readonly Rgb Warn = Hex("#e8d24b");
        public static readonly Rgb Danger = Hex("#ff4b3e");
        public static readonly Rgb Ok = Hex("#3fae6a");
        public static readonly Rgb HpBarBack = Hex("#12212f");
        public static readonly Rgb Neutral = Hex("#5a6a7a");
        public static readonly Rgb Ghost = Hex("#6f8199");

        /// <summary>Team chrome: blue = player (0), red = AI (1).</summary>
        public static string SideColorHex(int owner) => owner == 0 ? "#41c4ff" : "#ff4b3e";

        /// <summary>Hot tracer colors per side stay legible against the team chrome.</summary>
        public static string TracerHex(int owner) => owner == 0 ? "#ffd166" : "#ff8c5a";

        public static string ZoneColorHex(bool contested, int? owner)
        {
            if (contested && owner.HasValue) return "#e8d24b"; // warn: hot rounds
            return owner.HasValue ? SideColorHex(owner.Value) : "#5a6a7a";
        }

        public static Rgb Hex(string hex)
        {
            return new Rgb
            {
                R = Parse(hex, 1) / 255.0,
                G = Parse(hex, 3) / 255.0,
                B = Parse(hex, 5) / 255.0,
            };
        }

        private static int Parse(string hex, int at)
        {
            var hi = HexUtil.Digit(hex[at]);
            var lo = HexUtil.Digit(hex[at + 1]);
            return hi * 16 + lo;
        }
    }

    internal static class HexUtil
    {
        internal static int Digit(char c)
        {
            return c >= '0' && c <= '9' ? c - '0' : (char.ToUpperInvariant(c) - 'A') + 10;
        }
    }
}
