// §8.6 HUD text/label formatting (port of the JSX label expressions) + the
// HP-bar color rule. Pure; the MonoBehaviour only sets .text/.color from these.

using System.Globalization;
using VZC.Presentation;
using VZC.Sim;

namespace VZC.UI
{
    public static class HudStyle
    {
        public static readonly Rgb Ok = Theme.Hex("#3fae6a");
        public static readonly Rgb Warn = Theme.Hex("#e8d24b");
        public static readonly Rgb Danger = Theme.Hex("#ff4b3e");

        /** >50% green, >25% amber, else red — the §8.6 HP-bar trio. */
        public static Rgb HpFracColor(double frac)
        {
            return frac > 0.5 ? Ok : frac > 0.25 ? Warn : Danger;
        }

        /** Roster card stat line: `unarmed` or `34 dps @ 750 · spd 260`. */
        public static string RosterStatsLabel(RosterStats s)
        {
            return s.Unarmed ? "unarmed" : $"{JsNum(s.Dps)} dps @ {JsNum(s.Range)} · spd {JsNum(s.Speed)}";
        }

        /** Build bar queue readout; null = the queue is empty. */
        public static string QueueProgressLabel(BuildQueueView q)
        {
            if (q.CurrentKind == null) return null;
            var percent = q.CurrentProgress * 100;
            percent = percent > 100 ? 100 : percent;
            var text = $"{Hud.KindLabel(q.CurrentKind)} {JsNum(jsRound(percent))}%";
            if (q.CurrentSeconds > 0) text += $" · {jsCeil(q.CurrentSeconds)}s";
            if (q.DepotBoost) text += " · ×1.25";
            return text;
        }

        /** Mockup-plate top bar: mm:ss from the sim tick (floors, like JS parseInt). */
        public static string TimerLabel(int tick)
        {
            var total = (long)(System.Math.Floor(tick * World.Dt));
            var minutes = total / 60;
            var seconds = total % 60;
            return $"{minutes}:{seconds:D2}";
        }

        /** Mockup-plate top bar: floored credits with a thousands separator. */
        public static string CreditsLabel(double credits)
        {
            var whole = (long)System.Math.Floor(credits);
            return whole.ToString("#,0", CultureInfo.InvariantCulture) + " cr";
        }

        /// <summary>JS `Math.round` half-up; C# Math.Round defaults to banker's.</summary>
        public static long jsRound(double x) => (long)System.Math.Floor(x + 0.5);

        public static long jsCeil(double x) => (long)System.Math.Ceiling(x);

        /// <summary>JS default number rendering for HUD text: clean integers stay 34, not 34.0.</summary>
        public static string JsNum(double v)
        {
            return v == System.Math.Floor(v) && System.Math.Abs(v) < 1e15
                ? ((long)v).ToString()
                : v.ToString(CultureInfo.InvariantCulture);
        }
    }
}
