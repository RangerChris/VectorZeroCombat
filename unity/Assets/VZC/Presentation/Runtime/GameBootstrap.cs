// Runtime bootstrap: one GameObject builds the camera, twilight lighting, the
// map dressing (terrain cones + cloud spheres + floor) and starts a match. The
// saved scene contains only this object, so a batch-created scene is complete.

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VZC.Sim;
using static VZC.Sim.Kinds;

namespace VZC.Presentation
{
    public sealed class GameBootstrap : MonoBehaviour
    {
        public SimDriver Driver;
        public SceneRenderer Renderer_;
        public CameraRig Rig;
        public Camera Cam;

        public uint[] Seed = new uint[] { 9, 9, 9, 9 };

        private void Awake()
        {
            // material with the URP lit shader for all tinted primitives
            var lit = new Material(Shader.Find("Universal Render Pipeline/Lit"));

            // twilight lighting: dim blue ambient + a low warm sun + gradient sky
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.10f, 0.13f, 0.20f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.000042f; // TS §App fogExp2 #0d1830, 0.000042
            RenderSettings.fogColor = new Color(0.051f, 0.094f, 0.188f);
            RenderSettings.skybox = SkyboxMaterial();

            // S2 look tuning: bloom + vignette volume (§App.tsx twilight pass)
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

            var sunGo = new GameObject("vz.sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.color = new Color(1.0f, 0.82f, 0.68f); // dusk-orange key light
            sunGo.transform.rotation = Quaternion.Euler(38, 35, 0);

            var fillGo = new GameObject("vz.fill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.35f;
            fill.color = new Color(0.35f, 0.5f, 1.0f); // cool blue sky fill
            fillGo.transform.rotation = Quaternion.Euler(50, 205, 0);

            // camera
            var camGo = new GameObject("vz.camera");
            Cam = camGo.AddComponent<Camera>();
            Cam.clearFlags = CameraClearFlags.Skybox; // procedural gradient sky
            Cam.backgroundColor = new Color(0.012f, 0.031f, 0.075f); // zenith tint
            Cam.farClipPlane = 30000;
            camGo.AddComponent<AudioListener>();
            var urp = UnityEngine.Object.FindAnyObjectByType<UniversalAdditionalCameraData>();
            if (urp == null) urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true; // bloom + vignette
            Rig = camGo.AddComponent<CameraRig>();

            // ground apron
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(floor.GetComponent<Collider>());
            floor.name = "vz.floor";
            floor.transform.position = new Vector3(0, -4, 0);
            floor.transform.localScale = new Vector3(6400, 2, 4400);
            Tint(floor, new Color(0.051f, 0.086f, 0.149f, 1), lit); // TS slab #0d1626

            // §7.3 terrain ridges + foothills + clouds
            foreach (var c in World.Terrain)
            {
                AddCone(c.X, c.Z, c.R * 2, World.TerrainHeight);
                foreach (var h in Ambience.RidgeDecor((new[] { c })))
                {
                    AddCone(h.X, h.Z, h.R * 2, h.H);
                }
            }
            foreach (var c in World.Clouds)
            {
                var cloud = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(cloud.GetComponent<Collider>());
                cloud.name = "vz.cloud";
                cloud.transform.position = new Vector3((float)c.X, 940, (float)c.Z);
                cloud.transform.localScale = new Vector3((float)c.R * 2.4f, 90, (float)c.R * 2.4f);
                Tint(cloud, new Color(0.55f, 0.60f, 0.72f, 0.5f), lit);
            }

            // the sim + world sync
            var driverGo = new GameObject("vz.sim");
            Driver = driverGo.AddComponent<SimDriver>();
            Driver.NewMatch(Seed);
            driverGo.transform.SetParent(transform, false);

            var renderGo = new GameObject("vz.renderer");
            Renderer_ = renderGo.AddComponent<SceneRenderer>();
            Renderer_.Driver = Driver;
            Renderer_.FlatMaterial = lit;
            renderGo.transform.SetParent(transform, false);
        }

        /// <summary>Gradient skybox from the palette tokens (shader lerps SkyMix).</summary>
        private static Material SkyboxMaterial()
        {
            var m = new Material(Shader.Find("VZC/TwilightSky"));
            m.SetColor("_Zenith", Col(Palette.Zenith));
            m.SetColor("_Horizon", Col(Palette.Horizon));
            m.SetColor("_Underworld", Col(Palette.Underworld));
            return m;
        }

        private static Color Col(Rgb rgb) => new((float)rgb.R, (float)rgb.G, (float)rgb.B);

        private void AddCone(double x, double z, double diameter, double height)
        {
            var go = new GameObject("vz.hill");
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = MeshFactory.UnitCone();
            var mr = go.AddComponent<MeshRenderer>();
            go.transform.position = new Vector3((float)x, 0, (float)z);
            go.transform.localScale = new Vector3((float)diameter, (float)height, (float)diameter);
            Tint(go, new Color(0.14f, 0.13f, 0.18f, 1), mr == null ? null : new Material(Shader.Find("Universal Render Pipeline/Lit")));
        }

        private static void Tint(GameObject obj, Color color, Material lit)
        {
            var r = obj.GetComponent<Renderer>();
            if (r == null || lit == null) return;
            var m = new Material(lit.shader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
            r.material = m;
        }
    }
}
