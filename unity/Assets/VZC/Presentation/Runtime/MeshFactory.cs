// Unit-size flat-shaded meshes for the silhouette recipes (§1 art direction:
// low-poly, recognizable shapes, no textures/no imported assets). Cube uses the
// engine's 1 m primitive; cylinder/cone are built here at unit size so part
// scales are honest meters.

using System.Collections.Generic;
using UnityEngine;

namespace VZC.Presentation
{
    public static class MeshFactory
    {
        private static Mesh unitCylinder;
        private static Mesh unitCone;

        /// <summary>Cached unit cylinder: diameter 1, height 1, 8 segments.</summary>
        public static Mesh UnitCylinder()
        {
            if (unitCylinder != null) return unitCylinder;
            unitCylinder = BuildRounded(8, tall: false);
            return unitCylinder;
        }

        /// <summary>Cached unit cone: base diameter 1 at y=0, apex at y=+1, 8 segments.</summary>
        public static Mesh UnitCone()
        {
            if (unitCone != null) return unitCone;
            unitCone = BuildRounded(8, tall: true);
            return unitCone;
        }

        private static Mesh BuildRounded(int seg, bool tall)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var height = tall ? 1 : 0; // cone apex y, cylinder top y
            for (var i = 0; i < seg; i++)
            {
                var a = i / (double)seg * 2 * System.Math.PI;
                verts.Add(new Vector3((float)(0.5 * System.Math.Cos(a)), highSide(tall), (float)(0.5 * System.Math.Sin(a))));
            }
            var center = verts.Count;
            verts.Add(new Vector3(0, height, 0));
            var cap = verts.Count;
            verts.Add(new Vector3(0, 0, 0));
            for (var i = 0; i < seg; i++)
            {
                var next = (i + 1) % seg;
                tris.Add(i);
                tris.Add(next);
                tris.Add(center);
                tris.Add(next);
                tris.Add(i);
                tris.Add(cap);
            }
            var mesh = new Mesh
            {
                vertices = verts.ToArray(),
                triangles = tris.ToArray(),
                name = tall ? "VZC.UnitCone" : "VZC.UnitCylinder",
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float highSide(bool tall) => tall ? 0f : 1f;
    }
}
