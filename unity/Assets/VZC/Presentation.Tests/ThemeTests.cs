// Theme token tests (hud.test.ts §8.6 tokens + render/ui.test.ts).

using NUnit.Framework;
using VZC.Presentation;

namespace VZC.Presentation.Tests
{
    public class ThemeTests
    {
        [Test]
        public void Hex_tokens_parse_to_rgb_fractions()
        {
            var accent = Theme.Hex("#41c4ff");
            Assert.That(accent.R, Is.EqualTo(0x41 / 255.0).Within(1e-9));
            Assert.That(accent.G, Is.EqualTo(0xc4 / 255.0).Within(1e-9));
            Assert.That(accent.B, Is.EqualTo(0xff / 255.0).Within(1e-9));
        }

        [Test]
        public void Side_colors_hold_the_8_6_blue_red_mapping()
        {
            Assert.That(Theme.SideColorHex(0), Is.EqualTo("#41c4ff"));
            Assert.That(Theme.SideColorHex(1), Is.EqualTo("#ff4b3e"));
        }

        [Test]
        public void Zone_color_follows_the_contested_owner_neutral_table()
        {
            Assert.That(Theme.ZoneColorHex(contested: true, owner: 0), Is.EqualTo("#e8d24b")); // warn
            Assert.That(Theme.ZoneColorHex(contested: true, owner: null), Is.EqualTo("#5a6a7a")); // neutral
            Assert.That(Theme.ZoneColorHex(contested: false, owner: null), Is.EqualTo("#5a6a7a"));
            Assert.That(Theme.ZoneColorHex(contested: false, owner: 1), Is.EqualTo("#ff4b3e"));
        }

        [Test]
        public void Tracer_hexes_are_the_hot_round_pair()
        {
            Assert.That(Theme.TracerHex(0), Is.EqualTo("#ffd166"));
            Assert.That(Theme.TracerHex(1), Is.EqualTo("#ff8c5a"));
        }

        [Test]
        public void Ghost_and_background_tokens_carry_the_console_rest_state()
        {
            Assert.That(Theme.Hex("#060a12"), Is.EqualTo(Theme.Bg));
            Assert.That(Theme.Ghost.R, Is.EqualTo(0x6f / 255.0).Within(1e-9));
        }
    }
}
