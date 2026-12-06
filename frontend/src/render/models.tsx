import { useRef, type ReactNode } from 'react'
import { useFrame } from '@react-three/fiber'
import type { Group, Mesh } from 'three'
import type { EntityKind, Formation } from '../combat'

/** Re-flag meshes for shadows so models stay declarative (one traversal) */
function flagShadows(g: Group | null, enabled = true): void {
  g?.traverse(o => {
    if ((o as Mesh).isMesh) {
      o.castShadow = enabled
      o.receiveShadow = enabled
    }
  })
}

// Low-poly solid render models (art direction, design.md §1): every kind is
// procedurally built from stock geometry so it reads as what it represents.
// No textures, no imported assets. Models are built nose-forward = +X, which
// matches the sim's heading convention in App.tsx (group rotation [0, -heading, 0]).

function Skin({ color, ghost = false, opacity = 1 }: { color: string; ghost?: boolean; opacity?: number }) {
  const o = ghost ? 0.35 : opacity
  return (
    // ghost: gray semi-transparent solid silhouette (§5.6)
    <meshStandardMaterial
      color={ghost ? '#6f8199' : color}
      flatShading
      roughness={0.55}
      metalness={0.25}
      transparent={o < 1}
      opacity={o}
    />
  )
}

/** Hot engine/exhaust nub — toneMapped=false so bloom picks it up (design §1: no textures, just light) */
export function EngineGlow({ color }: { color: string }) {
  return <meshBasicMaterial color={color} toneMapped={false} />
}

/** Cosmetic-only spin around Y (rotors, radar dishes) — never sim state */
function YSpin({ speed, children }: { speed: number; children: ReactNode }) {
  const ref = useRef<Group>(null)
  useFrame((_, dt) => {
    if (ref.current) ref.current.rotation.y += dt * speed
  })
  return <group ref={ref}>{children}</group>
}

const ARM_ENDS: readonly (readonly [number, number])[] = [
  [16, 11],
  [-16, 11],
  [10, -13],
  [-10, -13],
]

/** Small quad-rotor drone; `s` upsizes the squadron leader slot */
function DroneMesh({ color, ghost, s = 1 }: { color: string; ghost?: boolean; s?: number }) {
  return (
    <group scale={s}>
      <mesh rotation={[0, 0, -Math.PI / 2]}>
        <coneGeometry args={[9, 34, 4]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {ARM_ENDS.map(([x, z], i) => (
        <group key={i}>
          <mesh position={[x / 2, 1, z / 2]} rotation={[0, Math.atan2(z, x), 0]}>
            <boxGeometry args={[Math.sqrt(x * x + z * z) + 8, 2.5, 2.5]} />
            <Skin color={color} ghost={ghost} />
          </mesh>
          <mesh position={[x, 3, z]}>
            <cylinderGeometry args={[9, 9, 2, 8]} />
            <Skin color="#2a3644" ghost={ghost} />
          </mesh>
        </group>
      ))}
    </group>
  )
}

/** Shared jet fuselage: cylinder body along X + nose cone; `glow` adds a hot
 * exhaust nub at the tail (-X) that reads as a running engine under bloom */
function Fuselage({ color, ghost, r = 6, len = 80, glow = true }: { color: string; ghost?: boolean; r?: number; len?: number; glow?: boolean }) {
  return (
    <group>
      <mesh rotation={[0, 0, Math.PI / 2]}>
        <cylinderGeometry args={[r, r * 1.15, len, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <mesh position={[len / 2 + r, 0, 0]} rotation={[0, 0, -Math.PI / 2]}>
        <coneGeometry args={[r, r * 2.4, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {glow && (
        <mesh position={[-(len / 2) - 1.5, 0, 0]}>
          <sphereGeometry args={[r * 0.42, 8, 8]} />
          <EngineGlow color="#8fd4ff" />
        </mesh>
      )}
    </group>
  )
}

function TailFin({ color, ghost, twin = false, len = 80 }: { color: string; ghost?: boolean; twin?: boolean; len?: number }) {
  const zs = twin ? [-6, 6] : [0]
  return (
    <group>
      <mesh position={[len / 2 - 4, 0, 0]} rotation={[0, 0, Math.PI / 2]}>
        <cylinderGeometry args={[3.5, 1.2, 14, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {zs.map(z => (
        <mesh key={z} position={[len / 2 - 12, 8, z]}>
          <boxGeometry args={[14, 16, 2]} />
          <Skin color={color} ghost={ghost} />
        </mesh>
      ))}
    </group>
  )
}

function JetMesh({ color, ghost, kind }: { color: string; ghost?: boolean; kind: Extract<EntityKind, 'fighterJet' | 'interceptor'> }) {
  const fighter = kind === 'fighterJet'
  const len = fighter ? 80 : 100
  return (
    <group>
      <Fuselage color={color} ghost={ghost} len={len} r={fighter ? 6 : 5.5} />
      {/* delta wings swept back */}
      {[-1, 1].map(side => (
        <mesh key={side} position={[2, 0, side * 11]} rotation={[0, side === 1 ? -0.35 : 0.35, 0]}>
          <boxGeometry args={[24, 1.8, 24]} />
          <Skin color={color} ghost={ghost} />
        </mesh>
      ))}
      <TailFin color={color} ghost={ghost} twin={!fighter} len={len} />
    </group>
  )
}

function HelicopterMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  const rotor = useRef<Mesh>(null)
  useFrame((_, dt) => {
    if (rotor.current && !ghost) rotor.current.rotation.y += dt * 16
  })
  return (
    <group>
      <Fuselage color={color} ghost={ghost} r={8} len={44} />
      {/* cockpit glass */}
      <mesh position={[28, 1, 0]}>
        <boxGeometry args={[8, 7, 9]} />
        <Skin color="#1d2b3a" ghost={ghost} opacity={ghost ? 1 : 0.9} />
      </mesh>
      {/* tail boom + fin */}
      <mesh position={[-34, 2, 0]}>
        <boxGeometry args={[26, 3.5, 3.5]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <mesh position={[-44, 9, 0]}>
        <boxGeometry args={[10, 13, 2]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* main rotor: mast + blur disc + two thin spinning blades */}
      <mesh position={[0, 12, 0]}>
        <cylinderGeometry args={[1.5, 1.5, 6, 6]} />
        <Skin color="#2a3644" ghost={ghost} />
      </mesh>
      {/* translucent disc = motion-blurred rotor sweep (§1: light, not texture) */}
      <mesh position={[0, 15.2, 0]}>
        <cylinderGeometry args={[29, 29, 0.8, 24]} />
        <meshStandardMaterial color="#5b7391" transparent opacity={ghost ? 0.12 : 0.22} roughness={1} />
      </mesh>
      <mesh ref={rotor} position={[0, 15.8, 0]}>
        <boxGeometry args={[58, 0.6, 4]} />
        <Skin color="#2a3644" ghost={ghost} />
      </mesh>
      {/* tail rotor glow: running engine */}
      <mesh position={[-46, 2, 0]}>
        <sphereGeometry args={[2.4, 8, 8]} />
        <EngineGlow color="#8fd4ff" />
      </mesh>
    </group>
  )
}

/** Flying-wing: flat tetrahedral cone + canopy hump */
function StealthBomberMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  return (
    <group>
      <mesh rotation={[0, 0, -Math.PI / 2]} scale={[0.3, 1, 1.7]}>
        <coneGeometry args={[62, 124, 3]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <mesh position={[-8, 7, 0]} scale={[1, 0.5, 1.2]}>
        <octahedronGeometry args={[12]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
    </group>
  )
}

function AwacsMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  return (
    <group>
      <Fuselage color={color} ghost={ghost} r={11} len={110} />
      <TailFin color={color} ghost={ghost} twin len={110} />
      {/* wings */}
      <mesh position={[-6, 0, 0]}>
        <boxGeometry args={[26, 1.8, 64]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* rotating radome on two struts */}
      {[-1, 1].map(side => (
        <mesh key={side} position={[0, 18, side * 5]}>
          <cylinderGeometry args={[1.2, 1.2, 10, 6]} />
          <Skin color="#2a3644" ghost={ghost} />
        </mesh>
      ))}
      <YSpin speed={0.6}>
        <mesh position={[0, 23, 0]} rotation={[0, 0, 0]}>
          <cylinderGeometry args={[30, 26, 7, 12]} />
          <Skin color={color} ghost={ghost} />
        </mesh>
      </YSpin>
    </group>
  )
}

/** EW jammer: upsized drone + antenna array (accent color marks the kit) */
function EwJammerMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  const accent = ghost ? color : '#f0b429'
  return (
    <group>
      <DroneMesh color={color} ghost={ghost} s={1.5} />
      <mesh position={[0, 14, 0]}>
        <cylinderGeometry args={[1, 1, 16, 5]} />
        <Skin color={accent} ghost={ghost} />
      </mesh>
      <mesh position={[6, 17, 0]} rotation={[0, 0, -Math.PI / 4]}>
        <cylinderGeometry args={[6, 6, 1.5, 6]} />
        <Skin color={accent} ghost={ghost} />
      </mesh>
    </group>
  )
}

function AaBatteryMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  return (
    <group>
      <mesh position={[0, 4, 0]}>
        <cylinderGeometry args={[24, 28, 8, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* tilted missile launcher */}
      <mesh position={[4, 16, 0]} rotation={[0, 0, -0.45]}>
        <boxGeometry args={[38, 9, 13]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* spinning radar dish on a side mast */}
      <mesh position={[-14, 12, 8]}>
        <cylinderGeometry args={[1.2, 1.2, 12, 6]} />
        <Skin color="#2a3644" ghost={ghost} />
      </mesh>
      <YSpin speed={1.2}>
        <mesh position={[-14, 19, 8]} rotation={[0, 0, Math.PI / 3]}>
          <cylinderGeometry args={[13, 13, 1.5, 10]} />
          <Skin color="#c9d6e4" ghost={ghost} />
        </mesh>
      </YSpin>
    </group>
  )
}

function RadarStationMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  return (
    <group>
      <mesh position={[0, 5, 0]}>
        <cylinderGeometry args={[26, 32, 10, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <mesh position={[0, 45, 0]}>
        <boxGeometry args={[7, 80, 7]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <YSpin speed={1}>
        <mesh position={[0, 90, 0]} rotation={[Math.PI / 3.5, 0, 0]}>
          <cylinderGeometry args={[42, 42, 2.5, 12]} />
          <Skin color="#c9d6e4" ghost={ghost} />
        </mesh>
      </YSpin>
    </group>
  )
}

function SupplyDepotMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  const accent = ghost ? color : '#c98c3a'
  return (
    <group>
      <mesh position={[0, 22, 0]}>
        <boxGeometry args={[95, 44, 70]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* 4-seg cone = pyramid roof */}
      <mesh position={[0, 56, 0]} rotation={[0, Math.PI / 4, 0]} scale={[1.5, 1, 1.1]}>
        <coneGeometry args={[34, 26, 4]} />
        <Skin color={accent} ghost={ghost} />
      </mesh>
      {/* fuel tanks */}
      {[-1, 1].map(side => (
        <mesh key={side} position={[0, 12, side * 52]} rotation={[0, 0, Math.PI / 2]}>
          <cylinderGeometry args={[11, 11, 34, 10]} />
          <Skin color={accent} ghost={ghost} />
        </mesh>
      ))}
    </group>
  )
}

function AirfieldMesh({ color, ghost }: { color: string; ghost?: boolean }) {
  return (
    <group>
      {/* tarmac (neutral) + team-colored runway strip + markings */}
      <mesh position={[0, 3, 0]}>
        <boxGeometry args={[720, 6, 140]} />
        <Skin color="#2c3a4f" ghost={ghost} />
      </mesh>
      <mesh position={[0, 6.5, 0]}>
        <boxGeometry args={[560, 1.5, 52]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      {/* control tower */}
      <mesh position={[300, 30, -60]}>
        <cylinderGeometry args={[9, 12, 56, 8]} />
        <Skin color={color} ghost={ghost} />
      </mesh>
      <mesh position={[300, 64, -60]}>
        <boxGeometry args={[26, 14, 26]} />
        <Skin color={color} ghost={ghost} opacity={0.9} />
      </mesh>
      {/* two hangars (lying half-round sheds) */}
      {[-1, 1].map(side => (
        <mesh key={side} position={[-180, 22, side * 110]} rotation={[0, 0, Math.PI / 2]} scale={[1, 1, 0.55]}>
          <cylinderGeometry args={[24, 24, 90, 10, 1, false, 0, Math.PI]} />
          <Skin color={color} ghost={ghost} />
        </mesh>
      ))}
    </group>
  )
}

const SPACING = 45 // §8.4 formation spacing

/** §8.4 drone-slot geometry per formation: local frame, forward = +X, so slots
 * trail at negative X. Slot 0 is the leader; dead slots render as gaps. */
function droneOffsets(formation: Formation, aliveCount: number): readonly (readonly [number, number])[] {
  const seats: [number, number][] = []
  if (formation === 'ball') {
    // clumped disc around the leader (§8.4: defensive AA bait)
    for (let i = 1; i < 12; i++) {
      const ring = i <= 5 ? 30 : 60
      const step = i <= 5 ? 5 : 6
      const angle = ((i - (i <= 5 ? 1 : 6)) / step) * 2 * Math.PI
      seats.push([-Math.cos(angle) * ring, Math.sin(angle) * ring])
    }
  } else if (formation === 'line') {
    // 4 columns × 3 rows abreast
    for (let x = SPACING; seats.length < 11; x += SPACING) {
      for (const z of [-SPACING, 0, SPACING]) {
        if (seats.length < 11) seats.push([-x, z])
      }
    }
  } else if (formation === 'echelon') {
    // stair-step single diagonal
    for (let i = 1; i < 12; i++) seats.push([-SPACING * i, SPACING * i])
  } else {
    // wedge: V of 5-4-3 behind the leader
    for (const z of [-90, -45, 45, 90]) seats.push([-SPACING, z])
    for (const z of [-67.5, -22.5, 22.5, 67.5]) seats.push([-2 * SPACING, z])
    for (const z of [-45, 0, 45]) seats.push([-3 * SPACING, z])
  }
  return [[0, 0] as const, ...seats].slice(0, Math.max(0, aliveCount))
}

export interface UnitBodyProps {
  kind: EntityKind
  color: string
  aliveCount: number
  formation?: Formation
  ghost?: boolean
}

/** Full-own solid body per entity kind (replaces the phase-1 wireframe Body).
 * Shadow flags are stamped by one traversal; ghosts never cast (they're not real). */
export function UnitBody({ kind, color, aliveCount, formation, ghost = false }: UnitBodyProps) {
  return (
    <group ref={g => flagShadows(g, !ghost)}>
      {(() => {
        switch (kind) {
          case 'drone':
            return (
              <group>
                {droneOffsets(formation ?? 'wedge', aliveCount).map(([behind, lateral], i) => (
                  <group key={i} position={[behind, 0, lateral]}>
                    <DroneMesh color={color} ghost={ghost} s={i === 0 ? 1.4 : 1} />
                  </group>
                ))}
              </group>
            )
          case 'fighterJet':
          case 'interceptor':
            return <JetMesh color={color} ghost={ghost} kind={kind} />
          case 'helicopter':
            return <HelicopterMesh color={color} ghost={ghost} />
          case 'stealthBomber':
            return <StealthBomberMesh color={color} ghost={ghost} />
          case 'awacs':
            return <AwacsMesh color={color} ghost={ghost} />
          case 'ewJammer':
            return <EwJammerMesh color={color} ghost={ghost} />
          case 'aaBattery':
            return <AaBatteryMesh color={color} ghost={ghost} />
          case 'radarStation':
            return <RadarStationMesh color={color} ghost={ghost} />
          case 'supplyDepot':
            return <SupplyDepotMesh color={color} ghost={ghost} />
          case 'airfield':
            return <AirfieldMesh color={color} ghost={ghost} />
        }
      })()}
    </group>
  )
}

export function Lights() {
  return (
    <>
      {/* twilight tactical: warm low sun + cool sky fill + faint bounce */}
      <hemisphereLight args={['#2c567f', '#0d1114', 0.5]} />
      <directionalLight
        position={[2400, 2400, 1000]}
        intensity={2.0}
        color="#ffce95"
        castShadow
        shadow-mapSize={[2048, 2048]}
        shadow-camera-left={-3600}
        shadow-camera-right={3600}
        shadow-camera-top={2800}
        shadow-camera-bottom={-2800}
        shadow-camera-near={200}
        shadow-camera-far={12000}
        shadow-bias={-0.0004}
      />
      <directionalLight position={[-1800, 1500, -2400]} intensity={0.45} color="#5b8dd6" />
      <ambientLight intensity={0.1} />
    </>
  )
}
