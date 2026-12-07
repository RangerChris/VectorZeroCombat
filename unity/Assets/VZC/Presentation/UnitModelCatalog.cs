// Single mapping: airframe kind → imported Resources model (docs/assets.md) or
// null for the procedural VizKinds recipe fallback. ScaleOf is used by
// SceneRenderer when instantiating the prefab.

namespace VZC.Presentation
{
    public static class UnitModelCatalog
    {
        /// <summary>True for every controllable airframe — imported model or recipe fallback.</summary>
        public static bool Has(string kind) => ResourceOf(kind) != null || kind is "drone" or "helicopter";

        public static string ResourceOf(string kind) => kind switch
        {
            "fighterJet" => "Models/Aircraft/f16",
            "interceptor" => "Models/Aircraft/f15",
            "stealthBomber" => "Models/Aircraft/f22",
            "ewJammer" => "Models/Aircraft/fa18",
            "awacs" => "Models/Aircraft/a320",
            // drone + helicopter keep the procedural recipes until a CC0 pack lands
            _ => null,
        };

        /// <summary>World scale for the prefab (models are authored in meters).</summary>
        public static double ScaleOf(string kind) => kind switch
        {
            "fighterJet" => 1.0,
            "interceptor" => 1.0,
            "stealthBomber" => 1.0,
            "ewJammer" => 1.0,
            "awacs" => 1.4,
            _ => 1.0,
        };
    }
}
