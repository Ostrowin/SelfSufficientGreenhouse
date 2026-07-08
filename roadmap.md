# SSGreenhouse — Autonomy Roadmap

Version: 0.1

Organizing principle: each phase is a **rung on the autonomy ladder**, not a feature bucket. The test for every phase is the Golden Rule from `project.md`: *does it reduce the work required from the user?* User workload should fall monotonically from Phase 0 → 6.

---

## Phase 0: Foundation

**Goal:** Establish the data backbone and device connectivity. Nothing agronomic is automated yet — this phase earns the right to automate later.

**System can:**

- Model the core ontology: greenhouse, cultivation, crop, device, sensor, actuator, event.
- Ingest and store sensor readings as history; render current state.
- Identify/authenticate devices and users.

**User still must:** Everything agronomic and operational — install and calibrate hardware, decide, schedule, and act entirely by hand. The system is a system-of-record, not an assistant.

**Key risks / unknowns:**

- Getting the data model wrong here is the most expensive mistake in the whole roadmap — the Digital Twin (Phase 4) is only as good as the schema decided now.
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

**User still must:** Decide **what** to do and **when**. This is a reliable hand, not a brain — the user supplies all judgment.

**Key risks / unknowns:**

- Actuator safety: a stuck valve floods a crop unattended.
- State desync: command issued while device offline; command idempotency.
- Defined failsafe behavior on connectivity loss.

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

2. **Safety, failsafe, and observability are cross-cutting, not a phase.** A failsafe gap tolerated at Phase 2 becomes a whole-crop loss at Phase 6. Build them at every rung.

3. **Start capturing labeled outcomes before Phase 4.** The Digital Twin flywheel is the real moat, but it's worthless without ground-truth harvest data. Log outcomes even during the manual phases so Phase 4 doesn't start from N=0.

4. **From Phase 5 on, the gating constraint is trust, not technology.** Explainability and honest confidence calibration are product features, not polish.

5. **Possible reprioritization to challenge:** Phase 3 delivers the single biggest drop in "user needs agronomy knowledge." If early adoption is the goal, there's a case for pulling a thin slice of Crop Profiles forward, ahead of full sensor-automation maturity.
