# Vector Zero Combat — build plan

The detailed game spec lives in [`docs/design/design.md`](design.md). This file tracks the implementation phases and their status.

| # | Phase | Scope | Status |
|---|-------|-------|--------|
| 1 | Vertical slice | Deterministic sim core (tick, movement, targeting, effectiveness matrix, attrition, destruction), 7-kind roster, serialization, minimal R3F client (select + attack/attack-move) | ✅ Done (pushed, `0d12efd`) |
| 2 | Economy & world | Credits (trickle + zones), build queue, structures, zone capture (5 s, garrison-to-earn), annihilation fallback, zone ownership rendering | ✅ Done (pushed, `cda8b90`) |
| 2.5 | Rulings conformance | §4.6 fire-phase snapshot semantics (D2), §8.8 order-queue precedence + per-entry `orderState`, two-condition annihilation, garrison-to-earn pins, depot slots, §10.2 start state | ✅ Done (in the `cda8b90` batch) |
| 3 | Detection & stealth | Radar/sight ranges, stealth signature gates (0.3/0.6), clouds, jammer effects, AWACS extension, 5 s ghost hysteresis, fog-of-war rendering; remaining commands (bombing strike-run, retreat, formation) | ✅ Done (verified by QA: 191/191, 98.99% stmts — awaits push) |
| 4 | Enemy AI | Lightweight strategic AI (utility-scored build/capture/defend/strike/retreat), 3 difficulty levels, intel-honest via `visibleStateFor(…, 1)`, hard-mode strike memory; art-direction bump (solid low-poly models replace wireframes) | ✅ Done (216/216, 99.1% stmts) |
| 5 | HUD | §8.6 view models (`hud.ts`) + chrome (`render/Hud.tsx`): difficulty selector, selection panel (HP/strength/order/formation/jammed), build bar + queue readout, minimap w/ ghost last-seen age, alerts; BUGFIX: SimLoop dropped manual commands on non-boundary rAF frames (~90% of frames at 120 fps) | ✅ Done (227/227, pushed `2e7bb3e`) |
| 6 | Backend | FastEndpoints vertical slices, match persistence (save/load/results), xUnit + Testcontainers, docker compose, OTel, Scalar | 🔜 Next (backend untouched so far) |

Cross-cutting: everything TDD (red → green → refactor), tests + coverage green before landing on `main`, design conflicts routed to the game-designer agent whose rulings amend `design.md`.

**Workflow notes (for agents resuming here):** backend is still the untouched .NET scaffold — phase 6 remains. Suite baseline: 227 tests green, ~98.2% stmts coverage (R3F chrome untested by design; sim logic ≥ 99%), everything under `frontend/src/combat/` pure + deterministic, R3F only consumes sim state. Phases 4-5: `ai.ts` implements §9 (utility-scored build/capture/strike/defend/retreat, §9.5 difficulty deltas incl. hard-mode strike memory) wired into `step()` with §8.8 AUTO-class orders; `createMatch(seed, { difficulty })` stores serialized `AiState` ('off' = test/practice rig); `hud.ts` supplies §8.6 view models, `render/Hud.tsx` the chrome. Phase-4 pre-flight rulings amended into `design.md`: docked counts for annihilation (§8.7 amended, §10.1 canonical); tail gun is an intended point-defense exception to §4.2; bounded egress 1200 m + cooldown brake-hold ratified (§4.5); zone ownership public intel, holds/captureTicks internal (§9.4); `lastSeenTick` on DetectedInfo/ViewEntity (§11.2/§8.6 ghost age ≡ `floor((tick − lastSeenTick)/10)` s).

**Open doc items:** none — all pre-phase-4 items resolved and amended into `design.md` (see workflow notes). Phase-2 economy pins that assumed a passive AI were amended to the phase-4 reality (differential assertions or the 'off' rig), with the placeholder §9 test replaced.
