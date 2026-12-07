# Vector Zero Combat — Game Design Document

Version 1.0 — proof of concept. All settled decisions from the user interview are treated as binding.
Lines marked with a `decided by game-designer` blockquote are my balance/shape calls, free to revise.

Everything in this document is meant to be implementable as pure, render-agnostic, deterministic
TypeScript under `frontend/src/combat/`. Rendering (R3F) only consumes state.

---

## 1. Executive summary

**Vector Zero Combat** is a browser-based, real-time strategic air-combat game. The player commands a
small air force against an AI opponent on a flat, bounded map split by a contested midfield. You build
airframes at your airfield, spend income (base trickle + captured zones) to grow your force, and push to
destroy the enemy airfield. Detection is the core verb of the game: a stealth bomber is only real if
someone can see it; an EW jammer only matters if AA is watching; an AWACS is worth its price because it
lets your interceptors find things.

- **Real-time**, deterministic fixed-step sim at 10 Hz, rendered ~60 fps, pause + 1x/2x/4x speed.
- **Look** *(amended 2026-12-07, supersedes the original low-poly rule)*: photoreal-ish military
  sim over a real ocean/terrain/sky — imported free or CC0 assets (textures, meshes, HDRI) plus
  procedural environment geometry; units stay per-kind recognizable and team-tinted so silhouettes
  keep carrying the fog-of-war read. Every imported pack's source + license lives in `docs/assets.md`.
- **One battle, ~10–15 minutes.** Win by destroying the enemy airfield; annihilation is the fallback.
- **7 controllable airframe types + 4 static structure types**, one damage matrix, fog-of-war.
- **Player vs AI** with utility-scored strategic AI at 3 difficulty levels (behavioral differences, no
  resource cheats).
- Full sim runs in the browser as pure deterministic TypeScript; the .NET backend persists snapshots
  and results only.

The design is deliberately the *simplest version that is still a game*: no projectiles (instant damage
application), 2D movement with a cosmetic/LOS altitude lane, and one data table doing all the
damage-model work.

---

## 2. Unit roster & stats table

All distances are **world units** (1 unit = 1 m on the map convention in §7). Speeds are **units per
sim-second** (real-time seconds at 1x). Costs are **credits**. HP are abstract hit points.

### 2.1 Controllable airframes

| id (code) | Type | Cost | Build s | HP | Speed | Turn °/s | Cruise alt | Weapon DPS | Weap. range | Sight | Radar |
|---|---|---|---|---|---|---|---|---|---|---|---|
| `drone` | Drone swarm squadron (12 drones) | 140 | 24 | 20 /drone | 55 | 240 | 250 | 5 /drone | 300 | 350 | 0 |
| `fighterJet` | Fighter jet | 260 | 30 | 130 | 110 | 90 | 450 | 30 | 450 | 600 | 900 |
| `helicopter` | Helicopter | 220 | 26 | 110 | 45 | 120 | 120 | 20 | 400 | 500 | 0 |
| `stealthBomber` | Stealth bomber | 520 | 60 | 90 | 80 | 45 | 500 | 6 (tail gun) | 250 | 600 | 0 |
| `interceptor` | Interceptor | 320 | 34 | 120 | 115 | 90 | 550 | 22 | 950 | 600 | 1000 |
| `awacs` | AWACS early-warning plane | 380 | 48 | 160 | 70 | 45 | 900 | 0 (unarmed) | — | 800 | 2600 |
| `ewJammer` | EW jammer drone | 300 | 32 | 60 | 50 | 240 | 250 | 0 (unarmed) | — | 400 | 600 |

Weapon DPS is the attacker's base damage-per-second against the matrix's baseline column ( fighters),
scaled per target class by the matrix in §3. The stealth bomber also gets one bombing run weapon (§4.5).

> decided by game-designer: DPS values are tuned so the counterplay triangle closes in seconds, not
> minutes: a fighter kills a 12-drone squadron in ~5 s if it can sit on it, an interceptor kills a
> helicopter in ~2.5 s, a stealth bomber kills an AA battery with one bomb. With 10–15 min matches,
> engagements must resolve in single-digit seconds so the *decisions* (where to send things, when to
> commit) dominate the play time, not micro.
>
> decided by game-designer: the drone squadron is priced and timed as ONE unit (140 credits / 24 s for
> 12 drones) — mass is the point. Per-drone reinforcement at the airfield is 12 credits / 1.5 s.

### 2.2 Static structures

| id | Type | Cost | Build s | HP | Radar | Sight | Notes |
|---|---|---|---|---|---|---|---|
| `airfield` | Airfield (pre-built, 1 per player) | — | — | 1800 | 700 | 700 | Primary win objective; spawn + build queue + dock/repair-free pad |
| `aaBattery` | AA battery | 320 | 25 | 260 | 800 | 500 | Max **2 standing per base, counting the pre-built starter** (RULING, QA phase 3); fires only at non-docked airframes |
| `radarStation` | Radar station | 280 | 20 | 150 | 2400 | 700 | Max 1; rebuildable after destruction |
| `supplyDepot` | Supply depot | 240 | 20 | 200 | 0 | 0 | Max 1; airfield build queue speed × 1.25 (i.e., × 0.8 time) while it stands |

> decided by game-designer: structures. Each base starts with **airfield + 1 AA battery**; the radar
> station and supply depot must be built. AA cap, unambiguous (RULING, QA phase 3): the build gate is
> `aliveAABatteries(owner) >= 2` — total **standing** batteries, counting the starter, never more than
> 2. With the starter alive only ONE more can be built; if the starter is destroyed the player may
> rebuild up to 2 total standing. (The earlier "max 2 built excl. starter" reading permitted 3 standing
> once the starter died — not intended; a max of 3 standing AA per base is too static for a 12-minute
> match.) This creates an early build decision (radar for awareness
> first, or AA #2 / depot for tempo) without adding income modifiers — per the settled decision,
> structures never produce income.
>
> decided by game-designer: include the supply depot with a single, simple modifier (+25% build speed).
> It gives a second reason to strike an enemy base besides the airfield, for near-zero sim complexity
> (one multiplier on the queue timer).

### 2.3 Compatibility note on the existing `airframes.ts` contract

The existing catalogue (`frontend/src/combat/airframes.ts`) and its test
(`frontend/src/combat/airframes.test.ts`) define `AirframeKind` with 4 kinds and
`{ kind, maxSpeed, acceleration, attack, defense, cost }`. The roster grows to 7 kinds and to the stat
set above. The contract is **preserved and extended**: `AIRFRAME_STATS`, `getAirframe`, `AirframeKind`
stay the public names; the existing four kinds keep their names (`maxSpeed` maps to the Speed column,
`cost` to Cost); `attack`/`defense`/`acceleration` become derived or retired with a note — the two
existing tests must keep passing after the catalogue extension (add kinds, add fields; the two
contracted assertions — "stats exist for every kind", "getAirframe returns matching entry" — remain
true). No test contract is broken; the test file is extended, which is an additive change and is called
out explicitly here as the reason it is allowed.

---

## 3. Effectiveness matrix

One table drives all damage. Attacker rows × target-class columns are **damage multipliers** on the
attacker's base DPS (`dps × mult`), except the stealth bomber's row, which multiplies its **bomb** damage.

Target classes: `LIGHT` (drones in squadrons, EW jammer), `FIGHTER`, `HELI`, `STEALTH` (stealth bomber),
`ITC` (interceptor), `SUPPORT` (AWACS), `STRUCT` (all structures, incl. AA batteries, radar, depot, airfield).

| Attacker | base | LIGHT | FIGHTER | HELI | STEALTH | ITC | SUPPORT | STRUCT |
|---|---|---|---|---|---|---|---|---|
| `fighterJet` | 30 | 1.6 | 1.0 | 1.5 | 0.8 | 1.1 | 1.6 | 0.6 |
| `drone` (per drone) | 5 | 0.8 | 0.55 | 1.2 | 1.1 | 0.5 | 0.9 | 1.4 |
| `helicopter` | 20 | 1.3 | 0.55 | 1.0 | 0.9 | 0.8 | 1.0 | 1.5 |
| `interceptor` | 22 | 1.4 | 0.5 | 2.2 | 2.0 | 0.9 | 2.4 | 0.35 |
| `stealthBomber` bomb | 380 / pass | 1.2 | 0.7 | 0.9 | n/a | 0.8 | 1.6 | 2.0 |
| `stealthBomber` tail gun | 6 | 1.0 | 0.4 | 0.5 | 0.4 | 0.4 | 0.4 | 0.2 |
| `aaBattery` | 34 | 1.9 | 1.0 | 1.9 | 1.3 | 1.0 | 1.6 | — (no air targets' worth: uses rows above vs classes; AA never shoots structures) |

AWACS and EW jammer have no attack row: they cannot deal damage at all.

### Rationale per row (the counterplay triangle)

- **Fighter** — the general-purpose shredder: strong against LIGHT (1.6: one fighter does 48 dps = a
  drone dying every ~0.4 s) and HELI (1.5), roughly even with other fighters and interceptors (1.0/1.1),
  mediocre vs structures (0.6). Its job is to win the airspace; its counter is the interceptor's range
  and the AA battery's equal footing inside AA cover.
- **Drone swarm** — cheap saturation. Weak vs fighters (0.55: fighters kill drones almost twice as fast
  as drones hurt them) and interceptors (0.5), but the *best* non-bomber structure damage (1.4: a full
  12-drone squadron does 84 dps vs structures). Drones are the base-cracker and zone-holding tool;
  they need air cover or AA distraction to survive.
- **Helicopter** — the second structure-cracker (1.5 → 30 dps, tanky medium) that also clears drone
  swarms (1.3). Its counter is the interceptor (2.2: ~48 dps, heli dies in ~2.3 s), because a helicopter
  cannot outrun or out-turn a missile jet.
- **Interceptor** — the answer key: 2.2/2.0/2.4 vs HELI/STEALTH/SUPPORT. Deliberately bad against
  fighters (0.5 → 11 dps, it loses a straight fight) and structures (0.35). Forces the game's main
  tempo question: escort interceptors through AA with jammers, or hold them back as base insurance.
- **Stealth bomber** — a scalpel, not a gun. Its bomb at 2.0 vs STRUCT kills an AA battery, radar
  station or supply depot in ONE pass and an airfield (1800 HP) in 5 passes. Its defensive gun (0.2–
  0.6 everywhere) means once it is detected and engaged it is dead weight (90 HP). Everything about it
  is gated by detection (§5).
- **AA battery** — stationary air denial: 1.9/1.9/1.3 vs LIGHT/HELI/STEALTH at range 750. Roughly even
  vs fighters/interceptors (1.0), so pushing a defended base is costly unless you bring an **EW jammer**
  (§5.4) that turns the battery off entirely. AA is what makes drones, helis and bombers into a
  sacrifice; jamming is what makes a strike into a plan.

> decided by game-designer: no armor/HP-type split beyond this single multiplier table and flat HP.
> The matrix already encodes every counter relationship; adding per-class HP curves doubles the tuning
> surface for no PoC gain.

### Numeric sanity (why these numbers hold together)

- Fighter vs drone squadron: 48 dps ÷ 20 HP ≈ one drone every 0.42 s → 12-drone squad dies in ~5 s.
- Drone squad vs airfield: 84 dps → 21 s of uncontested shooting; the airfield is *winnable* by
  drones only if AA is jammed or dead and no fighter answers — exactly the "send a sacrificial swarm"
  play.
- Interceptor vs stealth bomber: 44 dps → dies in ~2 s of exposure, which is why §5's detection rules
  (stealth detected only at 30 % range until firing) are the bomber's real armor, not the matrix.
- Bomber pass on an undefended airfield: 760 damage → 3 passes to kill; a pass cycle is ~35–45 s
  (ingress/drop/egress), so an unopposed single bomber needs ~2.5 min to end the game. Faster with two
  bombers; both sides get the same tool, hence interception value.

---

## 4. Combat resolution rules

### 4.1 Tick flow (per 100 ms sim tick, fixed order)

1. **Input drain**: apply all player/queued AI commands arrived for this tick, in command order.
2. **Economy**: accrue income (§6), advance build queues, spawn completed airframes.
3. **Orders/state machines**: advance every entity's order state machine (§8), compute desired velocity,
   apply turn-rate-limited heading and speed integration; apply map steering (no-fly, terrain detour,
   map bounds clamp).
4. **Detection**: recompute the detection graph (§5) — cheap enough at 10 Hz for the PoC entity counts
   (≤ ~60 entities); if it ever grows, only re-detect entities that moved/received events.
5. **AI**: run the strategic AI decision pass if the decision timer elapsed (§9).
6. **Targeting & damage**: fire phase — for every armed entity with a valid target in weapon range and
   unblocked LOS, compute its shot against the *pre-phase* target pool; damage is applied to all
   targets only after every shot is computed; deaths resolve at phase end (see §4.6, QA ruling).
7. **Bombs**: advance any in-flight bomb entities (§4.5), detonate on arrival, apply blast damage.
8. **Zones**: tick capture timers, emit ownership changes.
9. **Win/lose check** (§10).
10. **Serialize nothing** — snapshots are taken on demand (§11.4).

> decided by game-designer: **no projectiles at all.** Every weapon except the bomber's bomb is
> instant-hit continuous DPS. Rationale: projectiles add a whole layer of flight/timing state for rules
> that the DPS matrix already expresses, and continuous damage is trivially deterministic and testable.
> The bomb stays discrete because the strike-run is the game's signature moment and must be a single,
> readable, dodgeable (by jamming/distance/AA-cover positioning) event.
>
> decided by game-designer: **no hit randomness.** No crits, no misses, no scatter (except the bomb
> blast radius, which is positional). Determinism and clean tests beat dice.

### 4.2 Targeting

- Selection order for auto-target (auto-engage and AA): among **detected** enemies within weapon range
  with unblocked LOS, pick by `(weapon DPS × target-class mult) / targetHP`, descending; ties broken by
  lowest entity id (deterministic).
- Manual `attack` orders override auto-target while the target is live and detected (if the ordered
  target is undetected/lost, fall back to auto until re-acquired). AA batteries always auto-target.
- Stealth bombers **never auto-engage**; they shoot only when executing an ordered strike-run, plus
  their tail gun auto-fires only at enemies *within 250 m that fired on them in the last 3 s*.
  **RULING (phase 4 pre-flight):** the tail gun is **exempt from the detected-targets gate** above —
  it may fire at undetected attackers. It is trigger-response point defense, not target selection:
  the trigger (that entity damaged the bomber within the last 3 s, read at snapshot time per §4.6) is
  itself stronger evidence than detection — the gun cannot initiate, only answer. Requiring detection
  would void the bomber's only defense exactly where it matters: an interceptor at 950 m opening fire
  on a stealth bomber whose effective sight is ~180 m (0.3 signature ≈ 600 → 180 m). The tail gun
  never fires at anything that has not recently hit the bomber.
- Unarmed types (AWACS, EW jammer) auto-evade: when an armed detected enemy is within 600 m, they
  steer directly away while keeping their ordered route (see §8.6).

### 4.3 Damage application & attrition

- Damage is HP subtraction; no shields, no armor (matrix handles it).
- **Squadrons**: 12 slots, each slot a drone with 20 HP, tracked as `aliveCount` + a single
  `carryDamage` residue for in-flight damage. Incoming `dmg` first fills `carryDamage`; when
  `carryDamage ≥ 20`, aliveCount decreases by ⌊carryDamage/20⌋ and the remainder carries. Slots are
  indistinguishable; the squadron's combat power is `aliveCount × per-drone dps` and its detection
  signature scales with `aliveCount / 12` (§5.3). A squadron at 0 drones dies.
- **Structures and single airframes** die at 0 HP, removed from sim, logged as an event.
- Overkill damage does **not** carry (except within a squadron): killing a 130 HP fighter with 500
  damage wastes the rest.

### 4.4 Squadron merge / reinforcement

- **Merge** (manual command, or auto-invoked when ordered to retreat through a friendly squadron's
  position): both squadrons must be within 150 m of each other; result `aliveCount ≤ 12`; surplus
  drones are *not* lost — the surviving squadron keeps `min(12, a+b)` drones and the remainder forms a
  new squadron with the rest. Resulting id = the lower id (deterministic).
- **Reinforce**: a squadron within 250 m of its own airfield can be topped up to 12 at 12 credits and
  1.5 s per drone, purchased through the airfield build queue (same queue as new builds so depot/queue
  pressure applies). New drones appear docked and take off with the squadron's formation.

### 4.5 Bombing strike-run

Bomber executes **StrikeRun(target)** (§8.5). Mechanics:

1. Designate `target` = an enemy structure, or a point (point strikes hit whatever they hit).
2. Ingress: fly the ingress line. At 1200 m from the target the bomber starts a shallow dive (cosmetic).
3. **Release** at 300 m from target along the ingress line: a bomb entity spawns with velocity =
   bomber heading × 60 u/s, ticks at sim speed.
4. **Detonation** when it reaches the target position (projected impact point for structure targets):
   all entities within **160 m** of impact take bomb damage from the matrix row (attacker = strike
   bomber). Friendly fire **is** applied (blunt weapons are blunt).
5. Egress: continue along the run heading, then revert to (or execute) the next order.
6. Cooldown: one bomb per run; a new run may be ordered as soon as the previous released (min 10 s
   between releases from the same bomber, to prevent bomb-pongs from one aircraft).
7. Firing the bomb exposes the bomber for 15 s at 60 % signature range (§5.2).

> **RULING (phase 4 pre-flight)** — ratifying the two implemented behaviors item 5 leaves vague:
> - **Bounded egress**: after release the bomber flies straight along the run heading (no steering,
>   cruise speed) until it is **≥ 1200 m from the impact point**, then the run completes and the next
>   order executes (or IDLE). The §8.5 dead-target abort uses the same number, measured from the
>   frozen impact point (`strikeImpact`), so abort egress and release egress are symmetric — from the
>   release at 300 m, an actual egress flight is ~900 m ≈ 11 s at cruise 80 u/s.
> - **Cooldown brake-hold**: a bomber whose ingress arrives at the release point (first tick within
>   ≤ 300 m of impact) while the 10 s per-bomber cooldown floor (`lastBombTick`) is still running
>   **brakes to a stop and holds at the release point** until exactly 10 s have elapsed since its
>   previous release, then releases. A bomber re-tasked back-to-back therefore releases exactly
>   100 ticks after the previous release; the hold is part of STRIKE_INGRESS and a manual order still
>   interrupts it normally (§8.8).

### 4.6 Fire-phase resolution — RULING (QA finding D2, phase 1)

Finding: §4.1 originally implied simultaneous fire, but the natural lazy implementation makes the
exchange id-order-dependent — a unit killed earlier in the same phase's loop loses its own shot, and
near weapon-range boundaries the higher-id unit can get a free fire tick.

**Ruling: adopt scheme (a) — "everyone shoots, deaths resolve at phase end."** Exact semantics for the
step-6 fire phase of each tick:

1. **Snapshot**: record `hp` and `alive` for every entity as of the start of the phase (and remember
   each entity's current detection/targeting eligibility).
2. **Shot computation**, in ascending entity id (deterministic targeting per §4.2): every armed entity
   valid at snapshot time (alive, a detected target in weapon range with unblocked LOS) computes
   `dmg = dps × mult(snapshot targetClass) × dt` and registers it against its target.
3. **Apply**: accumulate registered damage onto snapshot HP, iterating shooters in the same ascending-id
   order (fixed accumulation order so floating-point rounding is deterministic; the order must be part
   of the spec because float addition is not associative).
4. **Resolve deaths** at the end of the phase: entities at ≤ 0 HP die and are removed (§4.3 attrition
   rules apply to the summed damage; squadron carry-damage takes the phase's total).

Consequences, now true by construction:

- No unit loses its own shot on the tick it dies — mutual kills happen; two fighters whose combined
  DPS would kill each other inside the same window die on the same tick.
- No free-fire ticks at range crossings: whether a unit gets a shot this tick depends only on
  *snapshot* range/LOS, identical for both sides of an exchange, independent of id order.
- Id order affects nothing observable except the (deterministic) rounding order of damage accumulation.
- Determinism: fully deterministic — snapshot, ascending-id iteration, fixed accumulation order are
  all pure functions of tick-start state. Step 7 (bombs) still runs after the fire phase, so a bomb
  blast can kill a unit that already fired this tick; that ordering (fire first, then bombs) is the
  specified tie-break and also matches step numbering in §4.1.

---

## 5. Detection & fog-of-war

### 5.1 Concept

Each entity has `sight` (visual, short) and `radar` (long) ranges (§2). Structures and airfields emit
radar too. A player's **detection set** for tick t is: for each *detector* (their units + structures +
friendly AWACS aura), each *enemy entity* within effective range with unblocked LOS.

### 5.2 Effective range

```
effRange(detector, target) =
      baseRange(detector)
    × cloudMod(detector, target)          // §5.5
    × signatureMod(target)                // 1.0, or stealth rules below
    × jamRadMod(detector)                 // 0.5 if detector's radar is jammed (§5.4); sight unjammable
```

`signatureMod` by target state:

| target state | mod |
|---|---|
| normal | 1.0 |
| stealth bomber, not exposed | **0.3** |
| stealth bomber within 15 s of firing a bomb | 0.6 |
| any unit inside a cloud (in addition to cloudMod, not stacked twice) | see §5.5 |

`baseRange` = the detector's radar range if it has one and the target is beyond sight range; else its
sight range. In practice each detector uses `max(sight, radar)` with the same formula — simpler and
equivalent for these numbers.

LOS: a straight horizontal line detector→target is **blocked** (both sight and radar) by any terrain
block whose footprint intersects the segment, unless **both endpoints' cruise altitude exceed the
block's height** (blocks are 800 m high; only AWACS at 900 cruises over, and anything ordered to a
higher-than-cruise transit — not in PoC, so effectively only AWACS). Blocked LOS ⇒ no detection
whatsoever, and, symmetrically, no weapon fire across the block (weap range/LOS uses the same rule).

> decided by game-designer: **EW jammers also affect radar** (the user explicitly left this open).
> Choice: a jammer within **1400 m** of an enemy *radar emitter* (radar station, AA battery radar,
> fighter/interceptor/AWACS/EW radars) multiplies that emitters radar range by **0.5**, and disables
> **AA batteries entirely** within **1400 m** (battery cannot fire). The **AWACS radar is hardened**
> (immune to radar degradation, but its aura is not itself a weapon, so jamming it would be
> redundant). Rationale: jammers need two distinct effects to justify their identity — "off switch"
> for the AA push (the settled signature use) and a soft counter to the radar-first build opener, so
> the 280-credit radar station is strong but never a hard counter to any single unit.

### 5.3 Squadron detection signature

A squadron is detected as one entity. Its signature scales with strength: `signatureMod *= 0.5 +
0.5 × (aliveCount / 12)`, i.e., a 3-drone remnant is much harder to spot at long range than a fresh
squadron. (Multiplies the 1.0 baseline; does not stack with stealth.)

### 5.4 Jamming rules (precise)

- Each alive EW jammer projects a jam circle r = 1400 m.
- **AA suppression**: any alive AA battery with battery-center inside ≥ 1 jam circle is OFF (fires
  nothing) while that holds.
- **Radar degradation**: any enemy radar emitter's center inside ≥ 1 jam circle has its radar range
  × 0.5 while that holds. Sight range is never degraded. AWACS radar exempt (hardened).
- Jamming is symmetric and instant (no ramp effects). Two jammers on one battery = still just OFF.

### 5.5 Clouds & modifiers

For a pair (detector, target):

| condition | modifier |
|---|---|
| target's position inside a cloud | × 0.5 |
| detector's position inside a cloud | × 0.75 |
| both | × 0.375 |

Terrain LOS blockage (§5.2) ignores clouds; the two effects are independent gates.

### 5.6 Persistence / ghosting

- Once detected, an entity stays **detected for 5 s** after leaving effective range or losing LOS
  (hysteresis), then becomes a **ghost**.
- A **ghost** = last observed position + heading + (for squadrons) strength at the moment detection
  lapsed. Ghosts do not update, do not expire (until re-detected sets a fresh position or the entity
  dies), and are not targetable — `attack` orders against a ghost route to the ghost's position as an
  `attackMove`.
- Rendering states, per (side, entity): `VISIBLE` (full), `GHOST` (semi-transparent gray solid
  silhouette at last known position + "last seen" tag), `HIDDEN` (not rendered at all). All 7 types use
  the same states;
  structures, once discovered, keep a ghost at 0 cost even after death (wreck marker, no re-detect
  needed) — wrecks render dimmed for 60 s then disappear.

> decided by game-designer: 5 s detection hysteresis instead of the tempting 0 s. Without it, units
> flicker in/out of visibility every tick at range boundaries, which reads as a rendering bug. Ghost
> decay to fully-forgotten (removing the ghost) was rejected: stale intel is *interesting* in a fog game
> and costs nothing.

### 5.7 Who detects what (AWACS aura)

An airborne AWACS grants every friendly unit/structure within **1500 m** of it `radar range + 500`
and, because the aura adds to `baseRange`, this routinely makes short-sighted drones see incoming jets
from far away. The aura applies only while the AWACS is alive and airborne (AWACS are always airborne
once built; no landing is modeled). Auras do not stack from multiple AWACS (use the best one).

---

## 6. Economy & base structures

### 6.1 Income

- **Base trickle: 12 credits/s**, always on, per player.
- **Zone income**: only the zone **owner** earns, and **only on ticks where the owner garrisons the
  zone** (presence inside the radius; garrison-to-earn per §7.4 QA ruling, phase 2): West/East flank
  zones +6/s, North/South approach zones +8/s, Center +10/s.
- Maximum theoretical income with all 5 zones: 12 + 12 + 16 + 10 = 50/s (nobody gets this; with the
  two approach zones split, the plausible strong position is ~34/s).
- No structures produce or modify income (settled). The supply depot's only effect is build speed.

> decided by game-designer: trickle 12/s + zone values 6/8/10. At ~12 credits/s a fighter every 30 s
> costs 260 → about one mid-tier airframe per 22 s of trickle alone, i.e., a player holding nothing can
> still field a defense within the first two minutes. Zone values are small enough that ceding one zone
> is survivable but big enough that losing midfield tempo compounds (a swing of the Center zone is
> ±20/s = a full drone squadron per 12 s of difference).

### 6.2 Build queue & spawning

- One airfield, one active production slot, an unlimited-length **FIFO queue** (queue slots are the
  supply-depot-adjacent knob the AI difficulty uses, §9.5).
- `buildProgress` advances each tick; queue total time = sum of build times, × 0.8 if a supply depot
  stands (depot multiplies progress rate rather than reducing each item; equivalent, and depot
  destruction mid-build just slows the remainder).
- Completed airframes: **dock at the airfield for 3 s (takeoff delay)**, then fly out to a rally point
  250 m in front of the airfield (the player's later orders supersede). Docked units sit on the pad
  (rendered), count as targetable by base strikes, and don't count as airborne for anything.
- Starting state: each player begins with 400 credits, an empty queue, and one starter drone squadron
  docked at the pad (§10.2, QA ruling phase 2).

> decided by game-designer: no repair, no re-arm, no fuel. They are all "numbers that make the player
> manage inventory" and the PoC's fun is positional/detection play. Retreat-to-base exists (§8.7) to
> preserve airframes, which gives bases meaning without repair mechanics.

---

## 7. Map

### 7.1 Footprint & coordinates

Flat bounded rectangle: **X ∈ [−3000, +3000] (east/west), Z ∈ [−2000, +2000] (north/south)** — 6000 ×
4000. Y is altitude, purely the cruise-attr per type (§2); sim movement and all ranges are computed in
the XZ plane.

- **Player A (user, Blue)** base at (0, −1800).
- **Player B (AI, Red)** base at (0, +1800).
- Symmetry = point-mirror through the origin (180° rotation): any map feature at (x, z) has its mirror
  at (−x, −z). Layouts below satisfy this exactly.

Map bounds are hard: movement clamps to the rectangle; commands resolve to the clamped point.

### 7.2 Zones (capture objectives)

| id | Center | Radius | Income | Mirror of |
|---|---|---|---|---|
| `W` West | (−1400, 0) | 250 | 6/s | `E` |
| `E` East | (+1400, 0) | 250 | 6/s | `W` |
| `N` North approach | (0, +800) | 250 | 8/s | `S` |
| `S` South approach | (0, −800) | 250 | 8/s | `N` |
| `C` Center | (0, 0) | 300 | 10/s | self |

### 7.3 Environmental features

- **Terrain blocks** (mountain ridges, LOS blockers §5.2, fly-over rule §5.2):
  `T1` circle center (−850, +850) r = 350 h = 800; `T2` mirror center (+850, −850) r = 350 h = 800.
  They sit between midfield and each base on the outer diagonals, cutting radar sight-lines from the
  radar station to the far approach zone — exactly the window a stealth bomber wants.
- **Clouds** (detection × mods §5.5): `C1` (−1100, −350) r = 320, `C2` (+1100, +350) r = 320,
  `C3` (0, 0) r = 280. `C3` covers the Center zone: the highest-value zone is fought *inside* a cloud,
  so jets can't simply spectate it from standoff.
- **No-fly zones** (hard avoidance §7.6): `NFZh` circle (0, +1150) r = 380, `NFZs` (0, −1150) r = 380.
  They sit on the straight shot from each base to its own approach zone and beyond, forcing a flanking
  decision on every push (go around east or west? through the cloud?).

### 7.4 Zone capture — clarified per QA ruling (phase 2): garrison-to-earn

- A zone has an `owner` (`NEUTRAL`, `A`, or `B`) that only changes through the capture process below,
  and a per-tick **presence** status. `CONTESTED` is a per-tick status, not a persistent owner value.
- **Presence test**: a player "holds" a zone this tick iff it has ≥ 1 alive, airborne, non-docked,
  non-ghost unit whose position is inside the zone radius.
- **Garrison-to-earn (RULING — QA phase 2, option (i), confirmed over the implementer's literal
  reading)**: *an owned zone an owner does not garrison earns the owner nothing*. Income flows to the
  zone owner **only on ticks where the owner holds the zone** (presence inside the radius). An empty
  owned zone is NOT contested — owner unchanged, no income, no fight over it until someone shows up.
- **CONTESTED** = **strictly "both players hold the zone on the same tick"** — never anything else
  (RULING — QA phase 4, confirming the recommended fix). While contested, nobody earns (income already
  requires presence) and **both per-side capture timers scrub to zero**. There are no frozen partial
  timers on contested ticks. An implementation may keep a per-zone `contested` flag for HUD/income
  gating, but that flag MUST be computed as exactly the both-hold condition: if the flag is also set
  on empty/un-held ticks (e.g., as an income-suppression device), timers must NOT scrub on those
  ticks — only genuine both-hold ticks scrub. Banked progress survives an owner walking away; the
  49-tick banked timer is lost only if the owner is still there while the enemy walks in.
- **Capture timers are PER-SIDE, not per-zone (RULING — QA phase 3, option (b))**: each player
  accumulates their **own** `(zone, player)` capture timer of contiguous solo uncontested hold
  seconds. A holder swap does **not** inherit the previous holder's progress: the new holder's timer
  starts at (or resumes only from) its own accumulated value. Characterized exploit this kills: under
  the literal per-zone reading, A holding 49 ticks then dying as B walks in would flip the zone to B
  on B's 1st presence tick — a free hand-off that turns any A/B rotation into instant capture. With
  per-side timers, B needs B's own full 5 s. Symmetric for both sides, and it costs one extra counter
  per (zone, player).
- **Capture process**: when exactly one player holds a zone whose `owner` differs (or is `NEUTRAL`),
  **that player's** capture timer accumulates; at **that player's 5 contiguous hold-seconds** the
  zone's `owner` flips to them (from neutral, this is the initial capture; from an enemy, an owner
  change). No instant flips, no neutral hop, no decay of `owner` or of own timers while un-held
  (a player's own accumulated timer persists across interruptions, but any contested tick scrubs
  **both** players' timers to zero, per the bullet above).
- Consequence (intended): zones are *held*, not *owned* — raids on an ungarrisoned zone deny income
  without ever completing a capture, and drone squadrons exist precisely to garrison (§3's
  "zone-holding tool" role is load-bearing).

### 7.5 Spawns

- Base center: airfield pad (structure footprint, no collision modeling at PoC — units simply spawn at
  the pad with 3 s dock delay), starting AA battery offset 300 m east of the airfield, radar station
  build site 300 m west, supply depot build site 300 m behind (map-edge side). Sites are fixed slots,
  not free placement.
  - **Slot coordinates (explicit, QA ruling phase 2)**: the naive "300 m behind" for the Blue airfield
    at (0, −1800) landed at (0, −2100) — outside the map. Ruled positions, Blue: AA battery
    **(+300, −1800)**, radar site **(−300, −1800)**, depot site **(0, −1950)** (150 m inside the −2000
    border, directly behind the airfield). Red is the exact point-mirror: AA **(−300, +1800)**, radar
    **(+300, +1800)**, depot **(0, +1950)**. All other slots sit exactly on the base row.

> decided by game-designer: fixed build slots instead of free placement. Free placement is an entire
> construction UI (placement validation, ghost previews, collision with everything); for a 12-minute
> PoC battle, fixed slots preserve every meaningful decision (which structures to buy, in which order,
> how to defend them) at a fraction of the surface area. Map stays a 2-player symmetric arena; the
> persistent campaign layer (§11.6) is where larger maps would come from, not from per-match
> construction.

### 7.6 Map steering rules

- **No-fly zones**: units cannot enter; ordered paths through an NFZ are bent to the tangent arc
  (simple: sample the straight line; if a segment enters a circle, insert a waypoint at the tangent
  point 1.15 × r off-center, closest side to the unit's current heading side). Clamps also apply
  mid-order (a unit ordered *into* an NFZ parks just outside it and holds).
- **Terrain blocks**: no physical collision in the air (all cruise altitudes are below block height
  except AWACS, so blocks are LOS obstacles *and* mild navigational detours): paths route around the
  r+200 m keep-out circle with the same tangent-point method. AWACS may fly straight over.
- Map borders: positions clamp; heading flips to the nearest inward cardinal direction.

---

## 8. Commands & player interaction model

The player interacts through selection (click/drag marquee on rendered 3D state), a command palette,
and a build menu. Rendering-wise this is all frontend; the sim exposes pure functions.

### 8.1 Order set (exact)

| order | payload | valid for |
|---|---|---|
| `move` | point | all controllables |
| `attackMove` | point (or area = point + radius) | armed: fighter, drone sqd, heli, stealth, interceptor |
| `attack` | target entity id | same as attackMove |
| `hold` | — | all controllables (loiter in place / hold position) |
| `retreat` | — | all controllables (fly to own airfield, dock) |
| `strikeRun` | target entity id or point | stealth bomber only |
| `merge` | target friendly squadron id | drone squadrons |
| `reinforce` | — | drone squadrons within 250 m of own airfield |
| `setFormation` | shape key | drone squadrons |
| `build` | unit/structure type | via airfield (a base action, not an entity order) |

### 8.2 Order queue & precedence

Each entity holds an order queue executed FIFO. A queued `strikeRun` may follow a `move`
(ingress → strike → egress → next order) with no micro needed. Precedence and overflow semantics are
ruled in §8.8 (QA finding, phase 1); the summary there is binding:

- **Manual** orders insert at the queue **front** (they never wait behind pending moves); `hold` and
  `retreat` additionally interrupt the in-progress order immediately (anything except an
  already-released bomb's egress).
- **Auto** orders (idle auto-defense, AI) only enter when the queue has free auto slots (cap 4);
  overflow caused by manual front-insertion drops the **oldest** entry at the tail.

### 8.3 Per-unit order state machine

States: `IDLE → MOVING → ENGAGING → STRIKE_INGRESS → STRIKE_EGRESS → RETREATING → DOCKED`.
Transitions (armed types; unarmed types skip ENGAGING; bombers skip ENGAGING except tail gun):

```
IDLE    --move/attackMove--> MOVING
IDLE    --attack--> ENGAGING (move to weapon range, then fight)
MOVING  --enemy in auto/attack range & (attackMove or attack order)--> ENGAGING
ENGAGING--target dead / out of LOS 25 s--> back to previous route state (MOVING or IDLE)
MOVING  --arrived--> IDLE (hold) ; --hold--> IDLE ; --retreat--> RETREATING
IDLE    --enemy wanders into range & IDLE-only auto-defense--> ENGAGING
any     --retreat--> RETREATING --> at airfield pad --> DOCKED (3 s) --> IDLE
bomber  --strikeRun--> STRIKE_INGRESS --> release --> STRIKE_EGRESS --> next order / IDLE
```

- `hold` semantics: do not move; still auto-engage in weapon range; do not pursue beyond 200 m past
  the hold point (leash).
- Idle auto-defense: an `IDLE` unit engages any detected enemy that enters `1.2 × weapon range` and
  returns to IDLE when the enemy leaves `1.5 × weapon range` for 3 s. `attackMove` routes engage
  anything detected within weapon range along the way, and *resume the route* after engagement drops.
- Stealth bombers in `IDLE`/`MOVING` never auto-attack (§4.2); their tail gun in §4.2's triggered
  condition only.

### 8.4 Formation control (drone squadrons)

Keys: `wedge` (default), `line`, `echelon`, `ball`.

- Offsets are a local frame behind the squadron leader: spacing 45 m.
  `wedge`: V of 5-4-3 behind leader; `line`: 4 columns × 3 rows abreast; `echelon`: stair-step single
  diagonal; `ball`: clumped disc r = 60 m around leader (defensive AA bait).
- Only movement/spacing changes; a squadron in any formation fights and detects the same way
  (`ball` vs `wedge` is a positioning choice vs flak, not a stat).
- Leader = drone slot 0; squadron position = leader position. (Individual drones do not simulate
  separately; the squadron is one entity with `formation` + `aliveCount`. Rendering may interpolate
  dead slots as gaps — cosmetic only.)

### 8.5 Strike-run command

As §4.5. Target may be an entity id (structure) or a point. If the target dies or the bomber loses
LOS-eligibility en route (rare: LOS to a ground target is always clear on a flat map), the run
aborts to `STRIKE_EGRESS`.

### 8.6 HUD (what the frontend renders; sim supplies the data)

- **Selection panel**: selected entities with type, HP bar, squadron strength (n/12), current order,
  formation, jammed/suppressed flags.
- **Build bar**: credits, income/s trickle+zones, the 7 airframes + 3 structures with cost/build time,
  queue readout (n items, current item % ), supply-depot speed indicator.
- **Minimap**: 2D top-down of zones/ownership, terrain, clouds, NFZ, own detected/ghosted enemy, own
  airfield HP.
- **3D fog rendering**: VISIBLE / GHOST / HIDDEN states (§5.6), ghost tags with "last seen" age
  (age = ⌊(tick − lastSeenTick) / 10⌋ s, per the §11.2 phase-4 ruling).
- **Alerts** (from sim events): "Base under attack", "Zone contested", "Airfield hit", "Structures
  jammed".

### 8.7 Retreat semantics precise

`retreat`: fly to own airfield pad (r = 250 m),dock, and **remain docked until given a new order**
(docked = out of combat, targetable on the pad). **RULING (phase 4 pre-flight):** docked airframes
**count** as airframes for the §10.1 annihilation check. This section's earlier "does not count —
it's in reserve" reading is superseded by §10.1 (and the code follows §10.1). Rationale: a docked
squadron takes off the moment an order arrives — declaring such a player annihilable would fire the
fallback on a live fighting force; docked units are instead pad-targetable, which is the reserve's
cost, not an exemption. Squadrons retreat with current formation; a squad that retreats with 4/12 alive
docks 4 drones that can later be topped up (§4.4).

### 8.8 Order queue precedence & overflow — RULING (QA finding, phase 1)

Finding: §8.2 originally claimed "precedence replaces the front", which was never implemented; the
actual behavior was plain FIFO that drops the **oldest** order when the queue is full (even a live
attack order) and makes manual `hold` wait behind pending auto moves.

**Ruling: adopt the hybrid (option c)** — manual orders get priority entry, auto orders stay
capacity-capped, and the FIFO-oldest-drop survives only as the overflow rule. Exact semantics:

- **Order classes.** Every order is either `MANUAL` (issued by the player through the command UI) or
  `AUTO` (sim-generated: idle auto-defense engagement, AI-issued orders, automatic retreat triggers).
- **Manual entry.** A manual order is inserted at the **front** of the queue (position 0). The current
  in-progress order, if any, is pushed back to position 1 **with its `orderState` retained** — it
  resumes exactly where it was when the inserted order completes. Because a retained state is data,
  this is deterministic; the entity model stores `orderState` *per queue entry*
  (`orderQueue: {order, state}[]`), and re-activating an entry resumes its stored state.
- **Interrupting manual orders.** `hold` and `retreat` are the exceptions: they abort the in-progress
  order immediately (no push-back) and become the in-progress order. The only thing they cannot abort
  is a bomb already in flight after release (its egress continues; a `retreat` issued mid-egress takes
  effect the moment egress completes).
- **In-progress ENGAGING state.** With a non-interrupting manual insertion, `ENGAGING` is *paused* —
  the target lock and accumulated focus timers (e.g., the 3 s disengage latch in §8.3) are part of the
  retained state and resume when the entry returns to the front. It is NOT re-evaluated from scratch.
  (If the locked target died while paused, resuming falls through §8.3's normal "target dead"
  transition.)
- **Auto entry.** An AUTO order enters only when the queue contains **fewer than 4 AUTO entries**; it
  always appends at the tail. If blocked, the auto order is dropped (auto orders are cheap to
  re-offer on the next decision cycle — that is the intended behavior, not loss of input).
- **Overflow rule.** The only way the queue length reaches 5 is a manual front-insertion onto a full
  (4 AUTO) queue. When that happens, the **oldest entry at the tail** is dropped — regardless of
  whether it is an in-progress or pending order and including a live `attack`. This is the kept
  FIFO-oldest-drop: simple, predictable, and bounded (queue length can never exceed 5).
- **Determinism.** Both classes, caps, and drop rules are pure functions of (queue, order, class);
  no RNG, no timing dependence. Replay-safe.

In one sentence: **the player never waits and never gets silently ignored; the AI never queues
garbage; the queue never grows past 5.**

---

## 9. Enemy strategic AI

### 9.1 Shape

Lightweight, utility-scored, stateless-between-ticks except a small persistent memory
(last-known enemy intel, threat timers, current plan). **Not scripted waves**, no
build-order scripts: every decision tick it scores candidate actions and executes the best ones
within a small action budget.

### 9.2 Decision cadence

AI decisions run every **2.0 s of sim time** (Easy) / **1.0 s** (Medium) / **0.5 s** (Hard).
Cadence is the *only* global knob; everything else in this section is level-agnostic unless listed.

### 9.3 Utility sketch

At each decision tick compute candidate actions; each `score(action) = value × weight − cost`; execute
top actions until the tick's budget (max 1 build order + 1 group order per tick) is spent.

Candidate actions and rough weights:

1. **build(type)** — score by current force composition deficit vs an ideal mix, e.g.
   `score = w_type × (idealRatio_type − currentRatio_type)` with ideal ratios
   fighters 0.3, drones 0.25, interceptors 0.2, helis 0.1, stealth 0.1, awacs 0.03, ew 0.02,
   and an override `+ big` when a threat type is detected and an answer type is affordable
   (e.g., enemy helis seen ⇒ interceptor weight spikes).
2. **captureZone(z)** — `score = zoneIncome × proximityFactor(z, ownArmyCentroid) − dangerFactor(z)`:
   near-empty zones near your force score high; zones covered by known enemy AA score near zero unless
   an EW jammer is available in the plan.
3. **strikeTarget(t)** — structures the AI knows are lightly defended:
   `score = structureValue(t) × (1 − aaCover(t)) × (jammerAvailable ? 1.2 : 0.4)`.
   `stealthBomber` strike-runs against airfield radar/AA (opening the base for drones) are the AI's
   preferred opener once it has 2+ bombers and intel.
4. **defendBase** — spikes hard (+ large constant) when any enemy is detected within 1200 m of own
   base; commits available forces to intercept near-own-base.
5. **retreat(unit)** — per-unit sub-decision each tick: `score = (1 − hp/maxHp) × damageTakenRate −
   killPotential` — retreat damaged units that are being focused, never retreat an entity above
   80 % HP.
6. **merge/reinforce** — utility: reinforce any squadron below 8/12 that is docked or near base and
   affordable, capped to keep credits above 200 (a small reserve so it can always answer raids).

### 9.4 Intel honesty

The AI uses **only what its own side detects** (its own detection set §5): it plans over ghosts and
undetected zones with the same rules the player sees. It does not read player commands or full state.

> **RULING (phase 4 pre-flight):** zone **ownership is public knowledge** — no per-player zone-intel
> model. Zone `owner` in `ZoneState` is objective, symmetric state that both players and both AIs read
> as-is, like the minimap (§8.6, which already renders "zones/ownership" un-filtered); §9.4's
> honesty rule governs *entities* (and wrecks) only. Rationale: capture demands 5 s of physical
> presence inside a 250 m radius, and garrison-to-earn (§7.4) already denies free income, so a public
> owner leaks no free unit-position intel. Boundary: the per-tick `holds` flags and per-side
> `captureTicks` are **internal sim counters, not intel** — the AI must not read the enemy's live
> `holds` to locate enemy units (that would be exactly the §9.4 violation, since `holds` is not
> rendered to the player either). An AI planning on an owner flip is planning on intel a player gets
> free from the minimap, the moment the flip lands.

### 9.5 Difficulty levels (exact deltas)

| knob | Easy | Medium | Hard |
|---|---|---|---|
| decision interval | 2.0 s | 1.0 s | 0.5 s |
| build queue slot cap | 2 | 3 | 4 |
| max simultaneous group orders per tick | 1 | 2 | 3 |
| grace period before first aggressive AI action (capture push/strike) | 90 s | 45 s | 30 s |
| threat evaluation (defendBase trigger radius) | 800 m | 1200 m | 1200 m + reacts faster by cadence |
| tactical retreat | off | damaged-focused on | full retreat logic |
| ideal-mix build weights | flat (fills cheapest useful unit) | ratios above | ratios + counter-picking spikes |
| knowledge of own loss history | none | none | remembers which of its strikes were intercepted and discounts repeated failing plans |

> decided by game-designer: **no economic cheats at any difficulty** — all three levels see and earn
> exactly what the player does. Difficulty is purely cadence, breadth, and reaction quality; players
> lose to a better brain, not a bigger wallet.

---

## 10. Win/lose conditions & match flow

### 10.1 Objectives

- **Primary**: enemy `airfield` HP reaches 0 → that player **loses immediately**.
- **Fallback (annihilation)**: a player loses if, for **30 contiguous sim-seconds**, they have (a) zero
  alive or docked airframes and (b) an empty build queue. The counter resets the moment any condition
  breaks. *(QA ruling, phase 2 — condition (c), "credits < 140", is REMOVED: the always-on 12/s trickle
  lifted any wallet above 140 within ~12 s, making the clause self-defeating and the fallback
  unfirable as literally specified. Without (c) the fallback is still effectively irreversible — from
  the moment the timer starts, trickle-accumulating 140 credits and building a drone squad takes
  ~12 s + 24 s + 3 s > the 30 s window, and starting the build breaks condition (b), resetting the
  timer. A player who is wiped and does not rebuild loses; the only "comeback" inside the window is to
  actually rebuild, which is the intended behavior.)* — ruled after QA, phase 2.
- **Precedence (RULING — QA phase 3, confirmed as intent)**: the airfield objective always resolves
  first within a tick. If a player's airfield is destroyed on the very tick their 30-s annihilation
  window would complete, the **airfield loss decides** — no tie-break against the fallback. Once any
  airfield is down, the fallback is never evaluated at all (the match is over on that same tick), and
  the opposing (surviving) player's own annihilation window is frozen and never fires. Rationale: the
  fallback exists only to end airfield-ineligible stalemates; when a real win condition lands, it wins.
- Simultaneous double-loss on the same tick (both airfields destroyed in one cross-strike) → **draw**.

### 10.2 Match flow

1. **t = 0** *(amended per QA ruling, phase 2 — starter force KEPT)*: structures placed (§7.5), each
   side 400 credits, empty build queues, and **one fresh drone squadron (12/12) per side, spawned
   docked at its airfield pad with the standard 3 s takeoff delay** — i.e., strictly not airborne at
   tick 0 (phase-1 contract honored), effectively on the ramp by t ≈ 3 s. This is the only pre-owned
   airframe; everything else is built from the economy. The starter squadron counts as an airframe for
   the annihilation check (docked counts, §10.1) and starts at full 12-drone strength.
2. **Build-up (0–45 s)**: capture disabled, AI passive (still builds). This is the decided grace
   period; Easy's own larger grace stacks on top of this for its *offense*, not its build.
3. **Open play (45 s+)**: zones capturable; AIs at war; matches are expected decisive between minutes
   8 and 14 (one side's economy + air denial usually collapses the other's strike plan).
4. **End states**: airfield destroyed / annihilation / draw / player surrenders (frontend maps to
   "defeat"). No tie-breakers beyond the draw rule.

> decided by game-designer: the fallback requires *no build capability* (not merely "no airframes"):
> a player with 400 credits in the bank can always come back from zero in theory, and the win condition
> should never be a technicality while a comeback is still possible.

---

## 11. Simulation architecture

### 11.1 Determinism contract (binding)

- **Fixed step**: `dt = 100 ms` everywhere; all formulas use `dt` multiplicatively; no
  `Math.random()`, `Date.now()`, `performance.now()`, or floating accumulation across ticks in state
  (progress counters are exact re-computations from `tick`-indexed integers where practical).
- **RNG**: one seeded deterministic PRNG (xoshiro128** or xorshift128), state = 4 × 32-bit ints,
  serialized in snapshots. Only consumers: AI tie-break jitter. Combat math has none (§4.1).
- **Ordering determinism**: entity update order = ascending immutable `id` (assigned at spawn time from
  a per-match counter). Target ties: lowest id (§4.2). AI candidate ties: lowest enum index (§9.3).
- **Floating point**: `Math.hypot` avoided in favor of explicit `sqrt(x*x + z*z)`; cross-JS-engine
  determinism accepted as in-scope for the PoC (single browser client), with the replay checker (§12)
  as the guardrail.

### 11.2 State model

```
MatchState {
  tick: number                  // sim ticks since start (10 Hz)
  seed: [u32, u32, u32, u32]    // from rng
  players: [PlayerState, PlayerState]     // index 0 = user, 1 = AI
  entities: Map<EntityId, Entity>
  zones: ZoneState[5]
  events: SimEvent[]            // this tick's events (HUD alerts, kill log); consumed by renderer
  aiMemory: AiMemory            // AI-only scratch (also serialized for replay integrity)
}

PlayerState { credits, buildQueue: BuildItem[], structures: {airfieldHp, aaBatteries, radar?, depot?} }

Entity {
  id, owner, kind, hp, pos {x,z}, heading, speed,
  orderQueue: {order, cls: 'MANUAL' | 'AUTO', state}[], orderStateSince,  // state + class per entry (§8.8 ruling; `cls` enforces the 4-AUTO-slot cap)
  // squadron-only: aliveCount, carryDamage, formation
  // bomber-only: lastBombTick
  // detection-only (per-owner view): detectedUntilTick, lastSeen {pos, heading, aliveCount}
  dockedUntilTick?
}
```

Detection views are stored **per owning player** (`detectedBy: {0?: DetectedInfo, 1?: DetectedInfo}`).
The renderer receives a **filtered view** derived from `MatchState` (never full enemy truth):
`ViewForPlayer(state, playerIdx)` strips undetected enemy entities to their ghost info.

> **RULING (phase 4 pre-flight):** `ViewEntity` carries a `lastSeenTick?: number` — **add it, don't
> infer it.** Semantics: the sim tick at which the viewing player's detection of the entity was last
> refreshed, i.e., the tick the `lastSeen` snapshot was captured. Detection refresh rewrites
> `lastSeen` every tick an entity stays live-detected, so: VISIBLE entries carry the current view tick
> (age 0); GHOST entries carry the last refresh tick — which is `untilTick − 50` (the 5 s hysteresis
> lag), i.e., the ghost position is honest to that stamp. Displayed age for the §8.6 "last seen" tag
> = ⌊(currentTick − lastSeenTick) / 10⌋ seconds. `DetectedInfo` stores `lastSeenTick` alongside
> `lastSeen` on every refresh; phase-4 AI ghost planning uses the same field for intel staleness.

### 11.3 Public sim API (module layout under `frontend/src/combat/`)

| module | responsibility |
|---|---|
| `airframes.ts` | catalogue (extends existing contract, §2.3) |
| `effectiveness.ts` | matrix data + `damage(attackerKind, targetClass)` |
| `world.ts` | map constants: bounds, zones, terrain, clouds, NFZ, spawn slots; LOS + zone-geometry helpers |
| `rng.ts` | seeded PRNG with serializable state |
| `units.ts` | entity creation, damage application, squadron merge/reinforce, death |
| `detection.ts` | detection graph, jamming, ghost bookkeeping, `ViewForPlayer` |
| `economy.ts` | income accrual, build queue ticking, structure placement |
| `commands.ts` | order validation + application (the §8.1 set), order state machine step |
| `bombing.ts` | bomb entities: spawn, tick, blast |
| `ai.ts` | strategic AI (§9) |
| `sim.ts` | `createMatch(seed, config)`, `step(state, commands)`, win checks — the only entrypoint the frontend knows |
| `snapshot.ts` | serialize/deserialize `MatchState` + integrity hash + schema versioning |
| `types.ts`, `index.ts` | shared types, public surface |

R3F components import from `sim.ts` (and `types.ts`) only.

### 11.4 Snapshot / serialization contract (for the .NET backend)

The backend is persistence-only: it stores and returns opaque blobs plus queryable result rows. It
never interprets sim semantics.

**Snapshot JSON (versioned, currently `schemaVersion: 1`)**:

```
{
  "schemaVersion": 1,
  "createdAt": "<ISO timestamp, metadata only>",
  "tick": <int>, "elapsedSeconds": <number>,
  "seed": [u32, u32, u32, u32],
  "config": { "difficulty": "easy|medium|hard", "mapVersion": 1 },
  "players": [ { "credits": n, "buildQueue": [...], "structures": {...} } x2 ],
  "entities": [ { "id", "owner", "kind", "hp", "pos", "heading", "speed",
                  "orderQueue", "orderState", "aliveCount", "carryDamage", "formation",
                  "detection": { "0": {...}, "1": {...} } } ],
  "zones": [ { "id", "owner", "captureTimer", "contestedBy" } ],
  "aiMemory": { ... },
  "integrity": "<sha-256 of canonical serialized state>"
}
```

**Result row** (queryable, the part the backend actually parses):

```
{ "matchId", "finishedAt", "winner": "player|ai|draw", "endCondition":
  "airfieldDestroyed|annihilation|surrender", "durationSeconds", "tickCount",
  "difficulty", "stats": { "unitsBuiltA", "unitsBuiltB", "structuresLostA", ... } }
```

**Replay contract**: a match can be resumed or replayed from
`(initial snapshot, full ordered command log)`. The command log is: `[{ "tick", "commands": [...] }]`.
Snapshots are taken only when explicitly saved (save/load mid-match) or at match end; the sim accepts
"resume from snapshot" + "replay command log" as first-class entrypoints of `snapshot.ts`.

### 11.5 Frame cadence in the frontend

- The React loop runs `state = simView(currentState)` at rAF rate; `step()` is invoked on a 100 ms
  accumulator **inside the rAF loop** (0, 1, 2, or 4 steps per frame for 1x/2x/4x), plus `pause`.
- Rendering never mutates sim state; input → `commands` arrays → `step` only.

### 11.6 Campaign-forward compatibility

Shaped-for-later, not-built-now: `config` in the snapshot carries a `mapVersion` and difficulty; the
result rows are the natural seed for a persistent campaign's Elo/progression; zones are already
ownership-typed objects that a persistence layer could rehydrate across sessions. No campaign features
are actually built in the PoC.

---

## 12. Testing strategy notes (what the tester agent should verify)

TDD throughout; tests are pure (no renderer, no DOM). Suggested file ↔ invariant mapping:

| test target | invariants to verify |
|---|---|
| `airframes.test.ts` | existing contract tests still pass; every roster kind has complete stats; no negative/zero HP/cost |
| `effectiveness` | matrix is total (every attacker kind × target class defined); multiplier sanity bounds (0.2–2.5); the triangle assertions from §3's rationale hold numerically (fighter/drone, itc/heli, bomb/AA-1-shot) |
| `sim` determinism | same seed + same command log → byte-identical serialized state after N ticks (golden hash); same after save/load round-trip |
| `units` | damage math, squadron attrition (carry damage no-drift), merge ≤ 12 & surplus rules, death/removal |
| `detection` | stealth 0.3/0.6 gates; cloud multipliers; terrain LOS blockage (and AWACS-over-block); jammer effects on AA OFF / radar 0.5 / AWACS hardened; ghost 5 s hysteresis |
| `economy` | trickle + zone income; contested = 0; capture timing exactly 5 s; depot speed; queue FIFO; credits never negative |
| `commands` | every §8.1 order accepted/rejected correctly; state machine transitions incl. interrupts and retreat/dock; `strikeRun` geometry (ingress 1200, release 300, blast 160, 10 s cooldown) |
| `world` | symmetry of every placed feature through point-mirror; NFZ steering never enters a no-fly circle; bounds clamping |
| `ai` | decision cadence per difficulty; it never acts on intel its side can't see (instrument: feed a state where the "player" has undetected units and assert the plan ignores them); no-cheat assert: AI credits only ever change via sim income |
| `snapshot` | round-trip identity; unknown `schemaVersion` rejected explicitly; integrity hash detects tampering |
| `end conditions` | airfield loss; 30 s annihilation reset-on-interrupt; simultaneous-loss draw |

Golden tests freeze a short scripted match (fixed seed, ~60 s of commands) — the cheapest end-to-end
regression net for balance changes: any numeric tweak shows up as an intentional diff.

---

## 13. Open questions

Intentionally near-empty — design decisions above are made, not deferred.

1. **Cross-JS-engine float determinism** — the sim is deterministic with the single-browser assumption
   of the PoC; if a future server-replay or cross-client feature appears, fixed-point math may be
   needed. Tracking only; no action for PoC.
2. **Cloud drift animation** — clouds are currently static zones. Purely-cosmetic drift in the renderer
   is fine, but *gameplay-effective* drifting clouds would need world-state changes to stay
   deterministic; out of scope unless asked.
3. **Multiplayer** — the command-log replay contract would support lockstep networking later, but the
   PoC is single-player vs AI; nothing built for latency/authoritative servers.
