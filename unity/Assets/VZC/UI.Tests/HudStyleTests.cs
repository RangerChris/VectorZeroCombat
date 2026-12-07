// §8.6 HUD text/label contract: JS-identical numeric and status formatting for
// the roster cards, build bar and the mockup-plate top bar.

using NUnit.Framework;
using VZC.Sim;
using VZC.UI;

namespace VZC.UI.Tests
{
    public class HudStyleTests
    {
        [Test]
        public void Hp_fracs_color_ok_warn_danger()
        {
            Assert.That(HudStyle.HpFracColor(0.6), Is.EqualTo(HudStyle.Ok));
            Assert.That(HudStyle.HpFracColor(0.4), Is.EqualTo(HudStyle.Warn));
            Assert.That(HudStyle.HpFracColor(0.2), Is.EqualTo(HudStyle.Danger));
        }

        [Test]
        public void Unarmed_roster_cards_read_unarmed()
        {
            var s = new RosterStats { Dps = 0, Range = 0, Speed = 200, Unarmed = true };
            Assert.That(HudStyle.RosterStatsLabel(s), Is.EqualTo("unarmed"));
        }

        [Test]
        public void Armed_roster_cards_read_dps_range_speed()
        {
            var s = new RosterStats { Dps = 34, Range = 750, Speed = 260 };
            Assert.That(HudStyle.RosterStatsLabel(s), Is.EqualTo("34 dps @ 750 · spd 260"));
        }

        [Test]
        public void Queue_reads_progress_and_ceil_seconds()
        {
            var q = new BuildQueueView { Items = 2, CurrentKind = "fighterJet", CurrentProgress = 0.42, CurrentSeconds = 5.4, DepotBoost = false };
            Assert.That(HudStyle.QueueProgressLabel(q), Is.EqualTo("Fighter jet 42% · 6s"));
        }

        [Test]
        public void Depot_boost_is_flagged()
        {
            var q = new BuildQueueView { Items = 1, CurrentKind = "aaBattery", CurrentProgress = 0, CurrentSeconds = 12, DepotBoost = true };
            Assert.That(HudStyle.QueueProgressLabel(q), Is.EqualTo("AA battery 0% · 12s · ×1.25"));
        }

        [Test]
        public void An_empty_queue_says_so()
        {
            var q = new BuildQueueView();
            Assert.That(HudStyle.QueueProgressLabel(q), Is.Null);
        }

        [Test]
        public void The_top_bar_timer_is_floor_to_mm_ss()
        {
            // 1237 ticks × 100 ms = 123.7 s → 2:03
            Assert.That(HudStyle.TimerLabel(1237), Is.EqualTo("2:03"));
            Assert.That(HudStyle.TimerLabel(0), Is.EqualTo("0:00"));
        }

        [Test]
        public void Credits_format_with_a_thousands_separator()
        {
            Assert.That(HudStyle.CreditsLabel(1240), Is.EqualTo("1,240 cr"));
            Assert.That(HudStyle.CreditsLabel(999.4), Is.EqualTo("999 cr"));
        }
    }
}
