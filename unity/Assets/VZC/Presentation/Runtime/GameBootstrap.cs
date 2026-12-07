// Runtime bootstrap: one GameObject builds the photoreal environment
// (WorldBuilder: terrain + ocean + HDRI sky + sun + probe), the camera rig,
// twilight post-processing and starts a match. The saved scene contains only
// this object, so a batch-created scene is complete.

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VZC.Sim;

namespace VZC.Presentation
{
    public sealed class GameBootstrap : MonoBehaviour
    {
        public SimDriver Driver;
        public SceneRenderer Renderer_;
        public CameraRig Rig;
        public Camera Cam;
        public WorldBuilder World;

        public uint[] Seed = new uint[] { 9, 9, 9, 9 };

        private void Awake()
        {
            // light haze for aerial depth (reference plates read slightly misty)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.000042f;
            RenderSettings.fogColor = new Color(0.62f, 0.70f, 0.80f);

            // S2 look: bloom softens the sunlit water; vignette frames the plate
            var volGo = new GameObject("vz.postfx");
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = profile.Add<Bloom>();
            bloom.threshold.overrideState = true;
            bloom.threshold.value = (float)PostFx.BloomThreshold;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = (float)PostFx.BloomIntensity;
            var vig = profile.Add<Vignette>();
            vig.intensity.overrideState = true;
            vig.intensity.value = (float)PostFx.VignetteIntensity;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = (float)PostFx.VignetteSmoothness;
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.profile = profile;

            // camera
            var camGo = new GameObject("vz.camera");
            Cam = camGo.AddComponent<Camera>();
            Cam.clearFlags = CameraClearFlags.Skybox;
            Cam.farClipPlane = 40000;
            camGo.AddComponent<AudioListener>();
            var urp = UnityEngine.Object.FindAnyObjectByType<UniversalAdditionalCameraData>();
            if (urp == null) urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            Rig = camGo.AddComponent<CameraRig>();

            // world: terrain, ocean, sky, sun, probe
            var worldGo = new GameObject("vz.world");
            World = worldGo.AddComponent<WorldBuilder>();
            World.Build();
            World.BuildSun();
            World.BuildProbe();

            // the sim + world sync; the HUD's §10.2 difficulty picker spawns the
            // match (SceneRenderer and CameraRig tolerate a null State until then)
            var driverGo = new GameObject("vz.sim");
            Driver = driverGo.AddComponent<SimDriver>();
            driverGo.transform.SetParent(transform, false);

            var renderGo = new GameObject("vz.renderer");
            Renderer_ = renderGo.AddComponent<SceneRenderer>();
            Renderer_.Driver = Driver;
            renderGo.transform.SetParent(transform, false);
            // the §8.6 HUD (VZC.UI assembly) attaches itself after scene load —
            // Presentation cannot reference UI (VZC.UI depends on Presentation)
        }
    }
}
