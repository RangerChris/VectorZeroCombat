import { useRef } from 'react'
import { useFrame } from '@react-three/fiber'
import { Vector3, type Mesh } from 'three'
import type { Vec2 } from '../combat'

// §4.1 cosmetic tracers: damage is instant in the sim — these are render-only
// streaks replaying each tick's real weapon fire along its from→to line.

const TRACER_SPEED = 1800 // world units/s (cosmetic)
const TRACER_LENGTH = 70
const X_AXIS = new Vector3(1, 0, 0)
const dirVec = new Vector3()

export interface TracerFx {
  key: number
  from: Vec2
  to: Vec2
  fromY: number
  toY: number
  owner: 0 | 1
  /** performance.now() at spawn */
  born: number
}

/** duration of one tracer flight, clamped so point-blank still reads */
function flightTime(from: Vec2, to: Vec2): number {
  const dx = to.x - from.x
  const dz = to.z - from.z
  return Math.min(Math.max(Math.sqrt(dx * dx + dz * dz) / TRACER_SPEED, 0.1), 0.5)
}

function TracerMesh({ fx }: { fx: TracerFx }) {
  const ref = useRef<Mesh>(null)
  useFrame(() => {
    const mesh = ref.current
    if (!mesh) return
    const age = (performance.now() - fx.born) / 1000
    const k = Math.min(age / flightTime(fx.from, fx.to), 1)
    const dx = fx.to.x - fx.from.x
    const dz = fx.to.z - fx.from.z
    const dy = fx.toY - fx.fromY
    mesh.position.set(fx.from.x + dx * k, fx.fromY + dy * k, fx.from.z + dz * k)
    dirVec.set(dx, dy, dz)
    if (dirVec.lengthSq() > 0) mesh.quaternion.setFromUnitVectors(X_AXIS, dirVec.normalize())
  })
  const color = fx.owner === 0 ? '#ffd166' : '#ff8c5a'
  return (
    <mesh ref={ref}>
      <boxGeometry args={[TRACER_LENGTH, 2.2, 2.2]} />
      <meshStandardMaterial color={color} emissive={color} emissiveIntensity={1.6} transparent opacity={0.9} />
    </mesh>
  )
}

/** Renders live tracers and GCs the finished ones back to the App state. */
export function TracersView({ tracers, onGc }: { tracers: TracerFx[]; onGc: (keys: number[]) => void }) {
  useFrame(() => {
    const now = performance.now()
    const expired = tracers.filter(t => now - t.born >= flightTime(t.from, t.to) * 1000).map(t => t.key)
    if (expired.length > 0) onGc(expired)
  })
  return <>{tracers.map(t => <TracerMesh key={t.key} fx={t} />)}</>
}
