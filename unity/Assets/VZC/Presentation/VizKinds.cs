// Low-poly silhouette recipes (§1 art direction): each airframe/structure reads
// as what it represents with recognizable flat-shaded silhouettes built from a
// few primitives. Pure data + helpers — the runtime renderer consumes these;
// no UnityEngine here. Port of the render/ scene layout (frontend render/).

using System;
using System.Collections.Generic;
using VZC.Sim;

namespace VZC.Presentation
{
    public enum Shape
    {
        Cube,
        Cone,
        Cylinder,
    }

    /// <summary>What a part is tinted: team chrome or a fixed role color.</summary>
    public enum Tint
    {
        TeamBody, // side color, dimmed
        TeamTrim, // side color, bright
        DarkMetal,
        GlassBlue,
    }

    public sealed class VizPart
    {
        public Shape Shape;
        /// <summary>Primitive scale in meters (x, y, z) — Unity primitive bases are 1 m.</summary>
        public double Sx, Sy, Sz;
        /// <summary>Offset from the entity origin, X along flight axis, Y up.</summary>
        public double Ox, Oy, Oz;
        public Tint Tint;
    }

    public sealed class VizRecipe
    {
        public string Kind;
        public List<VizPart> Parts = new List<VizPart>();
        /// <summary>Render height of the entity origin (cruise lane for airframes).</summary>
        public double Alt;
    }

    public static class VizKinds
    {
        // §7.1 cruise lanes mirror Airframes.cruiseAlt; structures sit on the ground.
        private static readonly Dictionary<string, double> Lanes = new Dictionary<string, double>
        {
            [Kinds.Drone] = 250,
            [Kinds.FighterJet] = 450,
            [Kinds.Helicopter] = 120,
            [Kinds.StealthBomber] = 500,
            [Kinds.Interceptor] = 550,
            [Kinds.Awacs] = 900,
            [Kinds.EwJammer] = 250,
            [Kinds.Airfield] = 0,
            [Kinds.AaBattery] = 0,
            [Kinds.RadarStation] = 0,
            [Kinds.SupplyDepot] = 0,
        };

        /// <summary>Scaled bob amplitude, per airframe kind (§11.5: 22 at alt 450).</summary>
        public static double LaneOf(string kind) => Lanes[kind];

        /// <summary>Silhouette per kind — fuselage down the +X flight axis, Y up.</summary>
        public static VizRecipe Recipe(string kind)
        {
            VizRecipe r;
            switch (kind)
            {
                case Kinds.FighterJet:
                    r = Jet(0.75);
                    break;
                case Kinds.Interceptor:
                    r = Jet(0.9);
                    r.Parts.Add(new VizPart { Shape = Shape.Cone, Sx = 5, Sy = 1.2, Sz = 2, Ox = 5, Oy = 0, Oz = 2, Tint = Tint.TeamTrim }); // big wingtip rail
                    break;
                case Kinds.Drone:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cone, Sx = 8, Sy = 0.8, Sz = 0.8, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal }, // flat delta planform
                            new VizPart { Shape = Shape.Cube, Sx = 2, Sy = 0.5, Sz = 0.5, Ox = -1, Oy = -0.3, Oz = 0, Tint = Tint.TeamTrim }, // sensor head
                        },
                    };
                    break;
                case Kinds.Helicopter:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cube, Sx = 9, Sy = 2.6, Sz = 2.4, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.TeamBody }, // fuselage
                            new VizPart { Shape = Shape.Cube, Sx = 1.6, Sy = 1.2, Sz = 1.2, Ox = 5.5, Oy = 0.4, Oz = 0, Tint = Tint.GlassBlue }, // nose
                            new VizPart { Shape = Shape.Cylinder, Sx = 0.4, Sy = 0.4, Sz = 0.4, Ox = -4.5, Oy = 1.6, Oz = 0, Tint = Tint.DarkMetal }, // mast
                            new VizPart { Shape = Shape.Cube, Sx = 16, Sy = 0.25, Sz = 1.1, Ox = -4.5, Oy = 1.9, Oz = 0, Tint = Tint.DarkMetal }, // rotor
                            new VizPart { Shape = Shape.Cube, Sx = 0.3, Sy = 2, Sz = 1.6, Ox = -5.2, Oy = 0.6, Oz = 0, Tint = Tint.TeamTrim }, // fin
                        },
                    };
                    break;
                case Kinds.StealthBomber:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cube, Sx = 16, Sy = 1, Sz = 1.6, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal }, // flying wing
                            new VizPart { Shape = Shape.Cube, Sx = 7, Sy = 0.9, Sz = 7, Ox = -3, Oy = -0.2, Oz = 0, Tint = Tint.TeamBody }, // blended core
                            new VizPart { Shape = Shape.Cube, Sx = 2.5, Sy = 0.5, Sz = 0.5, Ox = -7.5, Oy = 0.6, Oz = 0, Tint = Tint.TeamTrim }, // tail pipe row
                        },
                    };
                    break;
                case Kinds.Awacs:
                    r = Jet(1.4);
                    r.Parts.Add(new VizPart { Shape = Shape.Cylinder, Sx = 6, Sy = 0.6, Sz = 6, Ox = 0, Oy = 2.2, Oz = 0, Tint = Tint.DarkMetal }); // radar dish
                    r.Parts.Add(new VizPart { Shape = Shape.Cylinder, Sx = 0.3, Sy = 1.8, Sz = 0.3, Ox = 0, Oy = 1.2, Oz = 0, Tint = Tint.DarkMetal }); // mast
                    break;
                case Kinds.EwJammer:
                    r = Jet(1.1);
                    r.Parts.Add(new VizPart { Shape = Shape.Cube, Sx = 1, Sy = 2.5, Sz = 6, Ox = 0, Oy = 1.6, Oz = 0, Tint = Tint.DarkMetal }); // antenna array
                    break;
                case Kinds.Airfield:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cylinder, Sx = 500, Sy = 6, Sz = 500, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal }, // pad disc
                            new VizPart { Shape = Shape.Cube, Sx = 90, Sy = 26, Sz = 60, Ox = 0, Oy = 13, Oz = -30, Tint = Tint.TeamBody }, // hangar block
                            new VizPart { Shape = Shape.Cube, Sx = 10, Sy = 44, Sz = 10, Ox = 30, Oy = 22, Oz = -30, Tint = Tint.TeamTrim }, // control tower
                        },
                    };
                    break;
                case Kinds.AaBattery:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cylinder, Sx = 140, Sy = 10, Sz = 140, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal }, // base disc
                            new VizPart { Shape = Shape.Cube, Sx = 44, Sy = 18, Sz = 34, Ox = 0, Oy = 18, Oz = 0, Tint = Tint.TeamBody }, // turret
                            new VizPart { Shape = Shape.Cylinder, Sx = 1.6, Sy = 1.6, Sz = 50, Ox = 14, Oy = 30, Oz = 12, Tint = Tint.TeamTrim }, // gun barrels
                        },
                    };
                    break;
                case Kinds.RadarStation:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cylinder, Sx = 90, Sy = 8, Sz = 90, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal }, // pad
                            new VizPart { Shape = Shape.Cylinder, Sx = 1.4, Sy = 1.4, Sz = 34, Ox = 0, Oy = 22, Oz = 0, Tint = Tint.TeamBody }, // mast
                            new VizPart { Shape = Shape.Cube, Sx = 60, Sy = 22, Sz = 3, Ox = 0, Oy = 44, Oz = 0, Tint = Tint.TeamTrim }, // rotating panel
                        },
                    };
                    break;
                case Kinds.SupplyDepot:
                    r = new VizRecipe
                    {
                        Kind = kind,
                        Parts =
                        {
                            new VizPart { Shape = Shape.Cylinder, Sx = 70, Sy = 8, Sz = 70, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.DarkMetal },
                            new VizPart { Shape = Shape.Cube, Sx = 64, Sy = 20, Sz = 36, Ox = 0, Oy = 16, Oz = 0, Tint = Tint.TeamBody }, // crates block
                            new VizPart { Shape = Shape.Cylinder, Sx = 13, Sy = 13, Sz = 13, Ox = -22, Oy = 10, Oz = -14, Tint = Tint.TeamTrim }, // fuel drum
                        },
                    };
                    break;
                default:
                    throw new ArgumentException($"no silhouette recipe for {kind}");
            }
            return r;
        }

        /// <summary>The fighter family: swept wings + tail; jetScale widens the heavier frames.</summary>
        private static VizRecipe Jet(double jetScale)
        {
            return new VizRecipe
            {
                Parts =
                {
                    new VizPart { Shape = Shape.Cube, Sx = 10 * jetScale, Sy = 1.1 * jetScale, Sz = 1.3 * jetScale, Ox = 0, Oy = 0, Oz = 0, Tint = Tint.TeamBody }, // fuselage
                    new VizPart { Shape = Shape.Cube, Sx = 3 * jetScale, Sy = 0.4, Sz = 9 * jetScale, Ox = -2 * jetScale, Oy = 0, Oz = 0, Tint = Tint.TeamTrim }, // swept wings
                    new VizPart { Shape = Shape.Cube, Sx = 1.6 * jetScale, Sy = 2 * jetScale, Sz = 0.4 * jetScale, Ox = -4 * jetScale, Oy = 0.8, Oz = 0, Tint = Tint.TeamTrim }, // tail fin
                    new VizPart { Shape = Shape.Cone, Sx = 3 * jetScale, Sy = 1 * jetScale, Sz = 1.1 * jetScale, Ox = 5.5 * jetScale, Oy = 0, Oz = 0, Tint = Tint.GlassBlue }, // nose cone
                },
            };
        }
    }
}
