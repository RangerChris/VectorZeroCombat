// 1:1 port of frontend/src/combat/motion.ts — movement integrator primitives
// (§4.1 step 3): turn-rate-limited heading, speed × dt integration, border clamp.
// Shared by sim (orders) and bombing (egress).

using System;

namespace VZC.Sim
{
    public static class Motion
    {
        public const double Deg2Rad = Math.PI / 180;

        /// <summary>"close enough to the ordered point"</summary>
        public const double ArriveEps = 10;

        public static void MoveToPoint(Entity e, Vec2 point, AirframeStats stats)
        {
            var dx = point.X - e.Pos.X;
            var dz = point.Z - e.Pos.Z;
            var d = Math.Sqrt(dx * dx + dz * dz);
            // brake so the unit settles on the point instead of orbiting it
            var brakeDist = e.Speed * e.Speed / (2 * stats.Acceleration);
            var desired = d <= brakeDist ? Math.Sqrt(2 * stats.Acceleration * d) : stats.MaxSpeed;
            Steer(e, dx, dz, desired, stats);
            Integrate(e);
        }

        public static void Steer(Entity e, double dx, double dz, double desiredSpeed, AirframeStats stats)
        {
            if (dx * dx + dz * dz > 1e-6)
            {
                var maxTurn = stats.TurnRate * Deg2Rad * World.Dt;
                e.Heading = TurnToward(e.Heading, Math.Atan2(dz, dx), maxTurn);
            }
            var maxDelta = stats.Acceleration * World.Dt;
            var diff = Math.Min(desiredSpeed, stats.MaxSpeed) - e.Speed;
            e.Speed += diff > 0 ? Math.Min(diff, maxDelta) : Math.Max(diff, -maxDelta);
        }

        public static void Face(Entity e, Vec2 point, AirframeStats stats)
        {
            Brake(e, stats);
            var dx = point.X - e.Pos.X;
            var dz = point.Z - e.Pos.Z;
            if (dx * dx + dz * dz > 1e-6)
            {
                e.Heading = TurnToward(e.Heading, Math.Atan2(dz, dx), stats.TurnRate * Deg2Rad * World.Dt);
            }
        }

        public static void Brake(Entity e, AirframeStats stats)
        {
            var delta = stats.Acceleration * World.Dt;
            e.Speed = e.Speed <= delta ? 0 : e.Speed - delta;
        }

        public static double TurnToward(double current, double target, double maxTurn)
        {
            var diff = target - current;
            while (diff > Math.PI) diff -= 2 * Math.PI;
            while (diff < -Math.PI) diff += 2 * Math.PI;
            return current + Math.Max(-maxTurn, Math.Min(diff, maxTurn));
        }

        public static void Integrate(Entity e)
        {
            if (e.Speed <= 0)
            {
                e.Speed = 0;
                return;
            }
            var nx = e.Pos.X + Math.Cos(e.Heading) * e.Speed * World.Dt;
            var nz = e.Pos.Z + Math.Sin(e.Heading) * e.Speed * World.Dt;
            e.Pos = new Vec2(nx, nz);
            ClampToBorders(e);
        }

        /// <summary>§7.1/§7.6: hard border — positions clamp, heading flips to the inward cardinal.</summary>
        public static void ClampToBorders(Entity e)
        {
            var b = World.MapBounds;
            var x = Math.Min(Math.Max(e.Pos.X, b.MinX), b.MaxX);
            var z = Math.Min(Math.Max(e.Pos.Z, b.MinZ), b.MaxZ);
            if (x != e.Pos.X) e.Heading = e.Pos.X > b.MaxX ? Math.PI : 0;
            if (z != e.Pos.Z) e.Heading = e.Pos.Z > b.MaxZ ? -Math.PI / 2 : Math.PI / 2;
            e.Pos = new Vec2(x, z);
        }
    }
}
