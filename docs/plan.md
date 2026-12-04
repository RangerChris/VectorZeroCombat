# Vector Zero Combat — build plan

The detailed game spec lives in [`docs/design/design.md`](design.md). This file tracks the implementation phases and their status.

| # | Phase | Scope | Status |
|---|-------|-------|--------|
| 1 | Vertical slice | Deterministic sim core (tick, movement, targeting, effectiveness matrix, attrition, destruction), 7-kind roster, serialization, minimal R3F client (select + attack/attack-move) | ✅ Done (pushed, `0d12efd`) |
| 2 | Economy & world | Credits (trickle + zones), build queue, structures, zone capture (5 s, garrison-to-earn), annihilation fallback, zone ownership rendering | ✅ Done (pushed, `cda8b90`) |
| 2.5 | Rulings conformance | §4.6 fire-phase snapshot semantics (D2), §8.8 order-queue precedence + per-entry `orderState`, two-condition annihilation, garrison-to-earn pins, depot slots, §10.2 start state | ✅ Done (in the `cda8b90` batch) |
| 3 | Detection & stealth | Radar/sight ranges, stealth signature gates (0.3/0.6), clouds, jammer effects, AWACS extension, 5 s ghost hysteresis, fog-of-war rendering; remaining commands (bombing strike-run, retreat, formation) | ✅ Done (verified by QA: 191/191, 98.99% stmts — awaits push) |
| 4 | Enemy AI | Lightweight strategic AI (utility-scored build/capture/push-or-defend), 3 difficulty levels | 🔜 Next |
| 5 | HUD | Selection panel, credits + build menu, minimap, fog-of-war 3D rendering, polish | 🔜 Next |
| 6 | Backend | FastEndpoints vertical slices, match persistence (save/load/results), xUnit + Testcontainers, docker compose, OTel, Scalar | 🔜 Next (backend untouched so far) |

Cross-cutting: everything TDD (red → green → refactor), tests + coverage green before landing on `main`, design conflicts routed to the game-designer agent whose rulings amend `design.md`.

**Workflow notes (for agents resuming here):** backend is still the untouched .NET scaffold — phases 4-6 remain. Suite baseline: 191 tests green, ~99% stmts coverage, everything under `frontend/src/combat/` pure + deterministic, R3F only consumes sim state. Design questions → game-designer agent (rulings amend `design.md`, never code-only). Phase 3 (detection/stealth + fog + strike-run/retreat/formation) verified PASS; pushed with this commit.

**Open doc items (route to the game-designer BEFORE phase 4):**

1. §8.7 vs §10.1 contradiction: "docked units don't count as airframes for annihilation" (§8.7) vs later ruling "docked counts" (§10.1/§10.2). Code follows §10.1 — needs a §8.7 amendment (and one phase-3 test pinning it).
2. Tail-gun vs detection gate (§4.2/§4.5): sim.ts tail gun fires at undetected attackers within 250 m. Rule: intended point-defense hard counter, or should it respect the §4.2 "among detected" gate?
3. Ratify bounded egress (1200 m past impact — §4.5 leaves it unbounded) and the cooldown brake-hold (bomber brakes at release point until the 10 s floor elapses).
4. Phase-4/HUD nit: `ViewEntity` lacks `lastSeenTick` for ghost staleness — add it or have consumers infer, per designer preference.
