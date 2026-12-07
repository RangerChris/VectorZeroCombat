// §8.6 minimap painter — 1:1 port of the Hud.tsx canvas painter onto a pure
// 300×200 Rgb grid (scale 0.05): terrain discs, clouds, no-fly rings, zone
// rings, unit dots (ghosts hollow), airfield HP bars. The MonoBehaviour blits
// the grid into a Texture2D. React's ghost age text is not drawn (the one
// documented gap — hollow ghosts still read as stale contacts).

using System.Collections.Generic;
using VZC.Presentation;
using VZC.Sim;

namespace VZC.UI
{
    public static class MinimapModel
    {
        public const int W = 300;
        public const int H = 200;

        // world → canvas (6000×4000 m → 300×200 px)
        public static double Sx(double x) => (x + 3000) / 6000.0 * W;
        public static double Sy(double z) => (z + 2000) / 4000.0 * H;

        private static readonly Rgb TerrainColor = Theme.Hex("#122232");
        private static readonly Rgb CloudColor = new Rgb { R = 159 / 255.0, G = 199 / 255.0, B = 232 / 255.0 };
        private static readonly Rgb NoFlyColor = new Rgb { R = 255 / 255.0, G = 75 / 255.0, B = 62 / 255.0 };

        public static Rgb[] Paint(MinimapView view, int matchTick)
        {
            var px = new Rgb[W * H];
            Fill(px, Theme.Bg);
            foreach (var t in World.Terrain)
                FillCircle(px, Sx(t.X), Sy(t.Z), t.R * 0.05, TerrainColor);
            foreach (var c in World.Clouds)
                BlendCircle(px, Sx(c.X), Sy(c.Z), c.R * 0.05, CloudColor, 0.25);
            foreach (var n in World.NoFlyZones)
                BlendStrokeCircle(px, Sx(n.X), Sy(n.Z), n.R * 0.05, NoFlyColor, 0.6);
            foreach (var z in view.Zones)
            {
                var spec = ZoneSpecOf(z.Id);
                if (spec == null) continue;
                var hex = System.Convert.ToString(Theme.ZoneColorHex(z.Contested, z.Owner));
                BlendStrokeCircle(px, Sx(spec.X), Sy(spec.Z), spec.R * 0.05, Theme.Hex(hex), 1);
            }
            foreach (var u in view.Units)
            {
                var cx = Sx(u.X);
                var cy = Sy(u.Z);
                if (u.Ghost)
                {
                    // §5.6 ruling: hollow stale dot, no age text (see header note)
                    BlendStrokeCircle(px, cx, cy, 2.5, Theme.Ghost, 1);
                }
                else
                {
                    var hex = System.Convert.ToString(Theme.SideColorHex(u.Owner));
                    FillCircle(px, cx, cy, u.Kind == Kinds.Airfield ? 5 : 2.5, Theme.Hex(hex));
                }
            }
            foreach (var baseHp in view.AirfieldHp)
            {
                var rgb = HudStyle.HpFracColor(baseHp.Frac);
                var x = baseHp.Owner == 0 ? 4 : W - 44;
                var yPos = baseHp.Owner == 0 ? H - 8 : 4;
                FillRect(px, x, yPos, 40 * baseHp.Frac, 4, rgb);
            }
            return px;
        }

        private static World.ZoneSpec ZoneSpecOf(string id)
        {
            foreach (var spec in World.Zones)
            {
                if (spec.Id == id) return spec;
            }
            return null;
        }

        private static void Fill(Rgb[] px, Rgb rgb)
        {
            for (var i = 0; i < px.Length; i++) px[i] = rgb;
        }

        private static void Blend(Rgb[] px, int i, Rgb src, double alpha)
        {
            var dst = px[i];
            px[i] = new Rgb
            {
                R = src.R * alpha + dst.R * (1 - alpha),
                G = src.G * alpha + dst.G * (1 - alpha),
                B = src.B * alpha + dst.B * (1 - alpha),
            };
        }

        private static void FillCircle(Rgb[] px, double cx, double cy, double r, Rgb rgb)
        {
            Loops(px, cx, cy, r, (x, i) => px[i] = rgb, filled: true);
        }

        private static void BlendCircle(Rgb[] px, double cx, double cy, double r, Rgb rgb, double alpha)
        {
            Loops(px, cx, cy, r, (x, i) => Blend(px, i, rgb, alpha), filled: true);
        }

        private static void BlendStrokeCircle(Rgb[] px, double cx, double cy, double r, Rgb rgb, double alpha)
        {
            Loops(px, cx, cy, r + 0.5, (d, i) =>
            {
                if (d <= r + 0.5 && d >= r - 0.5) Blend(px, i, rgb, alpha);
            }, filled: false);
        }

        private static void FillRect(Rgb[] px, double x, double yPos, double w, double h, Rgb rgb)
        {
            var x0 = (int)HudStyle.jsRound(x);
            var x1 = (int)HudStyle.jsRound(x + w);
            var y0 = (int)HudStyle.jsRound(yPos);
            var y1 = (int)HudStyle.jsRound(yPos + h);
            for (var yy = y0; yy < y1; yy++)
            {
                for (var xx = x0; xx < x1; xx++)
                {
                    if (xx < 0 || xx >= W || yy < 0 || yy >= H) continue;
                    px[yy * W + xx] = rgb;
                }
            }
        }

        private delegate void Plot(double dist, int index);

        private static void Loops(Rgb[] px, double cx, double cy, double r, Plot plot, bool filled)
        {
            var x0 = cx - r < 0 ? 0 : (int)(cx - r);
            var x1 = cx + r >= W ? W - 1 : (int)(cx + r);
            var y0 = cy - r < 0 ? 0 : (int)(cy - r);
            var y1 = cy + r >= H ? H - 1 : (int)(cy + r);
            for (var yy = y0; yy <= y1; yy++)
            {
                for (var xx = x0; xx <= x1; xx++)
                {
                    var dx = xx + 0.5 - cx;
                    var dy = yy + 0.5 - cy;
                    var d = System.Math.Sqrt(dx * dx + dy * dy);
                    if (filled && d > r) continue;
                    plot(d, yy * W + xx);
                }
            }
        }
    }
}
