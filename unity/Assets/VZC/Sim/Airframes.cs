// 1:1 port of frontend/src/combat/airframes.ts — the full 7-kind roster from
// docs/design/design.md §2.1. The starter's flat attack/defense numbers are
// retired (§2.3): attack became the matrix in Effectiveness.cs, defense is gone.

using System.Collections.Generic;

namespace VZC.Sim
{
    /// <summary>Airframe stat row (§2.1). TS `acceleration` is derived maxSpeed/2.</summary>
    public sealed class AirframeStats
    {
        public AirframeStats(string kind, double cost, double buildSeconds, double hp, double maxSpeed,
            double turnRate, double cruiseAlt, double weaponDps, double weaponRange, double sight, double radar)
        {
            Kind = kind;
            Cost = cost;
            BuildSeconds = buildSeconds;
            Hp = hp;
            MaxSpeed = maxSpeed;
            Acceleration = maxSpeed / 2; // ≈2 s to reach cruise speed
            TurnRate = turnRate;
            CruiseAlt = cruiseAlt;
            WeaponDps = weaponDps;
            WeaponRange = weaponRange;
            Sight = sight;
            Radar = radar;
        }

        public string Kind { get; }
        public double Cost { get; }
        /// <summary>seconds on the airfield build queue (§2.1)</summary>
        public double BuildSeconds { get; }
        /// <summary>per drone for squadrons (§4.3)</summary>
        public double Hp { get; }
        public double MaxSpeed { get; }
        public double Acceleration { get; }
        /// <summary>degrees per second</summary>
        public double TurnRate { get; }
        /// <summary>cosmetic altitude lane (§7.1); also the over-fly threshold vs terrain</summary>
        public double CruiseAlt { get; }
        /// <summary>vs the matrix baseline (fighters); 0 = unarmed</summary>
        public double WeaponDps { get; }
        public double WeaponRange { get; }
        public double Sight { get; }
        public double Radar { get; }
    }

    public static class Airframes
    {
        public static readonly Dictionary<string, AirframeStats> Table = new Dictionary<string, AirframeStats>
        {
            [Kinds.Drone] = new AirframeStats(Kinds.Drone, 140, 24, 20, 55, 240, 250, 5, 300, 350, 0),
            [Kinds.FighterJet] = new AirframeStats(Kinds.FighterJet, 260, 30, 130, 110, 90, 450, 30, 450, 600, 900),
            [Kinds.Helicopter] = new AirframeStats(Kinds.Helicopter, 220, 26, 110, 45, 120, 120, 20, 400, 500, 0),
            [Kinds.StealthBomber] = new AirframeStats(Kinds.StealthBomber, 520, 60, 90, 80, 45, 500, 6, 250, 600, 0),
            [Kinds.Interceptor] = new AirframeStats(Kinds.Interceptor, 320, 34, 120, 115, 90, 550, 22, 950, 600, 1000),
            [Kinds.Awacs] = new AirframeStats(Kinds.Awacs, 380, 48, 160, 70, 45, 900, 0, 0, 800, 2600),
            [Kinds.EwJammer] = new AirframeStats(Kinds.EwJammer, 300, 32, 60, 50, 240, 250, 0, 0, 400, 600),
        };

        public static AirframeStats Get(string kind) => Table[kind];

        /// <summary>airframe kinds in catalogue order (TS Object.keys order).</summary>
        public static readonly string[] All = new[]
        {
            Kinds.Drone, Kinds.FighterJet, Kinds.Helicopter, Kinds.StealthBomber,
            Kinds.Interceptor, Kinds.Awacs, Kinds.EwJammer,
        };
    }
}
