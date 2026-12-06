import { useMemo, useRef } from 'react'
import { useFrame } from '@react-three/fiber'
import { Grid } from '@react-three/drei'
import {
  BackSide,
  BufferAttribute,
  MathUtils,
  SphereGeometry,
  type Group,
} from 'three'
import { CLOUDS, NO_FLY_ZONES, TERRAIN } from '../combat'
import { drift, ridgeDecor, skyMix } from './ambience'

// §7.3 world dressing: sky dome, ground, seated terrain, drifting clouds.
// Everything here is render-only — the sim owns the circle data it visualizes.

const MAP_W = 6000 // world.ts MAP_BOUNDS X span
const MAP_D = 4000 // Z span
const SKIRT = 120 // apron beyond the playfield before the void
const RIDGE_H = 800 // world.ts TERRAIN_HEIGHT (not re-exported; sim-internal)

/** Gradient sky dome (procedural vertex colors, no textures). Warm horizon
 * band → deep zenith; unaffected by fog so the gradient stays readable. */
function SkyDome() {
  const geo = useMemo(() => {
    const R = 40000
    const g = new SphereGeometry(R, 32, 14)
    const pos = g.attributes.position
    const colors = new Float32Array(pos.count * 3)
    for (let i = 0; i < pos.count; i++) {
      // upper half: horizon glow → zenith; lower half: fade into underworld dark
      const y = pos.getY(i)
      const c = y >= 0
        ? skyMix(MathUtils.clamp(1 - y / R / 0.55, 0, 1))
        : skyMix(1, MathUtils.clamp(-y / R / 0.25, 0, 1))
      colors[i * 3] = c.r
      colors[i * 3 + 1] = c.g
      colors[i * 3 + 2] = c.b
    }
    g.setAttribute('color', new BufferAttribute(colors, 3))
    return g
  }, [])
  return (
    <mesh geometry={geo}>
      <meshBasicMaterial vertexColors side={BackSide} fog={false} toneMapped={false} />
    </mesh>
  )
}

/** Matte operations ground: dark apron + playfield slab + glowing boundary */
function Ground() {
  return (
    <group>
      <mesh rotation={[-Math.PI / 2, 0, 0]} receiveShadow>
        <planeGeometry args={[MAP_W + 2 * SKIRT, MAP_D + 2 * SKIRT]} />
        <meshStandardMaterial color="#070d17" roughness={1} />
      </mesh>
      <mesh rotation={[-Math.PI / 2, 0, 0]} position={[0, 3, 0]} receiveShadow>
        <planeGeometry args={[MAP_W, MAP_D]} />
        <meshStandardMaterial color="#0d1626" roughness={0.95} />
      </mesh>
      {/* map border: the sand-table edge, softly emissive so bloom frames it */}
      {([
        [0, MAP_D / 2 + SKIRT / 2, MAP_W + 2 * SKIRT, 10],
        [0, -(MAP_D / 2 + SKIRT / 2), MAP_W + 2 * SKIRT, 10],
        [MAP_W / 2 + SKIRT / 2, 0, 10, MAP_D + 2 * SKIRT],
        [-(MAP_W / 2 + SKIRT / 2), 0, 10, MAP_D + 2 * SKIRT],
      ] as const).map(([x, z, w, d], i) => (
        <mesh key={i} position={[x, 8, z]} castShadow>
          <boxGeometry args={[w, 6, d]} />
          <meshStandardMaterial color="#1f405e" emissive="#2d6ca4" emissiveIntensity={1.4} toneMapped={false} roughness={0.6} />
        </mesh>
      ))}
    </group>
  )
}

/** §7.3 ridges — seated cones with lit peak caps + procedural foothills */
function Mountains() {
  const hills = useMemo(() => ridgeDecor(TERRAIN), [])
  return (
    <group>
      {TERRAIN.map((t, i) => (
        <group key={`r${i}`}>
          <mesh position={[t.x, RIDGE_H / 2, t.z]} castShadow receiveShadow>
            <coneGeometry args={[t.r, RIDGE_H, 7]} />
            <meshStandardMaterial color="#16283f" flatShading roughness={1} />
          </mesh>
          {/* peak cap: same apex line, slightly above → two-tone ridge */}
          <mesh position={[t.x, RIDGE_H * 0.91, t.z]} castShadow>
            <coneGeometry args={[t.r * 0.58, RIDGE_H * 0.58, 7]} />
            <meshStandardMaterial color="#32536f" flatShading roughness={0.9} />
          </mesh>
        </group>
      ))}
      {hills.map((h, i) => (
        <mesh key={`h${i}`} position={[h.x, h.h / 2, h.z]} castShadow receiveShadow>
          <coneGeometry args={[h.r, h.h, 6]} />
          <meshStandardMaterial color="#122232" flatShading roughness={1} />
        </mesh>
      ))}
    </group>
  )
}

/** §7.3 clouds: the sim's disc zones as slow drifting puff clusters */
function CloudLayer() {
  const groups = useRef<(Group | null)[]>([])
  useFrame(({ clock }) => {
    const t = clock.getElapsedTime() * 0.6 // 0.6 u/s, a barely-visible crawl
    for (let i = 0; i < groups.current.length; i++) {
      const g = groups.current[i]
      const c = CLOUDS[i]
      if (g && c) {
        const d = drift(c, t)
        g.position.x = d.x
      }
    }
  })
  return (
    <>
      {CLOUDS.map((c, i) => (
        <group key={`c${i}`} ref={g => (groups.current[i] = g)} position={[c.x, 850, c.z]}>
          {[
            [0, 0, 0, 1],
            [c.r * 0.5, 10, c.r * 0.3, 0.7],
            [-c.r * 0.45, -6, -c.r * 0.25, 0.65],
            [-c.r * 0.2, 4, c.r * 0.5, 0.55],
          ].map(([dx, dy, dz, s], j) => (
            <mesh key={j} position={[dx, dy, dz]} scale={[s, s * 0.45, s]}>
              <icosahedronGeometry args={[c.r * 0.5, 1]} />
              <meshStandardMaterial color="#7c9cc0" flatShading roughness={1} transparent opacity={0.5} />
            </mesh>
          ))}
        </group>
      ))}
    </>
  )
}

/** §7.3 no-fly zones: boundary ring + faint danger fill */
function NoFly() {
  return (
    <group>
      {NO_FLY_ZONES.map((n, i) => (
        <group key={`n${i}`}>
          <mesh position={[n.x, 20, n.z]} rotation={[-Math.PI / 2, 0, 0]}>
            <ringGeometry args={[n.r - 14, n.r, 48]} />
            <meshBasicMaterial color="#ff4b3e" transparent opacity={0.85} toneMapped={false} />
          </mesh>
          <mesh position={[n.x, 14, n.z]} rotation={[-Math.PI / 2, 0, 0]}>
            <circleGeometry args={[n.r, 48]} />
            <meshBasicMaterial color="#ff4b3e" transparent opacity={0.05} depthWrite={false} />
          </mesh>
        </group>
      ))}
    </group>
  )
}

/** Full environment: atmosphere + ground + terrain dressing */
export function World() {
  return (
    <group>
      <SkyDome />
      <Ground />
      <Grid
        position={[0, 6, 0]}
        infiniteGrid
        cellSize={100}
        sectionSize={500}
        fadeDistance={11000}
        cellColor="#0e2032"
        sectionColor="#1b4468"
      />
      <Mountains />
      <CloudLayer />
      <NoFly />
    </group>
  )
}
