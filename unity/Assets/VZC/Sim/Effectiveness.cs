// 1:1 port of frontend/src/combat/effectiveness.ts — the §3 damage matrix.
// One table drives all damage: dps × mult (× dt at apply time). The stealth
// bomber's row is its tail gun — the bombing run is a later-phase discrete
// weapon (§4.5). AA's STRUCT cell is "—" in the doc and is 0 here (AA never
// shoots structures). AWACS / EW jammer have no row at all.

using System.Collections.Generic;

namespace VZC.Sim
{
    public static class TargetClasses
    {
        public const string Light = "LIGHT";
        public const string Fighter = "FIGHTER";
        public const string Heli = "HELI";
        public const string Stealth = "STEALTH";
        public const string Itc = "ITC";
        public const string Support = "SUPPORT";
        public const string Struct = "STRUCT";
    }

    public static class Effectiveness
    {
        /// <summary>Rows in TS Object.keys(BASE_DPS) declaration order.</summary>
        public static readonly string[] WeaponRows =
        {
            Kinds.FighterJet, Kinds.Drone, Kinds.Helicopter, Kinds.Interceptor,
            Kinds.StealthBomber, Kinds.AaBattery,
        };

        public static readonly Dictionary<string, double> BaseDps = new Dictionary<string, double>
        {
            [Kinds.FighterJet] = 30,
            [Kinds.Drone] = 5,
            [Kinds.Helicopter] = 20,
            [Kinds.Interceptor] = 22,
            [Kinds.StealthBomber] = 6,
            [Kinds.AaBattery] = 34,
        };

        /// <summary>§3 stealthBomber bomb row (base 380/pass; one bomb per run, §4.5). The
        /// STEALTH cell is "n/a" — a blast never reaches its own launcher (release at
        /// 300 m vs 160 m blast), modeled as no effect.</summary>
        public const double BombBaseDamage = 380;

        private static readonly Dictionary<string, double> BombMults = new Dictionary<string, double>
        {
            [TargetClasses.Light] = 1.2,
            [TargetClasses.Fighter] = 0.7,
            [TargetClasses.Heli] = 0.9,
            [TargetClasses.Stealth] = 0,
            [TargetClasses.Itc] = 0.8,
            [TargetClasses.Support] = 1.6,
            [TargetClasses.Struct] = 2.0,
        };

        private static readonly Dictionary<string, Dictionary<string, double>> Mults =
            new Dictionary<string, Dictionary<string, double>>
            {
                [Kinds.FighterJet] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 1.6, [TargetClasses.Fighter] = 1.0, [TargetClasses.Heli] = 1.5,
                    [TargetClasses.Stealth] = 0.8, [TargetClasses.Itc] = 1.1, [TargetClasses.Support] = 1.6,
                    [TargetClasses.Struct] = 0.6,
                },
                [Kinds.Drone] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 0.8, [TargetClasses.Fighter] = 0.55, [TargetClasses.Heli] = 1.2,
                    [TargetClasses.Stealth] = 1.1, [TargetClasses.Itc] = 0.5, [TargetClasses.Support] = 0.9,
                    [TargetClasses.Struct] = 1.4,
                },
                [Kinds.Helicopter] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 1.3, [TargetClasses.Fighter] = 0.55, [TargetClasses.Heli] = 1.0,
                    [TargetClasses.Stealth] = 0.9, [TargetClasses.Itc] = 0.8, [TargetClasses.Support] = 1.0,
                    [TargetClasses.Struct] = 1.5,
                },
                [Kinds.Interceptor] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 1.4, [TargetClasses.Fighter] = 0.5, [TargetClasses.Heli] = 2.2,
                    [TargetClasses.Stealth] = 2.0, [TargetClasses.Itc] = 0.9, [TargetClasses.Support] = 2.4,
                    [TargetClasses.Struct] = 0.35,
                },
                [Kinds.StealthBomber] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 1.0, [TargetClasses.Fighter] = 0.4, [TargetClasses.Heli] = 0.5,
                    [TargetClasses.Stealth] = 0.4, [TargetClasses.Itc] = 0.4, [TargetClasses.Support] = 0.4,
                    [TargetClasses.Struct] = 0.2,
                },
                [Kinds.AaBattery] = new Dictionary<string, double>
                {
                    [TargetClasses.Light] = 1.9, [TargetClasses.Fighter] = 1.0, [TargetClasses.Heli] = 1.9,
                    [TargetClasses.Stealth] = 1.3, [TargetClasses.Itc] = 1.0, [TargetClasses.Support] = 1.6,
                    [TargetClasses.Struct] = 0,
                },
            };

        private static readonly Dictionary<string, string> ClassByKind = new Dictionary<string, string>
        {
            [Kinds.Drone] = TargetClasses.Light,
            [Kinds.EwJammer] = TargetClasses.Light,
            [Kinds.FighterJet] = TargetClasses.Fighter,
            [Kinds.Helicopter] = TargetClasses.Heli,
            [Kinds.StealthBomber] = TargetClasses.Stealth,
            [Kinds.Interceptor] = TargetClasses.Itc,
            [Kinds.Awacs] = TargetClasses.Support,
            [Kinds.Airfield] = TargetClasses.Struct,
            [Kinds.AaBattery] = TargetClasses.Struct,
            [Kinds.RadarStation] = TargetClasses.Struct,
            [Kinds.SupplyDepot] = TargetClasses.Struct,
        };

        public static string TargetClassOf(string kind) => ClassByKind[kind];

        public static double Multiplier(string attacker, string target)
        {
            return Mults.TryGetValue(attacker, out var row) ? row[target] : 0;
        }

        public static double Damage(string attacker, string target)
        {
            var mult = Multiplier(attacker, target);
            return BaseDps.TryGetValue(attacker, out var dps) ? dps * mult : 0;
        }

        public static double BombDamage(string target)
        {
            return BombBaseDamage * BombMults[target];
        }
    }
}
