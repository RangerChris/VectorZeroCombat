# Asset registry

Every imported asset pack used by the Unity build: source, license, revision/URL,
and where it lands in `unity/Assets/`. Amend on every import (project rule).

Reference mockups driving the art direction (user-provided, not shipped assets):
- `Downloads/Luftkamp over øhavets slagmark.webp` — sea archipelago battle
- `Downloads/Luftkamp over bjergbasen.webp` — mountain airbase, HUD plates
- `Downloads/Drone-sverm over kystens slagmark.webp` — coastal drone swarm

| Asset | Source | License | Imported as | Used for |
|---|---|---|---|---|
| [zuujis-cc0/free-game-assets-aircraft](https://github.com/zuujis-cc0/free-game-assets) (f16, f15, f22, fa18, a320) | github.com/zuujis-cc0, v1.0.0 release | CC0 1.0 (`LICENSE.txt` in folder) | `unity/Assets/Resources/Models/Aircraft/*.glb` | fighterJet(f16), interceptor(f15), stealthBomber(f22, temp), ewJammer(fa18/E-18 stand-in), awacs(a320, temp) |
| Poly Haven `aerial_beach_01` (diff 2k) | polyhaven.com/a/aerial_beach_01 | CC0 1.0 | `Resources/Environment/Textures/sand_diff.jpg` | terrain sand splat |
| Poly Haven `leafy_grass` (diff 2k) | polyhaven.com/a/leafy_grass | CC0 1.0 | `Resources/Environment/Textures/leafy_grass_diff.jpg` | terrain grass splat |
| Poly Haven `aerial_rocks_01` (diff 2k) | polyhaven.com/a/aerial_rocks_01 | CC0 1.0 | `Resources/Environment/Textures/rock_diff.jpg` | terrain rock splat |
| Poly Haven `forest_ground_04` (diff 2k) | polyhaven.com/a/forest_ground_04 | CC0 1.0 | `Resources/Environment/Textures/forest_diff.jpg` | terrain forest splat |
| Poly Haven `kloofendal_48d_partly_cloudy_puresky` (hdr 4k) | polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky | CC0 1.0 | `Resources/Environment/Sky/sky_4k.hdr` | Skybox/Panoramic sky |

### Unity terrain bake — hard-won facts (2026-12-07)

- `TerrainData.SetHeights(array[x,y])`: **first array dim = Z index, second = X**
  (verified by roundtrip) — write `heights[zIndex, xIndex]`, splat likewise.
- `SetAlphamaps` throws ("Float array size wrong (layers should be 0)") unless
  `terrainLayers` is assigned **before** the call; `alphamapResolution` must be
  set before it as well.
- `CreateAsset(td)` **before** filling the data leaves the asset's default
  control texture zero → terrain renders black; set data first, then CreateAsset
  + `SetDirty` + `SaveAssets` (the mini-terrain bisect proved both directions).
- Duplicate `vz.terrain` objects from failed bakes stack in the scene and
  shadow the real one — keep exactly one.
- Play-mode `SaveOpenScenes` persists play-built objects into the scene file
  (a stray zone disc/structure got baked in once and cleaned after).
- ~~Open issue: a code-assigned materialTemplate renders the splat black~~ —
  RESOLVED 2026-12-07. Two stacked causes: (1) the bake scripts deleted and
  recreated `CombatTerrainData.asset` while the scene held three `vz.terrain`
  duplicates whose references became NULL (baked scene saved with orphaned
  refs), and (2) a fresh `Material(URP Terrain/Lit)` never gets `_Control`.
  Fix: single `vz.terrain` → `CombatTerrainData.asset` + `CombatTerrainMat.mat`
  with `_Control` = `TerrainData.GetAlphamapTexture(0)`, `_Splat0..3` =
  layer textures, `_NumLayersCount` = 4; scene-saved. Verified via
  flat-color splat bisect (screenshots/splat_colortest.png): islands = rock,
  sea floor = sand, patches = grass/forest. The brown plane beyond the terrain
  edges is the HDRI panorama's ground half, not a surface. Play-mode dark sea
  is the opaque ocean plane at `SeaLevel.Y`, expected.
- Editor was repeatedly left in play mode between CLI steps, failing later
  setup — always `editor.playmode stop` + verify `isPlaying=false` first.
- New facts from the 2026-12-07 repair session: `TerrainData.alphamapTexture`
  does not exist in 6000.4 — use `GetAlphamapTexture(0)`. A plain
  `AddComponent<Terrain>()` has no `TerrainCollider`; the baked scene now has
  one. `TerrainData2`/`MiniTerrainData` bisect leftovers deleted. The
  `WorldBuilder.BuildTerrain()` runtime fallback still binds no splats (and
  loads a nonexistent `grass_diff`) — dead while the baked terrain exists, but
  fix it before ever re-enabling runtime generation.
