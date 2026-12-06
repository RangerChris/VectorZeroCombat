// Pure cosmetic animation math for the render layer (design.md §11.5: rendering
// must never feed back into sim state). Everything here is deterministic — same
// input, same screen — so tests and screenshots stay reproducible.

/** Twilight-tactical palette: zenith deep-blue → warm horizon glow band */
export interface Rgb {
  r: number
  g: number
  b: number
}

const ZENITH: Rgb = { r: 0.012, g: 0.031, b: 0.075 }
const HORIZON: Rgb = { r: 0.247, g: 0.137, b: 0.188 }
const UNDERWORLD: Rgb = { r: 0.024, g: 0.039, b: 0.067 } // below-horizon dome (never seen directly, darkens the apron)

export interface CircleLike {
  x: number
  z: number
  r: number
}

export interface PointLike {
  x: number
  z: number
}

/** Gentle positional bob: 11 units sine per 5 s at mid-altitude, scaled by alt/450 */
export function bobY(tS: number, alt: number): number {
  return Math.sin((2 * Math.PI * tS) / 5) * (alt / 450) * 22
}

/** 0…1 cosine pulse for contested-zone rings (`tS` seconds, `periodS` cycle) */
export function pulse(tS: number, periodS: number): number {
  return (1 - Math.cos((2 * Math.PI * tS) / periodS)) / 2
}

/** Cloud layer drifts on +X and wraps inside the map (world.ts MAP_BOUNDS) */
export function drift(c: PointLike, tS: number): PointLike {
  const HALF = 3000 // map X span / 2
  const x = c.x + tS
  const wrapped = ((((x + HALF) % (2 * HALF)) + 2 * HALF) % (2 * HALF)) - HALF
  return { x: wrapped, z: c.z }
}

export interface BurstFx {
  scale: number // 1 = final shockwave radius
  opacity: number
}

export const BURST_SECONDS = 0.8

/** Explosion flash/shockwave: flash fades hard, ring expands with an ease-out */
export function burst(tS: number): BurstFx {
  if (tS <= 0) return { scale: 0, opacity: 1 }
  if (tS >= BURST_SECONDS) return { scale: 1, opacity: 0 }
  const k = tS / BURST_SECONDS
  const ease = 1 - (1 - k) * (1 - k) // quadratic ease-out
  return { scale: ease, opacity: 1 - k * k }
}

/** Deterministic PRNG (mulberry32) — ridges must not re-roll between renders */
function prng(seed: number): () => number {
  let a = seed >>> 0
  return () => {
    a = (a + 0x6d2b79f5) >>> 0
    let t = Math.imul(a ^ (a >>> 15), 1 | a)
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

export interface HillFx {
  x: number
  z: number
  r: number
  h: number
}

/** Static foothills skirted around each terrain ridge (render-only dressing) */
export function ridgeDecor(ridges: readonly CircleLike[]): HillFx[] {
  const hills: HillFx[] = []
  for (const t of ridges) {
    const rand = prng((Math.round(t.x) * 73856093) ^ (Math.round(t.z) * 19349663))
    const n = 6
    for (let i = 0; i < n; i++) {
      const angle = (i / n) * 2 * Math.PI + rand() * 0.5
      const r = t.r * (0.42 + rand() * 0.2)
      hills.push({
        x: t.x + Math.cos(angle) * r * 1.35,
        z: t.z + Math.sin(angle) * r * 1.35,
        r: t.r * (0.18 + rand() * 0.14),
        h: 140 + rand() * 260, // parent TERRAIN_HEIGHT is 800; foothills stay low
      })
    }
  }
  return hills
}

/** Vertical sky gradient mix: 0 = zenith, 1 = horizon glow (clamped);
 * `below` fades into the dark underworld past the horizon line */
export function skyMix(k: number, below = 0): Rgb {
  const t = Math.min(Math.max(k, 0), 1)
  const base = {
    r: ZENITH.r + (HORIZON.r - ZENITH.r) * t,
    g: ZENITH.g + (HORIZON.g - ZENITH.g) * t,
    b: ZENITH.b + (HORIZON.b - ZENITH.b) * t,
  }
  // below ≥ 1 keeps the seam from pinching: horizon → underworld, no snap
  const u = Math.min(Math.max(below, 0), 1)
  return {
    r: base.r + (UNDERWORLD.r - base.r) * u,
    g: base.g + (UNDERWORLD.g - base.g) * u,
    b: base.b + (UNDERWORLD.b - base.b) * u,
  }
}
