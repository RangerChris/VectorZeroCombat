// Port of the §8.6 minimap painter contract from Hud.tsx — 6000×4000 m of map
// onto a 300×200 px canvas (scale 0.05). Pure Rgb grid; the MonoBehaviour only
// blits it to a Texture2D. React's ghost age text is the one documented gap.

using NUnit.Framework;
using VZC.Presentation;
using VZC.Sim;
using VZC.UI;

namespace VZC.UI.Tests
{
    public class MinimapModelTests
    {
        private static Rgb Px(Rgb[] canvas, int x, int y)
        {
            return canvas[y * MinimapModel.W + x];
        }

        private static void AssertRgb(Rgb actual,
            double r, double g, double b, string label = "")
        {
            Assert.That(actual.R, Is.EqualTo(r).Within(0.02), label);
            Assert.That(actual.G, Is.EqualTo(g).Within(0.02), label);
            Assert.That(actual.B, Is.EqualTo(b).Within(0.02), label);
        }

        [Test]
        public void The_map_scales_6000_by_4000_to_300_by_200()
        {
            Assert.That(MinimapModel.Sx(-3000), Is.EqualTo(0));
            Assert.That(MinimapModel.Sx(3000), Is.EqualTo(300));
            Assert.That(MinimapModel.Sy(-2000), Is.EqualTo(0));
            Assert.That(MinimapModel.Sy(2000), Is.EqualTo(200));
        }

        [Test]
        public void Empty_space_reads_the_console_background()
        {
            var canvas = MinimapModel.Paint(new MinimapView(), 0);
            // (10,100): clear of every decor disc
            AssertRgb(Px(canvas, 10, 100),
                6 / 255.0, 10 / 255.0, 18 / 255.0, "bg");
        }

        [Test]
        public void Terrain_discs_are_dark_slate()
        {
            var canvas = MinimapModel.Paint(new MinimapView(), 0);
            // terrain at (-850, 850) r 350 → center px (112.5, 142.5)
            AssertRgb(Px(canvas, 112, 142),
                18 / 255.0, 34 / 255.0, 50 / 255.0, "terrain");
        }

        [Test]
        public void Clouds_are_a_soft_translucent_blue()
        {
            var canvas = MinimapModel.Paint(new MinimapView(), 0);
            // cloud at (-1100,-350) r 320 → center px (95, 82.5), blend 0.25 over bg
            AssertRgb(Px(canvas, 95, 82),
                0.25 * 159 / 255.0 + 0.75 * 6 / 255.0,
                0.25 * 199 / 255.0 + 0.75 * 10 / 255.0,
                0.25 * 232 / 255.0 + 0.75 * 18 / 255.0, "cloud blend");
        }

        [Test]
        public void No_fly_rings_stroke_warm_red()
        {
            var canvas = MinimapModel.Paint(new MinimapView(), 0);
            // no-fly at (0, 1150) r 380 → center px (150, 157.5), r px 19 → north stroke px (150, 138)
            AssertRgb(Px(canvas, 150, 138),
                0.6 * 255 / 255.0 + 0.4 * 6 / 255.0,
                0.6 * 75 / 255.0 + 0.4 * 10 / 255.0,
                0.6 * 62 / 255.0 + 0.4 * 18 / 255.0, "no-fly stroke");
        }

        [Test]
        public void Zone_rings_resolve_their_table_spec_by_id()
        {
            var view = new MinimapView();
            // only the N zone present, red-owned → its ring strokes red
            view.Zones.Add(new MiniZone { Id = "N", Owner = 1, Contested = false });
            var canvas = MinimapModel.Paint(view, 0);
            // zone N spec (0, 800) r 250 → center px (150, 140), r px 12.5 → stroke at (150, 127)
            AssertRgb(Px(canvas, 150, 127), 0xFF / 255.0, 0x4B / 255.0, 0x3E / 255.0, "red ring");
        }

        [Test]
        public void Units_dot_in_team_color_airfields_bigger()
        {
            var view = new MinimapView();
            view.Units.Add(new MiniUnit { Id = 1, Owner = 1, Kind = Kinds.FighterJet, X = 2400, Z = 1000 });
            view.Units.Add(new MiniUnit { Id = 2, Owner = 0, Kind = Kinds.Airfield, X = 0, Z = -1800 });
            var canvas = MinimapModel.Paint(view, 0);
            // fighter at px (270, 150)
            AssertRgb(Px(canvas, 270, 150), 0xFF / 255.0, 0x4B / 255.0, 0x3E / 255.0, "red dot");
            // airfield at px (150, 10)
            AssertRgb(Px(canvas, 150, 10), 0x41 / 255.0, 0xC4 / 255.0, 0xFF / 255.0, "blue base");
        }

        [Test]
        public void Ghosts_are_hollow_outline_dots()
        {
            var view = new MinimapView();
            view.Units.Add(new MiniUnit { Id = 1, Owner = 1, Kind = Kinds.FighterJet, X = 2000, Z = 1000, Ghost = true, LastSeenTick = 0 });
            var canvas = MinimapModel.Paint(view, 100);
            // hollow: the center stays background, the ring at r≈2.5 is ghost grey
            AssertRgb(Px(canvas, 250, 150), 6 / 255.0, 10 / 255.0, 18 / 255.0, "hollow center");
            var ring = Px(canvas, 252, 150);
            Assert.That(ring.G, Is.GreaterThan(30 / 255.0), "ghost ring stroke");
        }

        [Test]
        public void Airfield_hp_bars_are_ok_green_until_quarter_then_danger()
        {
            var view = new MinimapView();
            view.AirfieldHp.Add(new AirfieldHp { Owner = 0, Frac = 1 });
            view.AirfieldHp.Add(new AirfieldHp { Owner = 1, Frac = 0.2 });
            var canvas = MinimapModel.Paint(view, 0);
            // owner 0 bar bottom-left at (4.., H-8)
            AssertRgb(Px(canvas, 10, 193), 0x3F / 255.0, 0xAE / 255.0, 0x6A / 255.0, "green full");
            // owner 1 bar top-right anchored at W-44=256, growing 8 px right at 20%
            AssertRgb(Px(canvas, 260, 5), 0xFF / 255.0, 0x4B / 255.0, 0x3E / 255.0, "danger low");
            AssertRgb(Px(canvas, 250, 5), 6 / 255.0, 10 / 255.0, 18 / 255.0, "left of bar bg");
        }
    }
}
