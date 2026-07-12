# SSGreenhouse — Autonomy Roadmap

Version: 0.1

Organizing principle: each phase is a **rung on the autonomy ladder**, not a feature bucket. The test for every phase is the Golden Rule from `project.md`: *does it reduce the work required from the user?* User workload should fall monotonically from Phase 0 → 6.

> **Where we are (2026-07):** Phase 0 is functionally complete on simulation — edge loop +
> Guardian + local Twin, server ingest/API, read-only dashboard. The cross-language
> schema-contract test guards both sides since 2026-07-11; remote CI was consciously
> skipped — the gate is the local `check.ps1` run before every push. Phase 1 has started on
> the simulation side (multi-metric sensor seam, outbox publisher, hardware-free RS485
> driver); real-hardware bring-up awaits the DEC-005 probe. The near-term execution order
> lives in `ToDo.md`.

---

## Phase 0: Foundation

**Goal:** Establish the data backbone and device connectivity. Nothing agronomic is automated yet — this phase earns the right to automate later.

**System can:**

- Model the core ontology: greenhouse, cultivation, crop, device, sensor, actuator, event.
- Ingest and store sensor readings as history; render current state.
- Identify/authenticate devices and users. *(Consciously deferred: auth lands with W-control per DEC-007, device identity with the MQTT/command path — Phase 0 shipped without them.)*

**User still must:** Everything agronomic and operational — install and calibrate hardware, decide, schedule, and act entirely by hand. The system is a system-of-record, not an assistant.

**Key risks / unknowns:**

- Getting the data model wrong here is the most expensive mistake in the whole roadmap — the Digital Twin (Phase 4) is only as good as the schema decided now. *This risk has already materialized once* (2026-07): the server's dev seed/simulator and the dashboard drifted into a second reading dialect while the edge followed the written contract. Lesson: the contract must be enforced by a cross-language test, not by prose — landed 2026-07-11 (`docs/twin-schema.examples.json`, pinned by both test suites; run `check.ps1` before every push).
- Hardware/protocol fragmentation; connectivity reliability.
- Zero user-visible value yet → adoption/motivation risk.

---

## Phase 1: Basic greenhouse control

**Goal:** Turn the greenhouse into something you can command and *trust not to hurt the crop*. Reliable actuation with safety guarantees.

**System can:**

- Execute commands on actuators (valves, fans, lights, heater).
- Enforce hard safety interlocks (no dry-running a pump, no overheating).
- Confirm command effect via telemetry (closed feedback, not fire-and-forget).
- Run simple time-based schedules.
- Report multi-metric soil telemetry (moisture, temperature, pH, EC, NPK) from the single RS485 probe (DEC-005) — nutrient signals arrive two phases early, so the Twin schema carries them from the start.

**User still must:** Decide **what** to do and **when**. This is a reliable hand, not a brain — the user supplies all judgment.

**Key risks / unknowns:**

- Actuator safety: a stuck valve floods a crop unattended.
- State desync: command issued while device offline; command idempotency.
- Defined failsafe behavior on connectivity loss.
- Restart durability: a latched safety fault must survive a process crash/reboot — an in-memory latch silently clears the "wait for a human" state.
- Clock integrity: the Pi has no RTC, yet event ordering, the daily-volume reset, and staleness checks all assume a sane clock; NTP-loss behavior must be defined.

---

## Phase 2: Sensor-driven automation

**Goal:** Close the loop. React to the environment automatically against targets. First real reduction in user work.

**System can:**

- Maintain setpoints via threshold/rule control (moisture < X → irrigate; temp > Y → vent).
- Active cooling as first-class as heating: shading (blinds/shade nets) and forced ventilation for heat-wave defense.
- Alert on out-of-band conditions and flag basic anomalies.
- Keep conditions inside a box **the user draws** — deterministic and fully explainable, no learning.

**User still must:** Define the targets and thresholds (still needs agronomic knowledge), tune rules, respond to alerts, diagnose causes.

**Key risks / unknowns:**

- Sensor drift/failure → confident wrong decisions (garbage-in). Needs a defined "what to do when a sensor dies."
- Rule conflict/oscillation (heater vs. vent fighting).
- Threshold brittleness across growth stages; alert fatigue.

---

## Phase 3: Crop Profile system

**Goal:** Move knowledge out of the user's head into reusable recipes. This is the "**knowledge > hardware**" leap — the user no longer needs agronomy to get good targets.

**System can:**

- Apply a Crop Profile (environmental targets, irrigation/nutrition/lighting strategy, growth stages) that drives the Phase-2 control loop.
- Advance setpoints automatically as the crop moves through growth stages.
- Version and share profiles; carry a declared optimization goal (yield / flavor / water).

**User still must:** **Select** a profile and a goal, then plant, harvest, refill, and handle exceptions. The user picks a strategy instead of authoring targets.

**Key risks / unknowns:**

- Profile provenance and correctness — who authored it, and is it valid for *this* hardware and climate?
- Growth-stage detection: does the system know the stage, or does the user still tell it?
- Graceful handling of profile-vs-reality mismatch.

---

## Phase 4: Digital Twin + optimization

**Goal:** The system remembers and learns. Every cultivation produces data that improves future ones — the data flywheel starts turning.

**System can:**

- Maintain a full Digital Twin per cultivation: sensor history, images, events, interventions, harvest results, predictions.
- Correlate actions → outcomes; recommend profile improvements; run controlled comparisons between profiles.
- Surface trajectory predictions. Learning is **advisory** here, not yet autonomous action.
- Predict heat waves (Twin history + weather forecast) and *recommend* preemptive irrigation for evaporative cooling — before leaves scorch.

**User still must:** Review recommendations and approve profile changes; log harvest results and quality (the ground truth that makes learning possible); make high-level calls. Role shifts to **curator**.

**Key risks / unknowns:**

- Causality/attribution — did the change drive the better yield, or was it the weather?
- Data quality: outcomes must be recorded honestly and consistently.
- Small-N problem — few cultivations means weak learning; risk of overfitting one greenhouse.
- Explainability requirement (mandated in `project.md`) must hold as models get involved.
- Data volume: analytics reading raw JSON events won't survive real history — projections/rollups plus a retention policy for raw readings are a Phase-4 prerequisite (the server copy is the system of record; the edge log is a buffer).

---

## Phase 5: Semi-autonomous decision system

**Goal:** The system makes and explains decisions beyond fixed rules. The user shifts from operator to **approver** — supervised autonomy.

**System can:**

- Propose and, within bounds, enact non-trivial decisions: mid-cultivation strategy shifts, disease/pest/deficiency detection from images, re-prioritizing optimization goals, pre-empting predicted problems.
- Operate on confidence thresholds: high-confidence → act; low-confidence → ask.
- Act on heat-wave forecasts autonomously: pre-cool via preemptive irrigation, shading, and forced ventilation ahead of the spike.
- Explain the "why" of every decision.

**User still must:** Approve consequential or low-confidence decisions, set the goal and guardrails, handle physical exceptions. Reviews reports rather than driving.

**Key risks / unknowns:**

- Trust calibration — when to act vs. ask; honest confidence estimation.
- Liability of an autonomous action that damages a crop.
- Out-of-distribution situations the system has never seen; human override must always exist.

---

## Phase 6: Fully autonomous greenhouse

**Goal:** The vision. The system owns the crop end-to-end against a chosen goal.

**System can:**

- Run a full cultivation cycle autonomously; self-diagnose and self-correct.
- Manage water/energy/nutrient resources; continuously optimize across cultivations.
- Escalate **only** true exceptions (hardware failure, refill needed, genuine human decision).
- Generalize across cultivation methods (greenhouse, hydroponics, aquaponics, vertical).

**User still must:** Plant, harvest, refill consumables, inspect reports, make high-level/strategic decisions — exactly the Success Definition in `knowledge.md`.

**Key risks / unknowns:**

- Rare-but-catastrophic unattended failures ruin an entire crop.
- Long-horizon reliability; security/safety of an unattended physical system; regulatory/liability exposure.
- The "last 10%" of edge cases is where nearly all the effort lives.

---

## Strategist's notes (read before committing to the sequence)

1. **Two axes are hiding in these seven phases.** Phases 1–2 advance *control* autonomy; Phases 3–4 advance *knowledge/learning*; Phases 5–6 fuse them. Naming this matters because Phase 3 (profiles) can proceed **partly in parallel** with Phase 2 rather than strictly after it.

2. **Safety, failsafe, and observability are cross-cutting, not a phase.** A failsafe gap tolerated at Phase 2 becomes a whole-crop loss at Phase 6. Build them at every rung. The same holds for gates: an automated gate running both test suites plus the schema contract test (today the local `check.ps1`; remote CI if contributors appear) is itself a safety mechanism — every drift found in review recurred exactly where no gate existed.

3. **Start capturing labeled outcomes before Phase 4.** The Digital Twin flywheel is the real moat, but it's worthless without ground-truth harvest data. Log outcomes even during the manual phases so Phase 4 doesn't start from N=0.

4. **From Phase 5 on, the gating constraint is trust, not technology.** Explainability and honest confidence calibration are product features, not polish.

5. **Possible reprioritization to challenge:** Phase 3 delivers the single biggest drop in "user needs agronomy knowledge." If early adoption is the goal, there's a case for pulling a thin slice of Crop Profiles forward, ahead of full sensor-automation maturity.

6. **Infrastructure scales on triggers, not dates.** The SQLite→Postgres migration decision (plus an audit of the in-memory SQLite workarounds noted in server code comments — "swap the provider = one line" is not enough) is triggered by the first real multi-greenhouse need (DEC-006). Auth is likewise trigger-bound (DEC-007: W-control or any exposure beyond the LAN).
