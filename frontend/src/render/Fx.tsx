import { useRef } from 'react'
import { useFrame } from '@react-three/fiber'
import type { Group, Mesh } from 'three'
import { burst, BURST_SECONDS, pulse } from './ambience'

// Cosmetic combat feedback (§4.1): the sim applies damage instantly — these
// sprites only replay it. Nothing here feeds back into sim state.

export interface ExplosionFx {
  key: number
  x: number
  z: number
  /** performance.now() at spawn */
  born: number
}

export const EXPLOSION_MS = BURST_SECONDS * 1000

function ExplosionSprite({ fx }: { fx: ExplosionFx }) {
  const flash = useRef<Mesh>(null)
  const ring = useRef<Mesh>(null)
  useFrame(() => {
    const b = burst((performance.now() - fx.born) / EXPLOSION_MS)
    if (flash.current) {
      const s = 25 + b.scale * 70
      flash.current.scale.set(s, s, s)
      const m = flash.current.material as { opacity: number }
      m.opacity = b.opacity
    }
    if (ring.current) {
      ring.current.scale.setScalar(Math.max(b.scale, 0.02) * 1)
      const m = ring.current.material as { opacity: number }
      m.opacity = b.opacity * 0.8
    }
  })
  return (
    <group position={[fx.x, 40, fx.z]}>
      {/* fireball: hot core the bloom pass turns into a glow */}
      <mesh ref={flash}>
        <icosahedronGeometry args={[1, 1]} />
        <meshBasicMaterial color="#ff9d4d" toneMapped={false} transparent opacity={0} depthWrite={false} />
      </mesh>
      {/* ground shockwave */}
      <mesh ref={ring} position={[0, -38, 0]} rotation={[-Math.PI / 2, 0, 0]}>
        <ringGeometry args={[40, 55, 32]} />
        <meshBasicMaterial color="#ffd0a0" toneMapped={false} transparent opacity={0} depthWrite={false} />
      </mesh>
    </group>
  )
}

/** Renders live explosions and GCs the finished ones back to the App state */
export function ExplosionsView({ explosions, onGc }: { explosions: ExplosionFx[]; onGc: (keys: number[]) => void }) {
  useFrame(() => {
    const now = performance.now()
    const expired = explosions.filter(e => now - e.born >= EXPLOSION_MS).map(e => e.key)
    if (expired.length > 0) onGc(expired)
  })
  return <>{explosions.map(e => <ExplosionSprite key={e.key} fx={e} />)}</>
}

/** Contested zone: ownership ring breathes while units fight inside it (§7.4) */
function LiveRing({ color, r }: { color: string; r: number }) {
  const ref = useRef<Group>(null)
  useFrame(({ clock }) => {
    const p = pulse(clock.getElapsedTime(), 1.2)
    if (ref.current) {
      ref.current.scale.setScalar(1 + p * 0.05)
      for (const child of ref.current.children) {
        const mat = (child as Mesh).material as { opacity: number }
        mat.opacity = 0.5 + p * 0.45
      }
    }
  })
  return (
    <group ref={ref}>
      <mesh position={[0, 8, 0]} rotation={[-Math.PI / 2, 0, 0]}>
        <ringGeometry args={[r - 14, r, 40]} />
        <meshBasicMaterial color={color} transparent opacity={0.8} toneMapped={false} depthWrite={false} />
      </mesh>
    </group>
  )
}

export { LiveRing }
