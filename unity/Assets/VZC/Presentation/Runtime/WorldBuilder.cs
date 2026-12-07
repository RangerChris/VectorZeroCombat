// Builds the photoreal environment (reference mockups): a Terrain from the pure
// TerrainGen heights + splats, an ocean plane at sea level, HDRI sky, a
// reflection probe so water and jets pick up the sky. Pure generator in
// TerrainGen; this class is the Unity half.

using UnityEngine;
using VZC.Sim;

namespace VZC.Presentation
{
    public static class SeaLevel
    {
        /// <summary>World y of the water surface (heightmap 0 = −100 m sea floor).</summary>
        public const double Y = 100;
        public const double Floor = -100;
    }

    public sealed class WorldBuilder : MonoBehaviour
    {
        public const int HeightmapRes = 257;
        public const float SpanX = 12000;
        // Unity 6000.4 quirk found while debugging: non-square TerrainData never
        // renders — the footprint must be square. We span the map (6000×4000)
        // plus sea apron, so the square's extra Z extent is just deep water.
        public const float SpanZ = 12000;
        public const float MaxHeight = 900; // terrain size.y incl. the 100 m sea-floor shift

        public Terrain Terrain { get; private set; }

        public void Build()
        {
            // the terrain is baked into Combat.unity (edit-mode bake, see git log
            // "Bake air-archipelago terrain") — runtime generation was unreliable
            Terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
            if (Terrain == null) BuildTerrain(); // fallback: runtime generation path
            if (Terrain.materialTemplate == null)
            {
                // use the package's serialized TerrainLit material — a fresh runtime
                // Material(Terrain/Lit) never binds splat textures correctly here
                var mat = System.Array.Find(Resources.FindObjectsOfTypeAll<Material>(),
                    m => m != null && m.shader != null && m.shader.name == "Universal Render Pipeline/Terrain/Lit");
                if (mat != null) Terrain.materialTemplate = mat;
            }
            BuildOcean();
            BuildSky();
        }

        /// <summary>Terrain surface world height at a sim position (for unit basing).</summary>
        public static double GroundY(double x, double z) => TerrainGen.Height(x, z) - SeaLevel.Floor;

        private void BuildTerrain()
        {
            var res = HeightmapRes;
            var td = new TerrainData
            {
                heightmapResolution = res,
                size = new Vector3(SpanX, MaxHeight, SpanZ),
            };
            var heights = new float[res, res];
            for (var i = 0; i < res; i++)
                for (var j = 0; j < res; j++)
                {
                    var wx = -SpanX / 2 + i * (SpanX / (res - 1));
                    var wz = -SpanZ / 2 + j * (SpanZ / (res - 1));
                    heights[i, j] = (float)((TerrainGen.Height(wx, wz) - SeaLevel.Floor) / MaxHeight);                }
            td.SetHeights(0, 0, heights);
            // alphamap/layers must be complete BEFORE CreateTerrainGameObject —
            // a later SetAlphamaps at the default (mismatched) resolution left
            // the terrain silently invisible (bisect: photoreal-14..23)
            td.alphamapResolution = res;
            td.terrainLayers = SplatLayers();
            var splat = new float[res, res, 4];
            for (var i = 0; i < res; i++)
                for (var j = 0; j < res; j++)
                {
                    var wx = -SpanX / 2 + i * (SpanX / (res - 1));
                    var wz = -SpanZ / 2 + j * (SpanZ / (res - 1));
                    var h = TerrainGen.Height(wx, wz);
                    var dz = (double)(h - TerrainGen.Height(wx + 100, wz)) / 100;
                    var dx = (double)(h - TerrainGen.Height(wx, wz + 100)) / 100;
                    var grad = System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dz));
                    var slope = System.Math.Min(1, grad / 0.8); // 1 ≈ 38°+
                    var w = TerrainGen.SplatWeights(h, slope, TerrainGen.PatchNoise(wx, wz));
                    for (var k = 0; k < 4; k++) splat[i, j, k] = (float)w[k];
                }
            td.SetAlphamaps(0, 0, splat);

            var go = Terrain.CreateTerrainGameObject(td);
            Terrain = go.GetComponent<Terrain>();
            Terrain.name = "vz.terrain";
            Terrain.materialTemplate = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));
        }

        private static TerrainLayer[] SplatLayers()
        {
            return new[]
            {
                Layer("Environment/Textures/sand_diff"),
                Layer("Environment/Textures/grass_diff"),
                Layer("Environment/Textures/rock_diff"),
                Layer("Environment/Textures/forest_diff"),
            };
        }

        private static TerrainLayer Layer(string res2) =>
            new TerrainLayer { diffuseTexture = Resources.Load<Texture2D>(res2), tileSize = new Vector2(220, 220) };

        private void BuildOcean()
        {
            var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "vz.ocean";
            Object.Destroy(water.GetComponent<Collider>());
            water.transform.position = new Vector3(0, (float)SeaLevel.Y, 0);
            water.transform.localScale = new Vector3(3200, 1, 3200); // plane primitive is 10×10 → 320 km
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", new Color(0.043f, 0.137f, 0.196f)); // deep sea blue
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.92f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.05f);
            water.GetComponent<Renderer>().material = m;
        }

        private void BuildSky()
        {
            var tex = Resources.Load<Texture2D>("Environment/Sky/sky_4k");
            var sky = new Material(Shader.Find("Skybox/Panoramic"));
            if (sky.HasProperty("_MainTex")) sky.SetTexture("_MainTex", tex);
            if (sky.HasProperty("_Tex")) sky.SetTexture("_Tex", tex);
            if (sky.HasProperty("_Mapping")) sky.SetFloat("_Mapping", 1); // equirectangular
            if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", 1.0f);
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            UnityEngine.DynamicGI.UpdateEnvironment();
        }

        /// <summary>One-directional sun matched to the HDRI; ambient comes from the sky.</summary>
        public void BuildSun()
        {
            var sunGo = new GameObject("vz.sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 2.4f;
            sun.color = new Color(1.0f, 0.96f, 0.9f);
            sunGo.transform.rotation = Quaternion.Euler(32, 150, 0);
            sunGo.transform.SetParent(transform, false);
        }

        /// <summary>Global probe: water and jets reflect the sky.</summary>
        public void BuildProbe()
        {
            var probeGo = new GameObject("vz.probe");
            probeGo.transform.position = new Vector3(0, 1500, 0);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.size = new Vector3(30000, 20000, 30000);
            probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
            probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
            probe.intensity = 1f;
            probe.RenderProbe();
        }
    }
}
