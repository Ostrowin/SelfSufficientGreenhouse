# SSGreenhouse Knowledge Base

Version: 0.1

---

# Mission

Enable autonomous food production by minimizing human effort while maximizing crop quality and productivity.

---

# Vision

The user should focus only on planting, harvesting and making conscious decisions.

The system is responsible for everything else.

---

# Core Principles

- The system is responsible for the crop, not the user.
- Automation is more valuable than remote control.
- Every automation should reduce human work.
- Knowledge is more valuable than hardware.
- Every cultivation pins one Crop Profile; a single species may have many profiles (per strategy).
- Every cultivation has its own Digital Twin.
- The system continuously learns from crop history.
- Cooling matters as much as heating: under heat waves, shading and forced ventilation defend the crop, and irrigation can pre-cool it (evaporative cooling).
- A schema contract not enforced by a test is a suggestion — dev seeds and simulators must speak the production schema, or consumers get trained on fiction.
- History is append-only: ingest never mutates or enriches stored event payloads; server metadata lives beside the event, not inside it.
- Timestamps are load-bearing: one format (UTC, offset-aware) across edge and server — ordering, daily limits, and staleness all depend on it.
- Fail safe on boot: a restart or power cut must end in a safe state — actuators closed, latched faults and daily limits reloaded; hardware (normally-closed valves, interlocks) stays safe with no software running at all.
- SD cards die: the server's Twin copy is the edge's backup — only the unpublished tail is ever at risk; keep local writes lean.
- Never actuate on a single reading — plausibility-check and filter before moving hardware.
- Every failure path must be observable: a silently dead background thread or a swallowed exception is worse than a crash.

---

# Core Concepts

## Crop Profile

A reusable cultivation recipe describing how a crop should be managed.

A Crop Profile defines:

- environmental targets
- watering strategy
- nutrition strategy
- optimization goal
- AI recommendations

---

## Digital Twin

Every cultivation has its own digital representation.

The Digital Twin stores:

- sensor history
- photos
- decisions
- events
- predictions
- harvest results

The Digital Twin is the source for future optimization.

---

# Success Definition

The system should eventually allow the user to only:

- plant
- harvest
- refill consumables
- inspect reports