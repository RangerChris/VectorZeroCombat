// RTS camera rig (§8.6 minimap-era camera shape): WASD pan on the ground plane,
// right-drag yaw + middle/right-wheel zoom, orbit-polar offset math. The pure
// math lives in CameraMath (EditMode tested); the MonoBehaviour applies it.

using UnityEngine;
using UnityEngine.InputSystem;
using VZC.Sim;

namespace VZC.Presentation
{
    /// <summary>Pure camera-orbit math: yaw/pitch/distance → offset; clamps only.</summary>
    public static class CameraMath
    {
        public const double MinPitch = 0.25;
        public const double MaxPitch = 1.45;
        public const double MinDistance = 150;
        public const double MaxDistance = 3500;

        /// <summary>Camera offset from the pan target: yaw 0 looks from +X, pitch
        /// measured from the ground plane; pitch near MaxPitch ≈ top-down.</summary>
        public static Vec3 Offset(double yaw, double pitch, double distance)
        {
            var cp = System.Math.Cos(pitch);
            return new Vec3(
                distance * cp * System.Math.Cos(yaw),
                distance * System.Math.Sin(pitch),
                distance * cp * System.Math.Sin(yaw));
        }

        public static double ClampPitch(double pitch) => Clamp(pitch, MinPitch, MaxPitch);

        public static double ClampDistance(double distance) => Clamp(distance, MinDistance, MaxDistance);

        private static double Clamp(double v, double lo, double hi)
            => v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>Three doubles — the engine-free half of a position.</summary>
    public struct Vec3
    {
        public double X;
        public double Y;
        public double Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>Applies the rig: pan via Navigation.WasdDisplacement, yaw/pitch/zoom via clamps.</summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public double Yaw = System.Math.PI / 2; // start looking north over the map
        public double Pitch = 0.8;
        public double Distance = 1400;
        public double PanSpeed = 1400;
        public double ZoomSpeed = 900;
        public Vec2 Target = new Vec2(0, -1000); // on the south airfield island

        private void LateUpdate()
        {
            // active input handling is the Input System package — the legacy
            // UnityEngine.Input API throws there
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return;

            var dt = Time.deltaTime;
            var keys = new KeyState
            {
                Forward = kb.wKey.isPressed,
                Back = kb.sKey.isPressed,
                Left = kb.aKey.isPressed,
                Right = kb.dKey.isPressed,
            };
            // pan along the ground-projected heading
            var yawDir = new Vec2(System.Math.Cos(Yaw), System.Math.Sin(Yaw));
            var move = Navigation.WasdDisplacement(keys, yawDir, PanSpeed * dt);
            Target = new Vec2(
                VZC.Sim.World.ClampToMap(new Vec2(Target.X + move.X, 0)).X,
                VZC.Sim.World.ClampToMap(new Vec2(0, Target.Z + move.Z)).Z);

            var drag = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (drag)
            {
                var delta = mouse.delta.ReadValue();
                Yaw += delta.x * 0.01;
                Pitch = CameraMath.ClampPitch(Pitch + delta.y * 0.006);
            }
            var wheel = mouse.scroll.ReadValue().y;
            if (wheel != 0) Distance = CameraMath.ClampDistance(Distance - wheel * ZoomSpeed / 120.0);

            var o = CameraMath.Offset(Yaw, Pitch, Distance);
            var t = transform;
            var groundY = WorldBuilder.GroundY(Target.X, Target.Z); // basing on the real terrain
            t.position = new Vector3((float)(Target.X + o.X), (float)(groundY + o.Y), (float)(Target.Z + o.Z));
            t.rotation = Quaternion.LookRotation(
                new Vector3((float)(Target.X - t.position.x), (float)(groundY - t.position.y), (float)(Target.Z - t.position.z)).normalized,
                Vector3.up);
        }
    }
}
