import { useEffect, useMemo, useRef, useState, type RefObject } from 'react'
import { Canvas, useFrame, useThree } from '@react-three/fiber'
import { Grid, OrbitControls } from '@react-three/drei'
import { getAirframe, createMatch, step, isStructure, visibleStateFor } from './combat'
import { CLOUDS, DT, NO_FLY_ZONES, TERRAIN, ZONES } from './combat'
import { MOUSE, Vector3 } from 'three'
import type { AirframeKind } from './combat'
import type { Command, CommandKind, EntityKind, Formation, MatchState, PlayerId, Vec2, WreckView } from './combat'

// R3F layer: consumes simulation state only (§11.5) — every rule lives in
// src/combat. Wireframe/vector primitives only, no textures.

const ALT_SCALE = 2 // cruise altitude is cosmetic; exaggerated for readability
const SIDE_COLORS = ['#41c4ff', '#ff4b3e'] // §8.6-ish: blue = player, red = AI
const CLICK_RADIUS = 30 // px

interface UnitView {
  id: number
  owner: PlayerId
  kind: EntityKind
  x: number
  y: number
  z: number
  heading: number
  aliveCount: number
  formation?: Formation
  ghost: boolean // §5.6 GHOST: semi-transparent stale position, no interaction
}

interface BombView {
  x: number
  z: number
}

/** §7.2 zone ownership view (phase 2): ring/disc colored by owner + contested */
interface ZoneView {
  id: string
  x: number
  z: number
  r: number
  owner: PlayerId | null
  contested: boolean
}

interface Rect {
  x0: number
  y0: number
  x1: number
  y1: number
}

function cruiseAlt(kind: EntityKind): number {
  return isStructure(kind) ? 0 : getAirframe(kind as AirframeKind).cruiseAlt * ALT_SCALE
}

function zoneViews(state: MatchState): ZoneView[] {
  return state.zones.map(z => {
    const spec = ZONES.find(s => s.id === z.id)!
    return { id: z.id, x: spec.x, z: spec.z, r: spec.r, owner: z.owner, contested: z.contested }
  })
}



/** Runs the fixed 10 Hz sim step from inside the rAF loop (§11.5) */
function SimLoop({
  state,
  pendingRef,
  onView,
  onZones,
  onWrecks,
  onBombs,
}: {
  state: MatchState
  pendingRef: RefObject<Command[]>
  onView: (units: UnitView[]) => void
  onZones: (zones: ZoneView[]) => void
  onWrecks: (wrecks: WreckView[]) => void
  onBombs: (bombs: BombView[]) => void
}) {
  const acc = useRef(0)
  useFrame((_, delta) => {
    if (state.winner === null) {
      // clamp catch-up so a stalled tab doesn't fast-forward the battle
      acc.current = Math.min(acc.current + delta, 0.5)
      const commands = pendingRef.current
      pendingRef.current = []
      let drained = false
      const none: Command[] = []
      while (acc.current >= DT) {
        step(state, drained ? none : commands)
        drained = true
        acc.current -= DT
      }
    }
    const view = visibleStateFor(state, 0)
    onView(view.entities.map(v => ({
      id: v.id,
      owner: v.owner,
      kind: v.kind,
      x: v.pos.x,
      y: cruiseAlt(v.kind),
      z: v.pos.z,
      heading: v.heading,
      aliveCount: v.aliveCount ?? 0,
      formation: v.formation,
      ghost: v.visibility === 'GHOST',
    })))
    onWrecks(view.wrecks)
    onBombs(state.bombs.filter(b => b.visibleTo[0]).map(b => ({ x: b.pos.x, z: b.pos.z })))
    onZones(zoneViews(state))
  })
  return null
}

// --- visuals ---------------------------------------------------------------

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

function Body({ kind, color, aliveCount, formation, ghost = false }: { kind: EntityKind; color: string; aliveCount: number; formation?: Formation; ghost?: boolean }) {
  const material = <meshBasicMaterial color={color} wireframe transparent opacity={ghost ? 0.3 : 1} />
  switch (kind) {
    case 'drone':
      return (
        <group>
          {droneOffsets(formation ?? 'wedge', aliveCount).map(([behind, lateral], i) => (
            // offset local frame: forward = +X, so slots trail at negative X
            <mesh key={i} position={[behind, 0, lateral]}>
              <octahedronGeometry args={[i === 0 ? 28 : 16]} />
              {material}
            </mesh>
          ))}
        </group>
      )
    case 'fighterJet':
    case 'interceptor':
      return (
        <mesh rotation={[0, 0, -Math.PI / 2]}>
          <coneGeometry args={[kind === 'fighterJet' ? 24 : 19, kind === 'fighterJet' ? 90 : 110, 5]} />
          {material}
        </mesh>
      )
    case 'helicopter':
    case 'ewJammer':
      return (
        <mesh>
          <octahedronGeometry args={[kind === 'helicopter' ? 44 : 40]} />
          {material}
        </mesh>
      )
    case 'stealthBomber':
      return (
        <mesh scale={[1, 0.45, 1.5]}>
          <octahedronGeometry args={[60]} />
          {material}
        </mesh>
      )
    case 'awacs':
      return (
        <mesh>
          <octahedronGeometry args={[80]} />
          {material}
        </mesh>
      )
    case 'aaBattery':
      return (
        <mesh position={[0, 30, 0]}>
          <coneGeometry args={[30, 60, 5]} />
          {material}
        </mesh>
      )
    case 'airfield':
      return (
        <group>
          <mesh position={[0, 15, 0]} rotation={[-Math.PI / 2, 0, 0]}>
            <ringGeometry args={[180, 260, 6]} />
            {material}
          </mesh>
          <mesh position={[0, 40, 0]}>
            <octahedronGeometry args={[60]} />
            {material}
          </mesh>
        </group>
      )
    case 'radarStation':
      return (
        <group>
          <mesh position={[0, 70, 0]}>
            <coneGeometry args={[24, 140, 6]} />
            {material}
          </mesh>
          <mesh position={[0, 120, 0]} rotation={[-Math.PI / 2, 0, 0]}>
            <ringGeometry args={[40, 55, 6]} />
            {material}
          </mesh>
        </group>
      )
    case 'supplyDepot':
      return (
        <group>
          <mesh position={[0, 35, 0]}>
            <boxGeometry args={[80, 70, 80]} />
            {material}
          </mesh>
          <mesh position={[0, 90, 0]} rotation={[-Math.PI / 2, 0, 0]}>
            <ringGeometry args={[30, 45, 8]} />
            {material}
          </mesh>
        </group>
      )
  }
}

const RING_RADIUS: Record<EntityKind, number> = {
  drone: 70, fighterJet: 70, helicopter: 70, stealthBomber: 90,
  interceptor: 70, awacs: 100, ewJammer: 60, airfield: 300, aaBattery: 70,
  radarStation: 70, supplyDepot: 70,
}

/** §7.2/§7.4: ownership-colored rings; contested zones read yellow */
function zoneColor(z: ZoneView): string {
  if (z.contested) return '#e8d24b'
  return z.owner === 0 ? '#41c4ff' : z.owner === 1 ? '#ff4b3e' : '#5a6a7a'
}

function ZonesView({ zones }: { zones: ZoneView[] }) {
  return (
    <group>
      {zones.map(z => (
        <group key={z.id}>
          <mesh position={[z.x, 10, z.z]} rotation={[-Math.PI / 2, 0, 0]}>
            <ringGeometry args={[z.r - 14, z.r, 32]} />
            <meshBasicMaterial color={zoneColor(z)} wireframe />
          </mesh>
          <mesh position={[z.x, 4, z.z]} rotation={[-Math.PI / 2, 0, 0]}>
            <circleGeometry args={[z.r, 32]} />
            <meshBasicMaterial color={zoneColor(z)} wireframe transparent opacity={z.owner === null ? 0.06 : 0.16} />
          </mesh>
        </group>
      ))}
    </group>
  )
}

function UnitMarker({ unit, selected }: { unit: UnitView; selected: boolean }) {
  return (
    <group>
      <group position={[unit.x, unit.y, unit.z]} rotation={[0, -unit.heading, 0]}>
        <Body kind={unit.kind} color={unit.ghost ? '#6f8199' : SIDE_COLORS[unit.owner]} aliveCount={unit.aliveCount} formation={unit.formation} ghost={unit.ghost} />
      </group>
      {selected && (
        <mesh position={[unit.x, 2, unit.z]} rotation={[-Math.PI / 2, 0, 0]}>
          <ringGeometry args={[RING_RADIUS[unit.kind] - 8, RING_RADIUS[unit.kind], 24]} />
          <meshBasicMaterial color="#f4f8ff" wireframe />
        </mesh>
      )}
    </group>
  )
}

/** §5.6 wreck markers: dimmed, 60 s then gone (sim prunes by untilTick) */
function WrecksView({ wrecks }: { wrecks: WreckView[] }) {
  return (
    <group>
      {wrecks.map(w => (
        <mesh key={w.id} position={[w.pos.x, 20, w.pos.z]}>
          <boxGeometry args={[70, 40, 70]} />
          <meshBasicMaterial color={SIDE_COLORS[w.owner]} wireframe transparent opacity={0.25} />
        </mesh>
      ))}
    </group>
  )
}

function BombsView({ bombs }: { bombs: BombView[] }) {
  return (
    <group>
      {bombs.map((b, i) => (
        <mesh key={i} position={[b.x, 500, b.z]}>
          <octahedronGeometry args={[18]} />
          <meshBasicMaterial color="#ffd166" wireframe />
        </mesh>
      ))}
    </group>
  )
}

function MapDecor() {
  return (
    <group>
      {TERRAIN.map((t, i) => (
        <mesh key={`t${i}`} position={[t.x, 400, t.z]}>
          <coneGeometry args={[t.r, 800, 7]} />
          <meshBasicMaterial color="#24405c" wireframe />
        </mesh>
      ))}
      {CLOUDS.map((c, i) => (
        <mesh key={`c${i}`} position={[c.x, 700, c.z]} rotation={[-Math.PI / 2, 0, 0]}>
          <circleGeometry args={[c.r, 24]} />
          <meshBasicMaterial color="#9fc7e8" wireframe transparent opacity={0.35} />
        </mesh>
      ))}
      {NO_FLY_ZONES.map((n, i) => (
        <mesh key={`n${i}`} position={[n.x, 30, n.z]} rotation={[-Math.PI / 2, 0, 0]}>
          <ringGeometry args={[n.r - 12, n.r, 32]} />
          <meshBasicMaterial color="#ff4b3e" wireframe />
        </mesh>
      ))}
    </group>
  )
}

function Controls() {
  const controls = useThree(s => s.controls) as unknown as
    | { mouseButtons?: { LEFT: MOUSE | null; MIDDLE: MOUSE; RIGHT: MOUSE } }
    | null
  useEffect(() => {
    if (controls) {
      // LEFT = null disables orbit on the button reserved for select/marquee;
      // the controls instance is intentionally mutated (r3f imperative API)
      // oxlint-disable-next-line react/immutability
      controls.mouseButtons = { LEFT: null, MIDDLE: MOUSE.PAN, RIGHT: MOUSE.ROTATE }
    }
  }, [controls])
  return <OrbitControls makeDefault enableDamping dampingFactor={0.2} />
}

// --- input ----------------------------------------------------------------

/** Screen-space selection + right-click orders (§8 interaction model, phase 1) */
function Interaction({
  units,
  onSelect,
  onOrder,
  onMarquee,
}: {
  units: UnitView[]
  onSelect: (ids: number[]) => void
  onOrder: (kind: CommandKind, payload: { point?: Vec2; targetId?: number }) => void
  onMarquee: (rect: Rect | null) => void
}) {
  const { camera, gl } = useThree()
  const data = useRef({ units, onSelect, onOrder, onMarquee })
  useEffect(() => {
    data.current = { units, onSelect, onOrder, onMarquee }
  })

  useEffect(() => {
    const el = gl.domElement
    let drag: { x: number; y: number; button: number; moved: boolean } | null = null

    const screenPos = (u: UnitView): [number, number] => {
      const v = new Vector3(u.x, u.y, u.z).project(camera)
      return [((v.x + 1) / 2) * el.clientWidth, ((1 - v.y) / 2) * el.clientHeight]
    }
    const nearestUnit = (px: number, py: number, owner?: PlayerId): number | null => {
      let bestId: number | null = null
      let bestD = CLICK_RADIUS
      for (const u of data.current.units) {
        if (owner !== undefined && u.owner !== owner) continue
        const [sx, sy] = screenPos(u)
        const d = Math.hypot(sx - px, sy - py)
        if (d < bestD) {
          bestId = u.id
          bestD = d
        }
      }
      return bestId
    }
    const groundPoint = (px: number, py: number): Vec2 => {
      const v = new Vector3((px / el.clientWidth) * 2 - 1, -(py / el.clientHeight) * 2 + 1, 0.5).unproject(camera)
      const dir = v.sub(camera.position).normalize()
      const t = -camera.position.y / dir.y
      return { x: camera.position.x + dir.x * t, z: camera.position.z + dir.z * t }
    }

    const down = (e: PointerEvent) => {
      drag = { x: e.offsetX, y: e.offsetY, button: e.button, moved: false }
    }
    const move = (e: PointerEvent) => {
      if (!drag) return
      const dx = e.offsetX - drag.x
      const dy = e.offsetY - drag.y
      if (dx * dx + dy * dy > 36) drag.moved = true
      if (drag.button === 0 && drag.moved) {
        data.current.onMarquee({
          x0: Math.min(drag.x, e.offsetX),
          y0: Math.min(drag.y, e.offsetY),
          x1: Math.max(drag.x, e.offsetX),
          y1: Math.max(drag.y, e.offsetY),
        })
      }
    }
    const up = (e: PointerEvent) => {
      if (!drag) return
      const was = drag
      drag = null
      data.current.onMarquee(null)
      if (was.button === 0) {
        if (was.moved) {
          const x0 = Math.min(was.x, e.offsetX)
          const y0 = Math.min(was.y, e.offsetY)
          const x1 = Math.max(was.x, e.offsetX)
          const y1 = Math.max(was.y, e.offsetY)
          const ids = data.current.units
            .filter(u => {
              const [sx, sy] = screenPos(u)
              return sx >= x0 && sx <= x1 && sy >= y0 && sy <= y1
            })
            .map(u => u.id)
          data.current.onSelect(ids)
        } else {
          const hit = nearestUnit(e.offsetX, e.offsetY)
          data.current.onSelect(hit ? [hit] : [])
        }
      } else if (was.button === 2 && !was.moved) {
        const target = nearestUnit(e.offsetX, e.offsetY, 1)
        if (target !== null) data.current.onOrder('attack', { targetId: target })
        else data.current.onOrder('attackMove', { point: groundPoint(e.offsetX, e.offsetY) })
      }
    }
    const menu = (e: MouseEvent) => e.preventDefault()
    const leave = () => {
      // leaving mid-drag just cancels the gesture; no click/selection
      drag = null
      data.current.onMarquee(null)
    }

    el.addEventListener('pointerdown', down)
    el.addEventListener('pointermove', move)
    el.addEventListener('pointerup', up)
    el.addEventListener('pointerleave', leave)
    el.addEventListener('contextmenu', menu)
    return () => {
      el.removeEventListener('pointerdown', down)
      el.removeEventListener('pointermove', move)
      el.removeEventListener('pointerup', up)
      el.removeEventListener('pointerleave', leave)
      el.removeEventListener('contextmenu', menu)
    }
  }, [camera, gl])
  return null
}

// --- app ------------------------------------------------------------------

export default function App() {
  const [state] = useState(() => createMatch([1337, 24, 60, 5]))
  const pendingRef = useRef<Command[]>([])
  const [units, setUnits] = useState<UnitView[]>([])
  const [wrecks, setWrecks] = useState<WreckView[]>([])
  const [bombs, setBombs] = useState<BombView[]>([])
  const [zones, setZones] = useState<ZoneView[]>([])
  const [selected, setSelected] = useState<number[]>([])
  const [marquee, setMarquee] = useState<Rect | null>(null)
  const selectedSet = useMemo(() => new Set(selected), [selected])

  const handleOrder = (kind: CommandKind, payload: { point?: Vec2; targetId?: number }) => {
    const own = units.filter(u => selectedSet.has(u.id) && u.owner === 0 && !u.ghost).map(u => u.id)
    if (own.length === 0) return
    pendingRef.current.push({ playerId: 0, kind, unitIds: own, ...payload })
  }

  const winner = state.winner

  return (
    <div style={{ position: 'relative', width: '100vw', height: '100vh' }}>
      <Canvas camera={{ position: [0, 2600, 3200], fov: 50, near: 1, far: 60000 }}>
        <color attach="background" args={['#060a12']} />
        <SimLoop state={state} pendingRef={pendingRef} onView={setUnits} onZones={setZones} onWrecks={setWrecks} onBombs={setBombs} />
        <Grid
          infiniteGrid
          cellSize={100}
          sectionSize={500}
          fadeDistance={9000}
          cellColor="#132a40"
          sectionColor="#2d6ca4"
        />
        <MapDecor />
        <ZonesView zones={zones} />
        <WrecksView wrecks={wrecks} />
        <BombsView bombs={bombs} />
        {units.map(u => (
          <UnitMarker key={u.id} unit={u} selected={selectedSet.has(u.id)} />
        ))}
        <Interaction units={units.filter(u => !u.ghost)} onSelect={setSelected} onOrder={handleOrder} onMarquee={setMarquee} />
        <Controls />
      </Canvas>
      {marquee && (
        <div
          style={{
            position: 'fixed',
            left: marquee.x0,
            top: marquee.y0,
            width: marquee.x1 - marquee.x0,
            height: marquee.y1 - marquee.y0,
            border: '1px solid #41c4ff',
            background: 'rgba(65,196,255,0.08)',
            pointerEvents: 'none',
          }}
        />
      )}
      {winner !== null && (
        <div
          style={{
            position: 'fixed',
            top: 20,
            left: '50%',
            transform: 'translateX(-50%)',
            color: '#f4f8ff',
            fontFamily: 'monospace',
            fontSize: 22,
          }}
        >
          {winner === 'draw' ? 'DRAW' : winner === 0 ? 'VICTORY' : 'DEFEAT'}
        </div>
      )}
    </div>
  )
}
