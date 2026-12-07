// World + entity renderer: builds the map dressing once (terrain cones, cloud
// spheres, zone rings) and keeps per-entity objects in sync with sim state.
// Consumes MatchState only (§11.5) — visuals: flat-shaded, team-tinted,
// twilight-lit silhouettes from VizKinds recipes.

using System.Collections.Generic;
using UnityEngine;
using VZC.Sim;
using static VZC.Sim.Kinds;

namespace VZC.Presentation
{
    public sealed class SceneRenderer : MonoBehaviour
    {
        public SimDriver Driver;
        public Material FlatMaterial; // assigned by GameBootstrap

        private readonly Dictionary<int, GameObject> bodies = new Dictionary<int, GameObject>();
        private readonly List<GameObject> zoneRings = new List<GameObject>();
        private readonly List<GameObject> tracers = new List<GameObject>();
        private readonly List<GameObject> bombs = new List<GameObject>();

        private double wallClock;

        private void Update()
        {
            var state = Driver != null ? Driver.State : null;
            if (state == null) return;
            wallClock += Time.deltaTime;
            SyncWorld(state);
            SyncEntities(state);
            SyncShots(state);
        }

        private void SyncWorld(MatchState state)
        {
            if (zoneRings.Count == 0)
            {
                foreach (var z in World.Zones)
                {
                    var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Object.Destroy(ring.GetComponent<Collider>());
                    ring.transform.position = new Vector3((float)z.X, 1.4f, (float)z.Z);
                    ring.transform.localScale = new Vector3((float)z.R * 2, 1, (float)z.R * 2);
                    zoneRings.Add(ring);
                }
            }
            for (var i = 0; i < state.Zones.Count && i < zoneRings.Count; i++)
            {
                var z = state.Zones[i];
                var rgb = UnityColor(Theme.Hex(Theme.ZoneColorHex(z.Contested, z.Owner)));
                var alpha = z.Contested
                    ? Mathf.Lerp(0.20f, 0.55f, (float)Ambience.Pulse(wallClock, 1.6))
                    : z.Owner.HasValue ? 0.25f : 0.12f;
                SetColor(zoneRings[i], rgb, alpha);
            }
        }

        /// <summary>Color helper: Rgb → engine Color with alpha.</summary>
        private static Color UnityColor(Rgb rgb, float alpha = 1)
        {
            return new Color((float)rgb.R, (float)rgb.G, (float)rgb.B, alpha);
        }

        private void SyncEntities(MatchState state)
        {
            var alive = new HashSet<int>();
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                alive.Add(id);
                if (!bodies.TryGetValue(id, out var body) || body == null)
                {
                    body = BuildEntity(e.Kind, e.Owner);
                    bodies[id] = body;
                }
                var lane = VizKinds.LaneOf(e.Kind);
                // honest meters now: structures sit on the islands, flyers at cruise alt
                var y = lane > 0
                    ? lane + SeaLevel.Y + Ambience.BobY(wallClock, lane)
                    : WorldBuilder.GroundY(e.Pos.X, e.Pos.Z) + 12;
                body.transform.position = new Vector3(
                    (float)e.Pos.X, (float)y, (float)e.Pos.Z);
                body.transform.rotation = Quaternion.Euler(0, (float)(-e.Heading * 180 / System.Math.PI), 0);
                // squadron attrition shrinks the delta planform (§4.3 carry)
                if (e.Kind == Drone && e.AliveCount.HasValue)
                {
                    var frac = Mathf.Clamp((float)e.AliveCount.Value / 12f, 0.2f, 1f);
                    var s = body.transform.localScale;
                    s.x = s.z = 0.6f + 0.4f * frac;
                    body.transform.localScale = s;
                }
                // visibility: undetected enemies disappear entirely (§5.6) — the
                // renderer shows commander truth for the human player (player 0)
                if (e.Owner == 0)
                {
                    body.SetActive(true);
                }
                else
                {
                    body.SetActive(Detection.VisibilityOf(e, 0, state.Tick) != Detection.Hidden);
                }
            }
            foreach (var kv in bodies)
            {
                if (!alive.Contains(kv.Key) && kv.Value != null)
                {
                    Destroy(kv.Value);
                    bodies.Remove(kv.Key);
                }
            }
        }

        private GameObject BuildEntity(string kind, int owner)
        {
            var root = new GameObject($"vz.{kind}.{owner}");
            var team = UnityColor(Theme.Hex(Theme.SideColorHex(owner)));
            var teamDim = new Color(team.r * 0.55f, team.g * 0.55f, team.b * 0.55f, 1);
            // imported CC0 model (docs/assets.md) when the kind has one
            var res = UnitModelCatalog.ResourceOf(kind);
            if (res != null)
            {
                var prefab = Resources.Load<GameObject>(res);
                if (prefab != null)
                {
                    var model = Object.Instantiate(prefab, root.transform, false);
                    var s = (float)UnitModelCatalog.ScaleOf(kind);
                    model.transform.localScale = new Vector3(s, s, s);
                    foreach (var r in model.GetComponentsInChildren<Renderer>())
                    {
                        r.material.SetColor("_BaseColor", team);
                        r.material.SetColor("_Color", team);
                    }
                    return root;
                }
            }
            var recipe = VizKinds.Recipe(kind);
            foreach (var part in recipe.Parts)
            {
                GameObject obj;
                if (part.Shape == Shape.Cube)
                {
                    obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
                }
                else
                {
                    var mesh = part.Shape == Shape.Cone ? MeshFactory.UnitCone() : MeshFactory.UnitCylinder();
                    obj = new GameObject("part");
                    var mf = obj.AddComponent<MeshFilter>();
                    mf.sharedMesh = mesh;
                    obj.AddComponent<MeshRenderer>();
                }
                Object.Destroy(obj.GetComponent<Collider>());
                obj.transform.SetParent(root.transform, false);
                obj.transform.localPosition = new Vector3((float)part.Ox, (float)part.Oy, (float)part.Oz);
                obj.transform.localScale = new Vector3((float)part.Sx, (float)part.Sy, (float)part.Sz);
                SetColor(obj, part.Tint == Tint.TeamBody ? teamDim
                    : part.Tint == Tint.TeamTrim ? team
                    : part.Tint == Tint.GlassBlue ? UnityColor(Theme.Accent, 0.8f)
                    : new Color(0.10f, 0.12f, 0.15f, 1), 1);
            }
            return root;
        }

        private void SyncShots(MatchState state)
        {
            // one pooled line per shot this tick; shots are per-tick fx (§4.1)
            foreach (var t in tracers) if (t != null) Object.Destroy(t);
            tracers.Clear();
            foreach (var shot in state.Shots)
            {
                if (shot.Owner == 1 && !shot.VisibleTo[0]) continue; // intel honesty (§11.2): unseen shooters keep their tracers
                var line = new GameObject("tracer");
                var lr = line.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.SetPosition(0, new Vector3((float)shot.From.X, 20, (float)shot.From.Z));
                lr.SetPosition(1, new Vector3((float)shot.To.X, 20, (float)shot.To.Z));
                var rgb = UnityColor(Theme.Hex(Theme.TracerHex(shot.Owner)));
                var mat = new Material(FlatMaterial != null ? FlatMaterial.shader : Shader.Find("Universal Render Pipeline/Unlit"));
                mat.color = new Color(rgb.r, rgb.g, rgb.b, 0.9f);
                if (lr.material != null) Object.Destroy(lr.material);
                lr.material = mat;
                lr.startWidth = 6;
                lr.endWidth = 2;
                tracers.Add(line);
            }
            while (bombs.Count < state.Bombs.Count)
            {
                var b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(b.GetComponent<Collider>());
                b.transform.localScale = new Vector3(14, 14, 14);
                SetColor(b, new Color(0.9f, 0.85f, 0.5f, 1), 1);
                bombs.Add(b);
            }
            for (var i = 0; i < state.Bombs.Count; i++)
            {
                bombs[i].SetActive(true);
                bombs[i].transform.position = new Vector3((float)state.Bombs[i].Pos.X, 30, (float)state.Bombs[i].Pos.Z);
            }
            for (var i = state.Bombs.Count; i < bombs.Count; i++) bombs[i].SetActive(false);
        }

        private void SetColor(GameObject obj, Color color, float alpha)
        {
            color.a = alpha;
            var r = obj.GetComponent<Renderer>();
            if (r == null) return;
            var mat = FlatMaterial != null ? FlatMaterial : Shader.Find("Universal Render Pipeline/Lit") != null ? new Material(Shader.Find("Universal Render Pipeline/Lit")) : null;
            if (mat == null) return;
            var m = new Material(mat.shader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1); // URP transparent
            m.renderQueue = alpha < 1 ? 3000 : 2000;
            if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Default")) Object.Destroy(r.sharedMaterial);
            r.material = m;
        }

        private void OnDestroy()
        {
            foreach (var kv in bodies) if (kv.Value != null) Object.Destroy(kv.Value);
            bodies.Clear();
        }
    }
}
