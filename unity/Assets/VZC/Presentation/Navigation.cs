// 1:1 port of frontend/src/render/navigation.ts — WASD camera panning,
// presentation-only math for the 3D world (no sim use). The displacement
// lives in the ground plane (x/z): an RTS camera never sinks.

using System;
using VZC.Sim;

namespace VZC.Presentation
{
    /// <summary>Which movement keys are held right now.</summary>
    public struct KeyState
    {
        public bool Forward;
        public bool Back;
        public bool Left;
        public bool Right;
    }

    public static class Navigation
    {
        /// <summary>Ground-plane displacement for one frame. `forward` is the camera's
        /// ground-projected heading (normalized internally); diagonals are normalized
        /// so W+D is not faster.</summary>
        public static Vec2 WasdDisplacement(KeyState keys, Vec2 forward, double speed)
        {
            var len = Math.Sqrt(forward.X * forward.X + forward.Z * forward.Z);
            var fx = len == 0 ? 0 : forward.X / len;
            var fz = len == 0 ? 0 : forward.Z / len;
            // screen-right = forward × up (Y-up world)
            var rx = -fz;
            var rz = fx;
            var move = (keys.Forward ? 1 : 0) - (keys.Back ? 1 : 0);
            var strafe = (keys.Right ? 1 : 0) - (keys.Left ? 1 : 0);
            // (move, strafe) clamps diagonal length to 1 before scaling
            var ml = Math.Sqrt(move * (double)move + strafe * (double)strafe);
            if (ml == 0) ml = 1;
            return new Vec2(
                speed * ((move / ml) * fx + (strafe / ml) * rx),
                speed * ((move / ml) * fz + (strafe / ml) * rz));
        }
    }
}
