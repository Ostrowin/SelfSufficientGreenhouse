# SSGreenhouse

Version: 0.3

---

# AI Contributor Guidelines

This document is the single source of truth for the project.

Every AI contributor should follow these principles:

* Challenge assumptions instead of blindly implementing them.
* Prefer simpler solutions when they achieve the same outcome.
* Optimize for user value, not technical elegance.
* Do not introduce unnecessary complexity.
* Keep the project modular and easy to evolve.
* When requirements are unclear, ask questions before implementing.
* Propose alternative solutions when appropriate.
* Every major architectural decision should have a clear justification.
* Every feature should support the project's mission.
* Long-term maintainability is important, but avoid solving problems that do not yet exist.
* **Write code for the programmer who reads it next.** Obvious beats clever: explicit
  names, small units, one idea per function. Comment only where the code cannot speak
  for itself — physical constraints, protocol quirks, units, the "why" of a non-obvious
  choice. If following the code feels like solving a puzzle, simplify the code.

---

# Purpose

SSGreenhouse is an autonomous greenhouse management platform.

Its goal is to maximize healthy food production while minimizing human effort.

The long-term vision is that the user only needs to:

* Plant
* Harvest
* Refill consumables
* Review reports
* Make high-level decisions

Everything else should be automated whenever possible.

---

# Mission

Create the world's best autonomous cultivation platform.

The project is not about controlling hardware.

The project is about taking responsibility for cultivation.

---

# Core Philosophy

* The system is responsible for the crop.
* The user should not need agricultural knowledge to achieve excellent results.
* Automation is more valuable than remote control.
* Every feature should reduce the user's workload.
* The system should explain important decisions whenever possible.
* Knowledge is more valuable than hardware.
* Simplicity is preferred over complexity.
* Build only what provides measurable value.

---

# Success Criteria

A successful greenhouse should:

* Produce healthy crops.
* Require minimal manual work.
* Continuously optimize cultivation.
* Learn from previous cultivations.
* Help inexperienced users achieve expert-level results.

---

# Core Concepts

## Crop Profile

A Crop Profile is the primary entity of the platform.

A single plant species may have multiple Crop Profiles depending on the cultivation strategy.

Examples:

* Maximum Yield
* Organic
* Minimum Water Usage
* Maximum Flavor
* Fast Growth

Each Crop Profile may define:

* Environmental targets
* Irrigation strategy
* Nutrition strategy
* Lighting strategy
* Growth stages
* Optimization goals
* AI recommendations

---

## Digital Twin

Every cultivation owns its own Digital Twin.

The Digital Twin stores the complete cultivation history, including:

* Sensor history
* Images
* Environmental changes
* AI observations
* User interventions
* Harvest results
* Predictions

Its purpose is continuous optimization and learning.

---

# Optimization Goals

A Crop Profile may optimize one or more objectives:

* Maximum yield
* Maximum flavor
* Organic cultivation
* Minimum water usage
* Minimum energy consumption
* Maximum profitability
* Minimum user intervention

---

# Product Scope

The platform should eventually support:

* Greenhouses
* Hydroponics
* Aquaponics
* Vertical farming

Additional cultivation methods may be introduced over time.

---

# Artificial Intelligence

AI assists the user by:

* Monitoring cultivation
* Analyzing sensor data
* Analyzing images
* Detecting anomalies
* Predicting future issues
* Explaining recommendations
* Improving Crop Profiles over time

AI should always remain explainable whenever possible.

---

# Climate Resilience (heat waves)

Heat waves are intensifying. Cooling the greenhouse is as important as heating it — sometimes more.

- **Active cooling is first-class.** Automatic shading (blinds / shade nets) and forced ventilation rank alongside heaters, not below them.
- **Predictive pre-cooling.** From Phase 4/5, irrigation should anticipate heat waves from the Digital Twin plus weather forecast and water preemptively (evaporative cooling) before the sun scorches leaves — not just react after the temperature spikes.

---

# Golden Rule

Before introducing any new feature, always ask:

> Does this reduce the amount of work required from the user?

If the answer is no, reconsider the feature.

---

# Current Decisions

## DEC-001

The system is responsible for cultivation.

Status: Accepted

---

## DEC-002

Crop Profile is the primary entity of the platform.

Status: Accepted

---

## DEC-003

Every cultivation owns its own Digital Twin.

Status: Accepted

---

## DEC-004

Split responsibility between an autonomous edge and a central server.

- The **edge** (Raspberry Pi, Python) owns the closed control loop and the
  Safety Guardian. It reads sensors, actuates, and enforces hard interlocks. It
  must keep operating safely even when the network or server is unavailable.
- The **server** (.NET + SQL) is the memory and brain: it stores the Digital
  Twin, serves history/reports, and later hosts intelligence and the mobile
  backend. It never holds the greenhouse's reflexes.
- Transport: telemetry flows edge → server over MQTT (tolerant of intermittent
  connectivity); request/response (queries, commands, mobile) over REST.

Rationale: an unattended physical system must fail safe. If decisions lived on
the server, a network blip would stop the greenhouse from acting. This maps to
the Device Gateway / edge vs. Digital Twin + Intelligence boundary in
`architecture.md`.

Status: Accepted

---

## DEC-005

Soil analysis via a single digital RS485 (Modbus RTU) sensor, not a set of
analog probes behind an ADC.

- One 7-in-1 soil device delivers **moisture, temperature, pH, EC, and NPK
  (nitrogen / phosphorus / potassium)** over RS485 / Modbus RTU (USB-RS485
  adapter or a MAX485 / RS485 HAT on the Pi's UART).
- Consequences:
  1. **No ADC (ADS1115) needed** — the sensor is digital.
  2. **One physical device → many readings per tick.** The `Sensor` seam and the
     Digital Twin schema must handle multiple metrics from a single source
     (done: `Sensor.read()` returns a list of `Reading`s; the loop selects
     `soil_moisture` and records the rest to the Twin).
  3. **Nutrient data (pH/EC/NPK) arrives already in Phase 1**, earlier than the
     roadmap assumed (Phase 2/4). The Twin schema must accommodate it from the
     start — this is exactly the "most expensive mistake" flagged in Phase 0.
  4. The serial/Modbus transport needs third-party libraries (`pyserial` +
     `minimalmodbus`/`pymodbus`), which **breaks the edge's current
     "standard-library-only" property**. Accepted deliberately for user value
     over technical purity (see AI Contributor Guidelines).

Rationale: an all-in-one digital probe is simpler to wire and calibrate than
several analog probes plus an ADC, and it pulls the knowledge-rich soil
chemistry signals forward cheaply. It maps to the Device Gateway (read side) and
feeds both Irrigation and Nutrient Management in `architecture.md`.

Status: Proposed (target direction; hardware on the way)

---

## DEC-006

Spatial model: a greenhouse contains rows, and **a row IS a cultivation**.

- Hierarchy: **Greenhouse** (dimensions) → **Row / "rządek" = Cultivation**
  (dimensions/position, one crop, its own Crop Profile, its own Digital Twin, its
  own sensor). One vegetable = one row = one cultivation = all of its data in one
  place. Clean and self-contained.
- Reuses the existing model, doesn't invent a parallel one: a cultivation already
  owns a Twin (DEC-003) and pins a profile, and `SensorMetadata.LocationCultivationId`
  already links a sensor to a cultivation.
- Consequences: server gains a `Greenhouse` entity + row/cultivation spatial
  metadata; the dashboard's "greenhouse creator" edits this model, and the **same
  layout doubles as a live status map** (each row coloured by health/moisture).
- Scope (keep it simple): start **structural, not pixel-geometry**. Dimensions are
  optional metadata for now — nothing automates on them yet. Model + API on the
  server first (ontology change; Phase-0 schema risk), rich visual editor later.

Rationale: sensors/actuators are physical and located; per-row cultivations make
"assign a crop + profile + sensor to a place" natural and map straight onto the
Phase-0 ontology (greenhouse/cultivation/crop/device) and Phase-3 Crop Profiles.

Status: Accepted — step 1 implemented 2026-07-12 (server model `Greenhouse` +
`Cultivation`, REST API, profile↔cultivation pinning). Status map and the rich
visual editor come later, per the "structural before pixel-geometry" scope.

---

## DEC-007

Authentication is deferred until **W-control** — the first server→edge command
path. While the dashboard is read-only and the system runs LAN-only in
development, dashboard and ingest stay open; simple auth (login + password, one
account) plus HTTPS and authenticated ingest land together with the command
endpoint, because issuing commands — not reading history — is the real security
boundary.

Full rationale and the four invalidation triggers (exposure beyond LAN, command
endpoint, real hardware feeding learning data, uncontrolled devices on the
network): `web-dashboard-plan.md` §13.

Status: Accepted

---

## DEC-008

**RS485 / Modbus RTU is the project's standard sensor bus.** New environmental
sensors default to RS485 / Modbus RTU unless there is a concrete reason not to.

- Generalizes DEC-005 (which chose an RS485 soil probe) from a one-off into the
  default. First application beyond soil: a **RS485 air temperature + humidity
  sensor** (IP67), the Phase-2 climate input — bought to sit on the *same* bus as
  the soil probe rather than on a separate I2C bus (DHT22/SHT31 was the earlier
  Phase-2 assumption; superseded here).
- Why this is the standard, not just a repeat choice:
  1. **One bus, many devices.** RS485 is multi-drop — every sensor shares one
     USB-RS485 adapter / MAX485 HAT on the Pi's UART, each on its own slave
     address. No new hardware seam or GPIO pins per sensor.
  2. **One driver seam.** `ModbusSoilSensor` (`greenhouse/devices/sensor.py`) is
     already hardware-free: a `reader` callable → `{metric: value}`, then scaling
     and `quality` tagging. A new sensor is the same class with a different
     register map + slave address; the real `reader` (`minimalmodbus`) is shared.
  3. **The stdlib-only cost is already paid.** DEC-005 deliberately accepted
     `pyserial` + `minimalmodbus`; standardizing on RS485 adds no new dependency.
- Consequences / guardrails:
  - Each device needs a **distinct, configurable slave address** and its register
    map recorded in `config.json` (see ToDo Faza 1).
  - I2C / GPIO sensors are not forbidden — they are the exception, taken only when
    no suitable RS485 part exists, and must be justified against this decision.
  - The multi-metric `reading` schema (DEC-005 consequence #2) already covers
    multiple sensors; no schema change needed to add devices on the bus.

Rationale: a single wiring standard keeps the Device Gateway simple, testable, and
cheap to extend — adding a sensor becomes "new address + register map + config",
not "new interface." Consistent with `architecture.md`'s Device Gateway boundary
and the AI Contributor Guidelines (simplicity, build only what adds value).

Status: Accepted
