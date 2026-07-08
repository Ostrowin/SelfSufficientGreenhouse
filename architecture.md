# SSGreenhouse — Subsystem Architecture

Version: 0.1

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
│ (Digital Twin)     │◄─────────┤  (added — was missing)            │
└──────▲─────────────┘  events  └────┬──────────────┬──────────────┬┘
       │                             ▼              ▼              ▼
       │                      ┌──────────┐  ┌────────────┐  ┌────────────┐
       │                      │ Climate  │  │ Irrigation │  │  Nutrient  │  domain controllers
       │                      └────┬─────┘  └─────┬──────┘  └─────┬──────┘
       │                           └──────────────┼───────────────┘
       │                                          ▼
┌──────┴───────────┐  budget   ┌────────────────────────────────────┐
│ Energy Mgmt      │◄─────────►│  Device Gateway Layer               │  sensors + actuators
└──────────────────┘           │  (was: Sensor Network Layer)        │
                               └──────────────────┬─────────────────┘
                                                  ▼  physical hardware
┌────────────────────────────────────────────────────────────────────┐
│  Safety & Failsafe Guardian  (added) — cross-cutting, can veto       │
│  any command from Intelligence down; owns hard interlocks            │
└────────────────────────────────────────────────────────────────────┘
```

---

## The subsystems

### 1. Device Gateway Layer *(refined from "Sensor Network Layer")*

- **Responsibility:** The single boundary that talks to physical hardware — both directions. Ingest sensor readings and dispatch actuator commands. Protocol translation, device identity, health/heartbeat, offline buffering, command acknowledgement.
- **Inputs:** Raw sensor signals; actuator commands from domain controllers.
- **Outputs:** Normalized, timestamped, quality-tagged readings; command ack/failure status.
- **Depends on:** Nothing above it (it is the floor).
- **Why it exists:** Isolates the entire platform from hardware/protocol churn. The original "Sensor Network Layer" only covered inputs — actuator commands need the *same* abstraction (identity, offline handling, ack), so it was widened to cover both. Splitting sensing and actuation into two hardware layers would duplicate connectivity and health logic. DRY.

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
- **Why it exists:** Optimization across cultivations is impossible without durable, labeled history. This is the moat — protect its schema.

### 8. User Interaction Layer

- **Responsibility:** The human's window and controls — select profile/goal, plant/harvest logging, review reports and explanations, approve low-confidence decisions, override.
- **Inputs:** Reports, alerts, decision-approval requests.
- **Outputs:** Goals, profile selection, approvals, manual overrides, harvest/quality data.
- **Depends on:** Crop Intelligence, Data & History, Crop Profile Management.
- **Why it exists:** Concentrates all human-facing concerns so the autonomy core has one clean interface to "the human," regardless of surface (web/app/voice).

---

## Added subsystems (gaps in the original list)

### A. Control Orchestration / Setpoint Arbiter — high priority

- **Responsibility:** Sit between the brain and the domain controllers. Take desired setpoints from Intelligence, resolve cross-domain conflicts (irrigation raises humidity while climate is dehumidifying; lighting adds heat the vents must clear), sequence actions, and enforce energy budgets.
- **Inputs:** Desired setpoints from Intelligence; energy budgets; current domain states.
- **Outputs:** Arbitrated, sequenced setpoints to each domain controller.
- **Depends on:** Crop Intelligence, Energy Management, the domain controllers, Safety Guardian.
- **Why it exists:** The original list has one brain and three independent actuation domains with no coordinator — so they would fight each other. This is the single most important structural gap. Without it, "autonomous" means "three controllers oscillating."

### B. Safety & Failsafe Guardian — highest priority

- **Responsibility:** Cross-cutting authority that owns hard interlocks (no dry-run pump, no overheat, freeze protection) and can veto or override any command. Defines safe-state behavior on sensor loss or connectivity loss.
- **Inputs:** Raw/normalized sensor state; every outbound command (for veto).
- **Outputs:** Allow/veto verdicts; forced safe-state commands; safety events to the Twin.
- **Depends on:** Device Gateway (read + emergency actuation).
- **Why it exists:** An unattended system that can physically harm a whole crop needs a guardian that is simpler and more trusted than the intelligence it polices. Never bury this inside the domain controllers — a single independent guardian is auditable; scattered checks are not.

### C. Crop Profile Management — medium priority

- **Responsibility:** Author, version, validate, and store Crop Profiles (the recipes). Distinct from the Intelligence that consumes them.
- **Inputs:** New/edited profiles; profile-improvement recommendations from Intelligence.
- **Outputs:** Validated, versioned profiles; the active profile for a cultivation.
- **Depends on:** Data & History.
- **Why it exists:** Profiles are a core concept in the project docs but had no home in the list. Storage/versioning/provenance of a recipe is a different concern from runtime decision-making, and profiles are shared/reused across cultivations.

*Optional, deferrable:* an Escalation/Notification concern (deciding when the system MUST reach a human) can start as a slice of the User Interaction Layer and only graduate to its own subsystem if escalation logic gets rich.

---

## Over-engineering / consolidation calls

1. **Climate / Irrigation / Nutrient are three domains of one pattern.** Don't build them as three unrelated silos. They all "read a target → drive actuators → report achieved," governed by the Arbiter and policed by the Guardian. Define that pattern once; the three are instances. Nutrient especially shares Irrigation's physical water loop (fertigation) — keep the logic separate, share the hardware path.

2. **Energy Management: start as policy, not platform.** At MVP it is "don't stack heater + lights at peak," which is a rule the Arbiter can hold. Promote it to a full subsystem only when generation/storage (solar, battery) actually exist. Building the full version first spends an innovation token you don't need yet.

3. **Sensor Network Layer was too narrow, not too broad** — widened into the Device Gateway rather than cutting anything. The actuator command path had no owner; that was a hidden gap, not redundancy.

**Net set:** Device Gateway, Climate, Irrigation, Nutrient, Crop Intelligence, Energy, Digital Twin, User Interaction — plus the **Arbiter** and **Safety Guardian** (the two real gaps) and **Crop Profile Management**. Energy stays thin until generation exists.
