# SSGreenhouse — Subsystem Architecture

Version: 0.2

Guiding principle: subsystem boundaries follow **change cadence, failure isolation, and data-flow direction** — not org-chart neatness. Commands flow top-down; truth (sensor data, history) flows bottom-up. All judgment is concentrated in one layer so the physical actuation domains stay dumb and safe.

---

## Logical boundaries

```
┌──────────────────────────────────────────────────────────┐
│                 User Interaction Layer                     │  plant / harvest / approve / inspect
└───────────────▲──────────────────────────┬────────────────┘
                │ reports, alerts, approvals │ goals, profile choice, overrides
┌───────────────┴──────────────────────────▼────────────────┐
│              Crop Intelligence Layer  (the brain)          │  decisions + explanations
│      reads: live state + Crop Profile + Twin history       │
└──────▲───────────────────────────────────────┬────────────┘
       │ full history                            │ desired setpoints (per domain)
       │                                         ▼
┌──────┴─────────────┐          ┌───────────────────────────────────┐
│ Data & History     │          │  Control Orchestration / Arbiter  │  resolves conflicts, sequences
│ (Digital Twin)     │◄─────────┤  (cross-domain coordinator)       │
└──────▲─────────────┘  events  └────┬──────────────┬──────────────┬┘
       │                             ▼              ▼              ▼
       │                      ┌──────────┐  ┌────────────┐  ┌────────────┐
       │                      │ Climate  │  │ Irrigation │  │  Nutrient  │  domain controllers
       │                      └────┬─────┘  └─────┬──────┘  └─────┬──────┘
       │                           └──────────────┼───────────────┘
       │                                          ▼
┌──────┴───────────┐  budget   ┌────────────────────────────────────┐
│ Energy Mgmt      │◄─────────►│  Device Gateway Layer               │  sensors + actuators
└──────────────────┘           │  (single hardware boundary)         │
                               └──────────────────┬─────────────────┘
                                                  ▼  physical hardware
┌────────────────────────────────────────────────────────────────────┐
│  Safety & Failsafe Guardian  on edge — cross-cutting, can veto       │
│  any command from Intelligence down; owns hard interlocks            │
└────────────────────────────────────────────────────────────────────┘
```

---

## Physical topology & data flow (implemented today)

The picture above is the **target**. What exists today (roadmap Phase 0→1) is deployed as
two processes per **DEC-004** — reflexes on the edge, memory and reasoning on the server —
plus the browser:

```
Raspberry Pi / dev machine — greenhouse-edge/  (Python 3.11+, stdlib-only until DEC-005 hardware)
  ControlLoop tick:  read → decide → safety (veto / force-close / latch) → act → log
  local Digital Twin: SQLite, append-only, WAL — doubles as the publish outbox
        │
        │  BackgroundPublisher (own thread): ships batches past the watermark via
        │  REST POST /api/telemetry/events; at-least-once — the watermark advances
        │  only on a confirmed 200. Server down ⇒ events buffer locally, the
        │  control loop never stalls.  (MQTT planned behind the same seam.)
        ▼
.NET 10 server — greenhouse-server/  (one process)
  ingest:  validate each event → command events get a Guardian pre-check verdict → append
  store:   SQLite via EF Core — events (append-only) + crop_profiles,
           sensor_metadata, safety_rules
  read:    REST API (cultivations, profiles, sensors, safety rules, health)
        ▲                                      │
        │  server→edge commands: NONE yet      ▼
        │  (W-control, planned — until then   Blazor dashboard (co-hosted, same origin):
        │  the dashboard is read-only and     GreenhouseApiClient calls the server's own
        │  the edge is fully autonomous)      REST API (self-HTTP seam, kept for a future
                                              WASM split); UI reaches the browser over the
                                              Blazor SignalR circuit
```

One tick, end to end:

1. **Sense/decide/act (edge).** One sensor poll may return many metrics (DEC-005); the rule
   and the Guardian act on soil moisture; *everything* is appended to the local Twin as
   typed events (`reading`, `decision`, `safety_event`, `command`, `command_result`).
2. **Publish (edge, background thread).** Unsent events are simply rows past the watermark;
   a failed POST leaves the watermark in place and the same batch retries next cycle.
3. **Ingest (server).** Per-event validation, then append to `events`; dedup is planned —
   until then delivery is at-least-once and duplicates are possible in a narrow crash window.
4. **Read (dashboard).** Summary/health/history endpoints aggregate from the store; the
   dashboard refreshes on a ~10 s timer and pushes DOM updates to the browser via SignalR.

Subsystem status (target descriptions follow below):

| Logical subsystem | Status today | Lives in |
|---|---|---|
| Device Gateway | seams + sim devices + hardware-free RS485 driver; multi-metric reads | edge `greenhouse/devices/` |
| Irrigation | first closed loop (threshold + hysteresis) | edge `greenhouse/control/` |
| Safety Guardian | edge: authoritative, latching, tested · server: command pre-validation (rescope to W-control tracked in ToDo) | edge `control/safety.py` · server `SafetyGuardianService` |
| Data & History (Twin) | edge local log + server store over one wire contract (`docs/twin-schema.md`) | edge `greenhouse/twin/` · server `Data/`, `Domain/` |
| Crop Profile Mgmt | early: versioned CRUD + REST API | server `CropProfileService` |
| User Interaction | read-only dashboard (status, Twin feed, profiles, sensors, alerts), PL/EN, PWA shell | server `Components/` |
| Climate · Nutrient · Arbiter · Intelligence · Energy | not built — Phase 2+ (the Arbiter becomes mandatory with the second loop) | — |

### Communication contracts

| Link | Today | Contract / notes | Next |
|---|---|---|---|
| Edge → server | REST batch POST, outbox + watermark, at-least-once | `docs/twin-schema.md` — camelCase envelope, nested JSON payload; **the** wire contract | MQTT into the same persistence path; server-side dedup ⇒ exactly-once |
| Server → edge | none | edge autonomous; dashboard read-only | W-control: best-effort commands/goals, edge keeps final authority; auth arrives with it (DEC-007) |
| Server ↔ DB | EF Core → SQLite, `EnsureCreated()` | entities: `TwinEvent`, `CropProfile`, `SensorMetadata`, `SafetyRule` | EF migrations before real data; Postgres at multi-greenhouse (audit the in-memory SQLite workarounds first) |
| Dashboard → server | typed `HttpClient` self-calls, same origin | single-constructor response DTOs (System.Text.Json) | `IGreenhouseApi` split at auth: in-process for Server render, bearer HTTP for WASM |
| Dashboard → browser | Blazor Server SignalR circuit; components poll on a ~10 s `PeriodicTimer` | — | selected components to WASM/PWA (plan W6); Web Push for safety events |

### Failure modes & recovery

Reliability posture: **the edge fails safe (hardware first, software second), the server
copy of the Twin is the durable backup, and every failure path must be observable.**
Rows marked ⚠ are open gaps with tasks in `ToDo.md`.

| Failure | Behavior today | Mechanism (target) |
|---|---|---|
| Network / server down | outbox buffers, loop unaffected; dashboard flags edge silence | MQTT behind the same transport seam; alert on prolonged silence (Phase 2) |
| Edge crash / Pi restart | ⚠ in-memory state lost (fault latch, daily water budget); physical valve state unknown | safe boot: force-close actuators, reload latch + budget from the Twin; systemd auto-restart |
| Loop hang (not crash) | ⚠ nothing detects it | Pi hardware watchdog (`/dev/watchdog` + systemd `WatchdogSec`) fed by a loop heartbeat |
| Power loss | ⚠ undefined on hardware | normally-closed valves + hardware interlocks (float switch) — safe with no software running at all |
| SD card death | ⚠ local Twin lost | the server copy is the backup (outbox replication): only the unpublished tail is at risk; minimize writes, monitor undervoltage/disk, local retention |
| Bad sensor readings | drivers tag quality (`ok`/`stale`/`fault`); ⚠ the loop acts on the value regardless, on a single reading | `fault` ⇒ safe state; plausibility range + spike filter before actuation; Phase-2 drift detection |
| Valve stuck closed / dry line / dead pump | no-rise interlock force-closes and latches a fault (tested) | flow-sensor confirmation + hardware dry-run cutoff |
| Valve / relay welded open | ⚠ undetected — interlocks only watch the "commanded open" direction | inverse interlock: moisture rising / flow > 0 while commanded **closed** ⇒ alarm |
| Publisher thread error | ⚠ a non-transport exception kills the thread silently; backlog grows unnoticed | catch-all in the thread + backlog metric + alert |
| Server crash / DB fault | edge unaffected (buffers); global exception handler; health endpoints expose ingest recency | EF migrations + documented backup/restore of the server Twin |

---

## The subsystems

### 1. Device Gateway Layer

- **Responsibility:** The single boundary that talks to physical hardware — both directions. Ingest sensor readings and dispatch actuator commands. Protocol translation, device identity, health/heartbeat, offline buffering, command acknowledgement.
- **Inputs:** Raw sensor signals; actuator commands from domain controllers.
- **Outputs:** Normalized, timestamped, quality-tagged readings; command ack/failure status.
- **Depends on:** Nothing above it (it is the floor).
- **Why it exists:** Isolates the entire platform from hardware/protocol churn. The original "Sensor Network Layer" only covered inputs — actuator commands need the *same* abstraction (identity, offline handling, ack), so it was widened to cover both. Splitting sensing and actuation into two hardware layers would duplicate connectivity and health logic. DRY.
- **Identity contract:** one physical device (e.g. the 7-in-1 RS485 probe, DEC-005) emits many *named metrics*. Device id (registry, e.g. `temp-01`) and metric name (`reading.sensor`, e.g. `soil_temperature` — see `docs/twin-schema.md`) are two different namespaces; never compare one against the other.

### 2. Climate Control System

- **Responsibility:** Maintain the air/light environment — temperature, humidity, CO₂, ventilation, supplemental lighting, **and active cooling (automatic shading + forced ventilation)** — against target setpoints. Under intensifying heat waves, cooling ranks with heating, not below it.
- **Inputs:** Environmental setpoints (from the Arbiter); climate sensor readings; energy budget.
- **Outputs:** Actuator commands (vents, heater, fans, lights); achieved-vs-target status.
- **Depends on:** Device Gateway, Control Orchestration, Energy Management, Safety Guardian.
- **Why it exists:** A cohesive physical domain with its own actuators and control loops. Kept separate because its failure modes and cadence differ from water/nutrients.

### 3. Irrigation System

- **Responsibility:** Deliver water — volume, timing, zone targeting — to hit moisture/water-strategy targets.
- **Inputs:** Irrigation setpoints; soil/substrate moisture, flow, tank level; energy/water budget.
- **Outputs:** Pump/valve commands; delivered-volume and fault status.
- **Depends on:** Device Gateway, Control Orchestration, Safety Guardian.
- **Why it exists:** Distinct actuators (pumps, valves) and a distinct catastrophic failure mode (flooding / dry-run) that warrants its own guardrails.

### 4. Nutrient Management System

- **Responsibility:** Dose nutrients and manage solution chemistry (EC/pH), typically injected into the water line (fertigation).
- **Inputs:** Nutrition strategy targets; EC/pH sensors; reservoir/stock levels.
- **Outputs:** Dosing commands; mix status; consumable-low signals.
- **Depends on:** Irrigation (shares the physical water loop), Device Gateway, Control Orchestration, Safety Guardian.
- **Why it exists:** Nutrient logic (chemistry, ratios, drift) is genuinely different from "move water." But it shares hardware with Irrigation, so treat these two as instances of a common *Resource Delivery* pattern, not unrelated silos (see consolidation notes).

### 5. Crop Intelligence Layer

- **Responsibility:** The brain. Turn live state + the active Crop Profile + Digital Twin history into decisions: setpoints per growth stage, anomaly detection, predictions, and profile-improvement recommendations. Every consequential decision carries an explanation. Includes heat-wave prediction (Twin history + weather forecast) that drives preemptive irrigation for evaporative cooling, plus proactive shading/ventilation.
- **Inputs:** Normalized state; active Crop Profile; Twin history; user goal/guardrails.
- **Outputs:** Desired setpoints (to the Arbiter, not directly to actuators); recommendations, alerts, explanations (to the user); observations (to the Twin).
- **Depends on:** Data & History, Crop Profile Management, Device Gateway (read-only state).
- **Why it exists:** Concentrates all judgment in one place so the actuation domains stay dumb and safe. Isolating "the thinking" is what lets the platform evolve from rules → learned models without touching the physical layers.

### 6. Energy Management System

- **Responsibility:** Track and allocate energy (and generation, if off-grid/solar); expose budgets and shift discretionary loads to cheap/available windows.
- **Inputs:** Power draw, generation, storage state, tariff/availability; requested loads from domain controllers.
- **Outputs:** Energy budgets/permissions; deferral signals; consumption history.
- **Depends on:** Device Gateway, Data & History.
- **Why it exists:** "Self-sufficient" is in the product's name — energy autonomy is a long-term first-class concern. But it can start thin (a policy the Arbiter consults) and grow into a full subsystem only when generation/storage enters the picture.

### 7. Data & History System (Digital Twin)

- **Responsibility:** The system of record and the learning flywheel. Persist per-cultivation sensor history, images, events, interventions, predictions, and harvest outcomes. Serve history to Intelligence and reports to the user.
- **Inputs:** Everything — readings, decisions, events, user-logged harvest/quality ground truth.
- **Outputs:** Query-able history; datasets for learning; report data.
- **Depends on:** Nothing above it functionally (it is a sink/source; everything writes to it).
- **Why it exists:** Optimization across cultivations is impossible without durable, labeled history. This is the moat — protect its schema. Protecting it means an enforced cross-language contract test (edge ⇄ server, `docs/twin-schema.md`), not prose — and *every* producer, including dev seeds and simulators, emits exactly the contract shape; a second "dev dialect" becomes a product bug.

### 8. User Interaction Layer

- **Responsibility:** The human's window and controls — select profile/goal, plant/harvest logging, review reports and explanations, approve low-confidence decisions, override.
- **Inputs:** Reports, alerts, decision-approval requests.
- **Outputs:** Goals, profile selection, approvals, manual overrides, harvest/quality data.
- **Depends on:** Crop Intelligence, Data & History, Crop Profile Management.
- **Why it exists:** Concentrates all human-facing concerns so the autonomy core has one clean interface to "the human," regardless of surface (web/app/voice).

---

## Coordination & cross-cutting subsystems (added in design review)

### A. Control Orchestration / Setpoint Arbiter — high priority

- **Responsibility:** Sit between the brain and the domain controllers. Take desired setpoints from Intelligence, resolve cross-domain conflicts (irrigation raises humidity while climate is dehumidifying; lighting adds heat the vents must clear), sequence actions, and enforce energy budgets.
- **Inputs:** Desired setpoints from Intelligence; energy budgets; current domain states.
- **Outputs:** Arbitrated, sequenced setpoints to each domain controller.
- **Depends on:** Crop Intelligence, Energy Management, the domain controllers, Safety Guardian.
- **Why it exists:** The first architecture cut had one brain and three independent actuation domains with no coordinator — so they would fight each other. This is the single most important structural gap. Without it, "autonomous" means "three controllers oscillating."

### B. Safety & Failsafe Guardian — highest priority

- **Responsibility:** Cross-cutting authority that owns hard interlocks (no dry-run pump, no overheat, freeze protection) and can veto or override any command. Defines safe-state behavior on sensor loss or connectivity loss.
- **Inputs:** Raw/normalized sensor state; every outbound command (for veto).
- **Outputs:** Allow/veto verdicts; forced safe-state commands; safety events to the Twin.
- **Depends on:** Device Gateway (read + emergency actuation).
- **Why it exists:** An unattended system that can physically harm a whole crop needs a guardian that is simpler and more trusted than the intelligence it polices. Never bury this inside the domain controllers — a single independent guardian is auditable; scattered checks are not.
- **Placement (DEC-004):** the authoritative Guardian lives on the edge. A server-side counterpart may *pre-validate outbound (server→edge) commands* and observe/alert on history — but verdicts on telemetry describing actions the edge already took are meaningless, and server metadata (e.g. verdicts) must never be spliced into stored event payloads.

### C. Crop Profile Management — medium priority

- **Responsibility:** Author, version, validate, and store Crop Profiles (the recipes). Distinct from the Intelligence that consumes them.
- **Inputs:** New/edited profiles; profile-improvement recommendations from Intelligence.
- **Outputs:** Validated, versioned profiles; the active profile for a cultivation.
- **Depends on:** Data & History.
- **Why it exists:** Profiles are a core concept in the project docs but had no home in the first cut. Storage/versioning/provenance of a recipe is a different concern from runtime decision-making, and profiles are shared/reused across cultivations.

*Optional, deferrable:* an Escalation/Notification concern (deciding when the system MUST reach a human) can start as a slice of the User Interaction Layer and only graduate to its own subsystem if escalation logic gets rich.

---

## Over-engineering / consolidation calls

1. **Climate / Irrigation / Nutrient are three domains of one pattern.** Don't build them as three unrelated silos. They all "read a target → drive actuators → report achieved," governed by the Arbiter and policed by the Guardian. Define that pattern once; the three are instances. Nutrient especially shares Irrigation's physical water loop (fertigation) — keep the logic separate, share the hardware path.

2. **Energy Management: start as policy, not platform.** At MVP it is "don't stack heater + lights at peak," which is a rule the Arbiter can hold. Promote it to a full subsystem only when generation/storage (solar, battery) actually exist. Building the full version first spends an innovation token you don't need yet.

3. **Sensor Network Layer was too narrow, not too broad** — widened into the Device Gateway rather than cutting anything. The actuator command path had no owner; that was a hidden gap, not redundancy.

**Net set:** Device Gateway, Climate, Irrigation, Nutrient, Crop Intelligence, Energy, Digital Twin, User Interaction — plus the **Arbiter** and **Safety Guardian** (the two real gaps) and **Crop Profile Management**. Energy stays thin until generation exists.

---

## Key architectural decisions

Normative record: [`project.md`](project.md) → *Current Decisions* (full rationale there;
DEC-007 details in `web-dashboard-plan.md` §13). Their impact on this document:

- **DEC-001/002/003** — the ontology this architecture serves: the system owns the
  cultivation; the Crop Profile is the primary entity; every cultivation owns a Digital Twin.
- **DEC-004** — the deployment boundary in the topology above: control loop + Guardian on
  the edge, memory/intelligence on the server; telemetry up, commands down best-effort.
  Reflexes never live on the server.
- **DEC-005** — the Device Gateway's read side is multi-metric from one physical device
  (RS485 7-in-1 probe); nutrient signals (pH/EC/NPK) arrive already in Phase 1, so the Twin
  schema handles them from the start.
- **DEC-006** — spatial model: greenhouse → row = cultivation; adds a `Greenhouse` entity
  server-side first (ontology change), rich visual editor later.
- **DEC-007** — no authentication until the server→edge command path (W-control); dashboard
  and ingest stay open during LAN-only development.

---

## Extension seams (built-in growth points)

Each seam exists so the next phase lands without touching what already works:

- **`Sensor` / `Actuator` ABCs (edge)** — real GPIO/Modbus drivers replace the sims; loop
  and Guardian unchanged.
- **`Sensor.read() → list[Reading]`** — one device, many metrics (DEC-005); Nutrient and
  Climate consume new metrics with no loop changes.
- **`Transport` ABC (edge)** — `MqttTransport` slots under the unchanged publisher; the
  outbox watermark is per-destination (`sync_state.name`), so multiple sinks are possible.
- **Append-only `events` + opaque JSON payload** — new event types/keys are additive-only
  (`docs/twin-schema.md`, evolution rules 1–4).
- **`GreenhouseApiClient` over HTTP** — the seam that survives the WASM/PWA split;
  `IGreenhouseApi` in-process/bearer split planned together with auth (DEC-007).
- **Blazor Web App render modes** — per-component Server → WASM switch (plan W6) without
  rewriting components.
- **Crop Profile strategies as versioned JSON blobs** — Phase-3 growth-stage logic evolves
  without schema churn.
- **EF Core provider** — SQLite → Postgres is possible, gated on auditing the in-memory
  SQLite workarounds noted in code comments (see ToDo, future phases).
