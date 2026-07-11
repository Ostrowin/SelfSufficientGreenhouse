# SSGreenhouse — Architecture Review

> **ARCHIVED 2026-07-11.** All actionable findings have been merged into the
> living docs: `ToDo.md` (tasks), `architecture.md`, `knowledge.md`, `roadmap.md`,
> `project.md` (DEC-007), `docs/twin-schema.md`, `web-dashboard-plan.md`. This
> snapshot is kept only for the detailed evidence (file/line references, bug
> mechanics) behind those entries — do not update it; update the living docs.

Version: 1.0
Date: 2026-07-11
Scope: full repository at commit `0a29f6a` (branch `main`)
Reviewer role: lead software architect
Assumed trajectory: long-term open-source **and** commercial IoT cultivation platform

---

## 0. Executive summary

SSGreenhouse is an early-stage (Phase 0/1) autonomous greenhouse platform with an unusually
strong documentation culture and a genuinely sound macro-architecture: an autonomous Python
edge that owns the control loop and safety interlocks, and a .NET server that owns memory
(the Digital Twin event log), the read API, and a co-hosted Blazor dashboard. The
edge/server split (DEC-004) is the right decision for an unattended physical system, and the
edge implementation is disciplined: append-only SQLite Twin, outbox publisher with watermark,
background publishing thread, latched safety faults, and targeted unit tests.

The single most serious finding is that the project has **already committed the exact
mistake its own roadmap calls "the most expensive mistake in the whole roadmap": the Twin
event schema has silently forked.** Three incompatible reading shapes coexist today
(`reading`/`sensor` on the edge and in the written contract, `sensor_reading`/`sensorId` in
the server's dev simulator/seed and throughout the dashboard, `sensor_id` in the unexposed
time-series service). As a consequence, the dashboard cannot render real edge telemetry, and
the server-side Safety Guardian's freeze/overheat rules cannot fire against *either* data
source, despite two prior "fix" commits. The contract document exists but nothing enforces it.

Secondary themes: a block of server services (time-series, parts of the safety rule engine)
that is unexposed, untested, and contains latent runtime bugs; missing open-source hygiene
(no LICENSE, no CI, no CONTRIBUTING); deliberate but time-boxed security debt (open ingest,
no auth — DEC-007); and a bilingual documentation set that is a real maintenance liability.

None of this is fatal, and most of it is cheap to fix *now*, at Phase 0/1 scale. The
recommendations in §16 are ordered accordingly.

---

## 1. What the system currently does

Today the system is a **simulated, single-cultivation irrigation controller with a
server-side system of record and a read-only web dashboard**:

- The **edge** (`greenhouse-edge/`, Python 3.11+, stdlib-only) runs a 7-day simulated
  cultivation: a soil-moisture model, a threshold-hysteresis irrigation rule, a Safety
  Guardian with three interlocks (max continuous runtime, no-moisture-rise → latched fault,
  max daily volume), and an append-only SQLite Digital Twin event log. With `--publish` it
  ships events to the server via an outbox/watermark publisher on a background thread.
  A `ModbusSoilSensor` driver (7-in-1 RS485 soil probe, DEC-005) exists behind an injected
  reader, hardware-free and unit-tested; no real GPIO/Modbus wiring yet.
- The **server** (`greenhouse-server/`, .NET 10 Minimal API + EF Core + SQLite) ingests
  event batches (`POST /api/telemetry/events`), validates `command` events through a
  server-side Safety Guardian, stores everything in one append-only `events` table, and
  serves history/summary/health/profile/sensor/safety-rule read APIs. Crop Profiles
  (versioned recipes), a sensor metadata registry, and safety rules exist as entities with
  CRUD endpoints. A dev-only `SensorSimulator` background service generates fake readings.
- The **dashboard** (Blazor Web App, Interactive Server, co-hosted in the server process)
  is read-only: system status cards, cultivation summary, Twin event feed with per-type
  renderers and a client-side SVG sparkline, profiles (list/detail/versions), sensor health,
  safety alerts. PL/EN localization, dark/light theme, PWA manifest + offline-shell service
  worker, and 53 bUnit/integration tests.

What it does **not** do yet: touch real hardware, receive commands from the server
(server→edge path does not exist), authenticate anyone, run under CI, or use MQTT (REST
only, MQTT is planned).

---

## 2. High-level architecture

```
┌────────────────────────────── Raspberry Pi (edge, Python) ──────────────────────────────┐
│                                                                                          │
│  Sensor (ABC) ──► ControlLoop.tick(): read → decide → safety → act → log                 │
│   ├ SimMoistureSensor            │                                                       │
│   └ ModbusSoilSensor (RS485)     ├── IrrigationRule (threshold + hysteresis)             │
│  Actuator (ABC)                  ├── SafetyGuardian (interlocks, veto, latched fault)    │
│   └ SimValve (fault-injectable)  └── EventLog (SQLite, append-only, WAL)  = local Twin   │
│                                          │                                               │
│                    BackgroundPublisher (thread) ── TwinPublisher (outbox/watermark)      │
│                                          │  RestTransport (stdlib urllib)                │
└──────────────────────────────────────────┼───────────────────────────────────────────────┘
                                           │  HTTP POST /api/telemetry/events (batch JSON)
                                           ▼
┌────────────────────────────── .NET 10 server (memory/brain) ─────────────────────────────┐
│  TelemetryEndpoints ─► SafetyGuardianService (command validation, verdict annotation)    │
│        │                        │                                                        │
│        ▼                        ▼                                                        │
│  TwinDbContext (EF Core + SQLite): events / crop_profiles / sensor_metadata / safety_rules│
│        ▲                                                                                 │
│  Read APIs: cultivations (events/summary), profiles, sensors, safety rules, health       │
│  Services: CropProfileService, SensorRegistryService, TimeSeriesQueryService (unexposed) │
│  Dev-only: SeedData + SensorSimulator (BackgroundService)                                │
│                                                                                          │
│  Co-hosted Blazor dashboard (Interactive Server) ── GreenhouseApiClient ──► own REST API │
│  (self-HTTP-call seam, kept for a future WASM/PWA split)                                 │
└──────────────────────────────────────────────────────────────────────────────────────────┘
```

Mapping to the target architecture in [architecture.md](../../architecture.md): the edge is
Device Gateway + one domain controller (Irrigation) + Safety Guardian; the server is Data &
History (Digital Twin) + Crop Profile Management + the beginnings of the read side of User
Interaction; the dashboard is the User Interaction Layer. The Arbiter, Crop Intelligence,
Energy Management, Climate, and Nutrient subsystems intentionally do not exist yet — that
matches the roadmap (they are Phase 2+), and the docs are honest about it.

---

## 3. Component responsibilities

### Edge (`greenhouse-edge/`)

| Component | File | Responsibility | Assessment |
|---|---|---|---|
| `ControlLoop` | `greenhouse/control/loop.py` | Sequence one tick: read → decide → safety → act → log. Owns no policy. | Clean; exactly as documented. Untested directly (its collaborators are). |
| `IrrigationRule` | `greenhouse/control/rule.py` | Deterministic hysteresis policy with human-readable reasons. | Good; explainability built in from day one. |
| `SafetyGuardian` | `greenhouse/control/safety.py` | Independent interlocks; can veto/force-close; latches faults requiring human intervention. | The best-designed class in the repo. Well-tested. Volume accounting is worst-case commanded flow (no flow sensor yet) — acceptable, documented in ToDo. |
| `Sensor`/`Actuator` seams | `greenhouse/devices/` | Hardware abstraction; multi-metric `read() -> list[Reading]`; quality tags (`ok`/`stale`/`fault`). | Correct seam for DEC-005. `ModbusSoilSensor` is hardware-free and testable via injected reader — good pattern. `stale` quality is defined but nothing emits it yet. |
| `EventLog` | `greenhouse/twin/event_log.py` | Append-only SQLite Twin; doubles as publish outbox via `sync_state` watermark. | Simple and correct. Commits per event (fine at 5-min ticks; revisit for faster loops). |
| `TwinPublisher` / `BackgroundPublisher` | `greenhouse/sync/publisher.py` | Outbox shipping, watermark advanced only on confirmed 200; background thread so publishing never blocks control. | Correct at-least-once semantics; well-tested including failure/recovery. |
| `RestTransport` | `greenhouse/sync/transport.py` | Pluggable transport (stdlib urllib); MQTT to slot in later. | Fine. All-or-nothing batch contract is clearly stated. |
| `run.py` / `report.py` / `config.json` | root | Wiring, simulation scenarios (incl. stuck-valve fault injection), Twin reporting. | Good demo ergonomics. **`run.py` deletes `twin.db` on every start** — right for a reproducible sim, a dangerous default to carry to real hardware. |

### Server (`greenhouse-server/`)

| Component | File | Responsibility | Assessment |
|---|---|---|---|
| `Program.cs` | | Host wiring: Serilog, EF (`EnsureCreated`), localization, global exception handler, endpoint groups, Blazor host, self-base-URL resolution. | Coherent. `EnsureCreated()` is acknowledged debt. Swagger UI is served from a CDN (dev-only, but still an external dependency). |
| `TwinEvent` + `TwinDbContext` | `Domain/`, `Data/` | Append-only event store mirroring the edge schema; plus profiles, sensor registry, safety rules; sensible indexes. | Good. `Ts` is a string column — see §11 timestamps. |
| `TelemetryEndpoints` | `Endpoints/` | Batch ingest; per-event validation; commands routed through the Safety Guardian and stored with an embedded `_verdict`. | Works, but semantics are muddled — see §9.2. Validation failures are silently dropped forever (see §13). |
| `SafetyGuardianService` | `Services/` | Seven hardcoded command rules + a partial DB-driven rule check; fail-safe default-veto on internal error; logs vetoes as `safety_event`s. | Fail-safe posture is right. But its sensor lookups cannot match any real data (§9.1), and the DB rule engine only understands `allowed_commands`, silently ignoring the seeded rule's `maxTemp` condition — the dashboard shows rules that enforce nothing. |
| `CropProfileService` + endpoints | | Versioned, immutable-history profile CRUD; soft-delete; JSON strategy blobs. | Reasonable Phase-3 head start. `ReplacedByProfileId = id` is a self-reference that carries no information. Strategy blobs are unvalidated free-form JSON. |
| `SensorRegistryService` + endpoints | | Device registry: identity, ranges, calibration, health, staleness. | Fine, but nothing updates `LastReadingUtc` from ingest — staleness is only meaningful for seeded data (§9.1). `IsReadingValidAsync` and range checks are never called by the ingest path. |
| `TimeSeriesQueryService` | `Services/` | History queries, rollups, latest-readings, anomaly detection. | **Unexposed, untested, and broken** — see §11. Registered in DI but no endpoint uses it. |
| `HealthEndpoints` | | Liveness + system status (event counts, sensor health, last ingest time). | Useful; drives the dashboard's edge-silence detection. Publicly leaks counts — flagged for the auth milestone (DEC-007). |
| `SeedData` + `SensorSimulator` | `Data/`, `Services/` | Dev-only demo data and a 30-second fake-reading generator. | **These write the wrong event shape** (`sensor_reading`/`sensorId`) and are the root of the schema fork (§9.1). |
| Dashboard (`Components/`, `Dashboard/`) | | Read-only UI; typed `GreenhouseApiClient` over HTTP against its own host; `ApiResponse<T>` tri-state error model; localization; PWA shell. | High quality for its stage; the "failure never impersonates good news" error-handling audit shows in the code. The self-HTTP-call seam is deliberate but has already cost two bugs and will 401 under cookie auth — the `IGreenhouseApi` split is correctly planned (DEC-007 §13). |

---

## 4. Data flow

1. **Sense/act (edge, every tick):** `Sensor.read()` returns 1..n `Reading`s → all logged as
   `reading` events → rule decides → `decision` logged → Guardian reviews (may veto or
   force-close; `safety_event`s logged) → valve actuated only on state change → `command` +
   `command_result` logged → simulated world advances.
2. **Persist (edge):** every event appended to local SQLite Twin (WAL). The local log **is**
   the buffer — there is no separate queue.
3. **Publish (edge, background thread):** every ~2 s, ship batches of events past the
   watermark; advance the watermark only on HTTP 200. Server down → events accumulate;
   control loop unaffected. Delivery is at-least-once (a crash between POST and watermark
   write re-sends a batch; server-side dedup is planned but not implemented).
4. **Ingest (server):** batch validated per event; `command` events get a Safety Guardian
   verdict embedded into the payload as `_verdict`; everything valid is appended to `events`.
   Invalid events are skipped and reported in the response body — which the edge ignores.
5. **Read (dashboard/API):** dashboard polls its own REST API every 10 s over HTTP
   (`GreenhouseApiClient`); Blazor Server pushes UI updates over its SignalR circuit.
   Summary/health endpoints aggregate directly from the events table on every request.

The design intent — **truth flows up, commands flow down** — is half-realized: truth flows up
correctly; the command path down does not exist yet (W-control), which is a known,
documented gap and the trigger for auth.

---

## 5. Communication: Pi ↔ backend ↔ database ↔ dashboard

| Link | Today | Planned | Notes |
|---|---|---|---|
| Edge → Server | REST, JSON batch POST, camelCase wire DTO, at-least-once, outbox retry | MQTT (Mosquitto + MQTTnet) feeding the same persistence path | Sound. Port mismatch trap: edge defaults to `:5080`, server dev profile binds `:5192` — documented in the dashboard plan but still a recurring foot-gun. No TLS, no device identity/authentication (deliberate, DEC-007). |
| Server → Edge | **Does not exist** | REST best-effort commands/goals (W-control); edge retains final authority | The most important missing link; correctly sequenced after read-only maturity. |
| Server ↔ Database | EF Core → SQLite, single file, `EnsureCreated()` | EF migrations; possible Postgres later | Provider swap is *not* "one line" in practice — SQLite-specific workarounds are scattered as in-memory sorts/filters (§10). |
| Dashboard ↔ Server | Same-process, but via HTTP self-calls (deliberate WASM-ready seam); Blazor SignalR circuit for UI updates | `IGreenhouseApi` split: in-process for Server render, HTTP+bearer for WASM | Seam already caused the two-constructor DTO bug class and a prerender 500; both fixed and regression-tested. Risk documented at DEC-007. |
| User ↔ Dashboard | HTTP LAN, no auth, PWA installable, offline shell only | Cookie auth at W-control; Web Push for safety events | Consistent with DEC-007's triggers; acceptable strictly within its stated LAN/dev boundary. |

---

## 6. Technology choices

| Choice | Verdict | Rationale |
|---|---|---|
| Python (stdlib-only) on the edge | **Appropriate** | Matches Pi OS, zero-dependency deploy, trivially auditable safety code. The planned DEC-005 break (pyserial/minimalmodbus) is a justified, documented exception. Long-term: consider whether the *safety* layer eventually deserves a supervised process/watchdog design, not a rewrite. |
| SQLite (WAL) as edge Twin + outbox | **Appropriate** | Single file, queryable, atomic; the outbox-as-log idea is elegant and correctly implemented. |
| .NET 10 Minimal API + EF Core | **Appropriate** | Fits the team's stack; minimal APIs keep the surface small. `net10.0` is current but ties the project to the newest toolchain — fine for now, pin SDK version in CI when CI exists. |
| SQLite on the server | **Appropriate for now, with caveats** | Right for one greenhouse on a LAN. The EF/SQLite translation gaps have already caused two production-class bugs (untranslatable `DateTimeOffset` compare; `ORDER BY DateTimeOffset`) and the workarounds are accumulating as scattered in-memory evaluation. A Postgres migration should happen **before** multi-greenhouse/commercial use, and earlier than the "one line" comment suggests. |
| One append-only `events` table with opaque JSON payload | **Appropriate for Phase 0–2** | Cheap evolution, matches the event-sourced Twin concept. Needs: enforced schema contract (§9.1), dedup key, and a projection/rollup story before analytics (Phase 4) — reading raw JSON at query time will not survive real data volume. |
| REST now, MQTT later | **Appropriate** | REST-first was the right simplicity call; the pluggable `Transport` makes the MQTT swap genuinely cheap. |
| Blazor Web App co-hosted (Interactive Server → WASM later) | **Appropriate** | Well-argued in the plan (same-origin, one deploy, SignalR realtime for free, MAUI Hybrid escape hatch). The self-HTTP seam is the debatable part; it is at least explicit, documented, and has a planned resolution. |
| Serilog, xUnit + bUnit + WebApplicationFactory | **Appropriate** | Standard, solid. |
| PL/EN localization from day one | **Defensible but costly** | See §15 — the *documentation* bilingualism is the bigger cost. |

No technology choice here is wrong. The risks are all in execution details, not stack.

---

## 7. Strengths

1. **The edge/server responsibility split (DEC-004) is exactly right** for an unattended
   physical system, and it is actually enforced in code: nothing on the server can stall the
   loop; publishing is off-thread; the Guardian is independent of the rule and latches faults.
2. **Documentation quality is far above typical hobby/early-stage projects**: mission,
   architecture with justified boundaries, phased roadmap with per-phase risk registers,
   numbered decision records (DEC-001…007) *with rationale and invalidation triggers*, a
   written wire-schema contract, and a dashboard plan that honestly lists server gaps (§7 of
   the plan) instead of papering over them.
3. **Safety-first culture**: fault injection in the simulator (`stuck-valve`), latched
   faults requiring human intervention, fail-safe default-veto on server validation errors,
   "failure never impersonates good news" as an explicit dashboard principle, hardware
   interlock (float switch cutting pump power independent of software) already on the ToDo.
4. **Explainability from day one**: every decision and safety event carries a
   human-readable reason; this is a stated product requirement (Phase 4/5 trust) being paid
   forward cheaply now.
5. **The outbox/watermark publisher** is a textbook-correct at-least-once design, with tests
   covering delivery, failure-retention, ordering, and wire format.
6. **Honest engineering hygiene where it exists**: bug fixes are recorded in ToDo with root
   causes; regression tests are mutation-verified per the plan; known CVE pins are documented
   in the csproj with reasoning; the IPv6/localhost pitfall is written down.
7. **Seams are in the right places**: `Sensor`/`Actuator`/`Transport` ABCs on the edge,
   `GreenhouseApiClient`/`ApiResponse` on the dashboard — the planned hardware and MQTT swaps
   genuinely won't touch control logic.

---

## 8. Weaknesses

1. **The Twin schema contract is not enforced anywhere** — and it has already forked (§9.1).
   `docs/twin-schema.md` says "if the three disagree, this file wins," but no test, no shared
   constant, no serializer enforces it. The ToDo's cross-language contract test is marked
   `[~]` (not done) and this is precisely the gap it would have caught.
2. **The server was built against its own fake data, not the edge's real data.** Seed +
   simulator invented a second event dialect, and the entire dashboard Twin/metric UX plus
   the Guardian's sensor lookups were then built and "verified" against that dialect.
3. **Two identity namespaces are conflated**: physical device IDs (`SensorMetadata.SensorId`,
   e.g. `temp-01`) vs. metric names (`reading.sensor`, e.g. `soil_moisture`). The Guardian
   matches one against the other; the twin-schema metric registry and the sensor registry
   have no defined relationship. DEC-005 (one device → many metrics) makes this distinction
   mandatory, and it is currently undefined.
4. **A tier of unexposed, untested server code** (TimeSeriesQueryService, parts of
   SensorRegistry, the DB rule engine) that looks finished, is registered in DI, is referred
   to by docs ("ready aggregations without an endpoint"), and contains latent runtime bugs.
   Dead code that *looks* alive is worse than no code.
5. **Server-side test coverage is dashboard-shaped**: the 53 tests protect the UI client,
   localization, components, and host routing well — but `TelemetryEndpoints` validation,
   `SafetyGuardianService`, `CropProfileService`, and `SensorRegistryService` have no direct
   tests at all. The ingest path — the one path real hardware will exercise — is the least
   tested part of the server.
6. **No CI**, so none of the existing tests gate anything (open ToDo item).
7. **Repo hygiene gaps for the stated open-source ambition**: no LICENSE (legally,
   all-rights-reserved today), no CONTRIBUTING, no SECURITY.md, no `.gitattributes`
   (CRLF/LF risk across a Windows/Pi project), a stray `Other.txt` brainstorm at the root,
   and a 177-line Pi run/debug guide (`RUNNING_ON_PI.md`) that was added in one commit and
   deleted in the next, apparently unintentionally.

---

## 9. Critical findings (detailed)

### 9.1 The Twin event schema has forked three ways

| Producer/consumer | Event type | Metric/id key | File |
|---|---|---|---|
| Written contract + edge | `reading` | `sensor` (metric name) | [docs/twin-schema.md](../twin-schema.md), [events.py](../../greenhouse-edge/greenhouse/twin/events.py) |
| Dev seed + simulator | `sensor_reading` | `sensorId` (device id) | [SeedData.cs:104](../../greenhouse-server/src/SSGreenhouse.Server/Data/SeedData.cs), [SensorSimulator.cs:67](../../greenhouse-server/src/SSGreenhouse.Server/Services/SensorSimulator.cs) |
| Time-series service | `reading` | `sensor_id` (third spelling) | [TimeSeriesQueryService.cs:58](../../greenhouse-server/src/SSGreenhouse.Server/Services/TimeSeriesQueryService.cs) |

Concrete consequences, all live today:

- **The dashboard cannot show real edge telemetry.** The Twin page's type filter and metric
  selector are built on `sensor_reading` + `payload.sensorId`
  ([Twin.razor:118](../../greenhouse-server/src/SSGreenhouse.Server/Components/Pages/Twin.razor)), and
  `EventRow` renders `sensor_reading` payloads. Connect the real edge (which sends `reading`
  + `payload.sensor`) and the sparkline, metric selector, and reading renderer all go empty.
  The W2 checklist claims RS485-readiness ("ready for RS485 temp/pH/EC/NPK without changes")
  — that claim is false against the actual edge wire format.
- **The server Guardian's freeze/overheat rules can never fire.** `GetLatestSensorReadingAsync`
  ([SafetyGuardianService.cs:170](../../greenhouse-server/src/SSGreenhouse.Server/Services/SafetyGuardianService.cs))
  filters events of type `reading` and matches `payload.sensor` against *registered device
  IDs*. Simulator data fails twice (type is `sensor_reading`, key is `sensorId`); real edge
  data fails differently (`payload.sensor` is a metric name like `soil_temperature`, never a
  registered device id like `temp-01`). Two commits (`0315d1a`, `d44c36f`) fixed the EF
  translation and the JSON-blob comparison, but the identity mismatch remains — the rules
  return `null` temperature and silently pass on every path.
- **`CultivationSummary.LatestMoisture` returns the latest *any* reading** (documented as
  plan gap §7.3) — with a multi-metric RS485 probe it will routinely report pH or EC as
  "moisture". Similarly `LastSafetyReason` reads payload key `reason`, but the server's own
  generated safety events write a `reasons` array — the server cannot read what it itself
  writes (noted in W5, unfixed).
- **Sensor staleness/health is fiction for real data**: nothing in the ingest path updates
  `SensorMetadata.LastReadingUtc`, so `GetStaleSensorsAsync` (which also gates Guardian rule
  4) reflects only seeded values.

**Why this is the top finding:** the roadmap's own Phase-0 risk statement — "getting the data
model wrong here is the most expensive mistake in the whole roadmap" — plus DEC-005's
warning that the Twin schema must handle multi-metric devices *from the start*. The fork
happened anyway, within weeks, in a two-component system, because the contract lives only in
prose. Recommendation: fix the direction of authority (simulator/seed/dashboard/services
conform to the contract, i.e. `reading` + `sensor`), define the metric-name ↔ device-id
relationship explicitly (e.g. readings carry both `sensor` (metric) and optional `deviceId`),
and add the cross-language contract test the ToDo already envisions — a golden-file test both
`unittest` and xUnit consume.

### 9.2 The server-side Safety Guardian validates the wrong stream

The edge Guardian is authoritative and correct. The server Guardian, however, currently
validates `command` events arriving **via telemetry** — i.e., records of actions the edge
has *already taken*. "Vetoing" a historical fact has no physical effect; it only annotates
the stored payload with `_verdict` and skews the `accepted`/`vetoed` counters (which also
conflate schema-validation failures with safety vetoes). Two further problems:

- **It mutates the historical record.** The stored payload is the edge's payload *plus* an
  injected `_verdict` — the "append-only, history is immutable truth" property is quietly
  violated at the ingest boundary. The verdict is server metadata; it belongs in a column or
  a separate event, not spliced into the source payload.
- **The DB rule engine is decorative.** `ValidateRuleCondition` only understands an
  `allowed_commands` array; the seeded rule's `{"maxTemp":30}` condition is silently ignored
  (`return true`). The dashboard's Alerts view then displays "Overheat Protection — critical"
  as an enforced rule. A safety UI that overstates what is enforced is worse than none.

This code makes sense as **pre-validation for the future server→edge command path
(W-control)** — that is where it should be pointed. For the telemetry stream, the right
server-side behavior is *observation* (flag suspicious history, raise alerts), not verdicts.

### 9.3 Silent data loss for contract-drifted events

On ingest, events failing validation are skipped (`continue`) and reported only in the
response body; the edge treats any 200 as delivered and advances its watermark
([publisher.py:52](../../greenhouse-edge/greenhouse/sync/publisher.py)). Result: any event the
server considers malformed is **permanently lost with no trace on either side** — no
dead-letter storage, no edge-side warning, nothing in the Twin. Combined with §9.1 (the two
sides already disagree about shapes), this is the mechanism by which schema drift converts
into invisible history gaps. At minimum, persist rejects into a quarantine table and/or have
the publisher log a warning when `accepted + vetoed < sent`.

---

## 10. Technical debt (inventory)

Acknowledged (documented by the project itself — good):

| Debt | Where acknowledged | Risk if left |
|---|---|---|
| `EnsureCreated()` instead of EF migrations | README, ToDo, Program.cs comment | First schema change against a database anyone cares about = manual surgery or data loss. Becomes urgent the day real hardware writes real history (that is also DEC-007 trigger 3). |
| No ingest idempotency/dedup | twin-schema.md, ToDo | Duplicate events in the crash window; corrupted analytics later. Cheap now (unique index on `cultivationId+ts+type` + upsert) — but note seconds-precision `ts` makes this key collide for multi-metric polls; include the metric name or an edge-assigned event id in the key. |
| No auth / open ingest / HTTP only | DEC-007 with explicit triggers | Acceptable per its own triggers; §13. |
| No MQTT yet | ToDo Faza 1 | None near-term; REST outbox is adequate. |
| Dashboard self-HTTP + cookie-auth 401 trap | DEC-007 §13, memory | Planned `IGreenhouseApi` split must land *with* auth or the dashboard breaks 10 s after login. |
| Pinned NU1903 / OpenAPI advisory | csproj comment, README | Documented, reasoned, revisit on .NET servicing release. |
| No CI, no `.gitattributes` | ToDo | Tests don't gate; line-ending churn between Windows dev and Pi. |

Unacknowledged (new findings):

1. **Schema fork** (§9.1) — the largest single debt item.
2. **Verdict-in-payload mutation of append-only history** (§9.2).
3. **`TimeSeriesQueryService` is broken in three ways** (§11 items 1–3) while docs describe
   it as "ready aggregations without an endpoint."
4. **SQLite workarounds as scattered lore**: in-memory `DateTimeOffset` filtering
   (`GetStaleSensorsAsync`), client-side ordering (profiles, safety rules) — each carries a
   comment, but there is no single "SQLite constraints" note, so the next query will hit the
   same landmine (it already happened twice).
5. **Lost documentation**: `RUNNING_ON_PI.md` (177 lines) deleted one commit after it was
   added, with only a fragment (the IPv6 note) surviving in the edge README.
6. **`Random` seeds, magic thresholds** (5-min staleness in three places, 500-row scan
   window, 6 h valve cap, EC 2.0, pH bounds) hardcoded in `SafetyGuardianService` rather than
   in the `SafetyRule` table that exists to hold exactly this.

---

## 11. Code smells

1. **Unit-mangled bucket math (latent crash).** `RollupTimeSeries` divides `DateTimeOffset.UtcTicks`
   (100 ns units) by `bucketSize.TotalMilliseconds`, making buckets 10,000× smaller than
   requested, then reconstructs the bucket start by multiplying back with an extra ×10,000 —
   which overflows `DateTime` range for any current-era timestamp and would throw. Unexposed,
   untested ([TimeSeriesQueryService.cs:143–149](../../greenhouse-server/src/SSGreenhouse.Server/Services/TimeSeriesQueryService.cs)).
2. **Untranslatable EF query, silently swallowed.** `GetLatestReadingsAsync` groups by
   `ExtractSensorId(e.Payload)` (a local method) inside an IQueryable — EF Core cannot
   translate this; the resulting exception is caught by the blanket `try/catch` and an empty
   dictionary is returned. A third instance of the exact bug class that was fixed twice
   elsewhere, this time hidden by the catch.
3. **Blanket `catch { }`** in `SafetyGuardianService` (payload parsing, rule conditions) and
   `TimeSeriesQueryService` — for a *safety* component, swallowing parse errors and treating
   them as "no data / rule passes" inverts the fail-safe posture the same class otherwise gets right.
4. **Timestamp discipline is absent.** The edge emits naive, offset-less, seconds-precision
   local/simulated ISO strings; the server writes `"O"`-format UTC offsets for its own events;
   `Ts` is a TEXT column compared lexicographically (`string.Compare(e.Ts, startStr)`), which
   is only correct if every producer uses one identical format — they already don't. There is
   also no plan for the Pi's clock (no RTC; NTP dependency undefined) even though `ts` ordering
   is load-bearing for the entire Twin.
5. **DTOs defined inside endpoint files** (`ProfileSummary` in `CropProfileEndpoints`,
   `SensorSummary` in `SensorEndpoints`, health DTOs in `HealthEndpoints`, ingest results in
   `TelemetryEndpoints`) while a `Contracts/` folder exists for exactly this. The dashboard
   imports from `Endpoints.*` as a result.
6. **Inconsistent data-access idiom**: Cultivation/Telemetry/Safety endpoints query
   `TwinDbContext` directly; Profile/Sensor endpoints go through services. Either is fine;
   the mix means cross-cutting concerns (e.g., updating `LastReadingUtc` on ingest) have no
   natural home.
7. **`Produces(200, typeof(object))`** on most sensor/health endpoints — the OpenAPI document
   the dashboard plan says to rely on ("generate a client from it") is largely untyped.
8. **Dev/prod divergence baked into dev data**: the simulator emits `command` events with
   `command_type` values (`start-irrigation`, …) that no edge produces and no Guardian rule
   recognizes, further training the UI on fiction.
9. **Edge summary/report couple to payload internals** (`p["command"] == "open"`,
   `payload.sensor == 'soil_moisture'`) — acceptable at this scale, but they are additional
   unenforced contract consumers.
10. **`web-dashboard-plan.md` has quietly become the real tracker** (DEC-007 lives there,
    server bug fixes are logged there) while `project.md` claims to be "the single source of
    truth" — decision records now span two files in two languages.

---

## 12. Scalability concerns

Current scale target (one greenhouse, one Pi, LAN) is comfortably served. Looking at the
stated ambition:

1. **The events table is the whole read model.** Summary/health/dashboard queries do
   `COUNT(*)`, `GroupBy`, latest-N scans over raw events with JSON payload parsing in app
   code, on every 10-second poll, per connected client. A single 7-day *simulation* already
   produces ~4,000 events; a real multi-metric probe at a 5-minute tick is ~700k events/year
   per cultivation before climate sensors. Needed before Phase 4: materialized
   latest-state/rollup projections (the `TimeSeriesQueryService` intent — rebuilt on the
   contract shape, exposed, and tested), and a retention/compaction policy for raw readings.
2. **SQLite is a single-writer store** on the server; ingest bursts (edge catch-up after
   downtime posts 200-event batches in a loop) will contend with dashboard reads. WAL
   mitigates; Postgres removes the ceiling. Plan the migration before multi-greenhouse.
3. **No tenant/site dimension.** `cultivationId` is a free-form string; there is no
   `Greenhouse` entity (DEC-006 is Proposed), no device identity, no ownership model. Every
   week of new events makes retrofitting tenancy more expensive — DEC-006's "model + API
   first" instinct is right and should stay ahead of dashboard geometry work.
4. **Blazor Server render mode** holds a circuit + state per user; fine for a household,
   not for a public/commercial fleet dashboard. The WASM path is already planned (W6); the
   self-call seam decision anticipates it correctly.
5. **Edge commit-per-event** and per-tick full-payload logging are fine at 5-minute ticks;
   revisit (batch commits, tick-level transactions) if the loop rate rises for climate control.

---

## 13. Security concerns

The project has an explicit, reasoned security posture (DEC-007: no auth until W-control,
with four invalidation triggers). Within its own frame — LAN-only, simulated data, no
actuation path from the network — the deferral is defensible. Items to hold it to:

1. **The DEC-007 triggers must be treated as hard.** Trigger 2 (command endpoint) and
   trigger 3 (real hardware feeding Phase-4 learning data) are both on the near-term ToDo.
   Auth + HTTPS + ingest authentication should be *in the same PR* as W-control, not after.
2. **Open ingest is Twin poisoning.** Anyone on the LAN can POST arbitrary history for any
   `cultivationId` — today a prank, at Phase 4 it corrupts training data (DEC-007
   acknowledges exactly this). Device identity (per-edge token or mTLS with the planned MQTT
   broker) is the natural fix and is already listed for the MQTT slice ("TLS + auth on the broker").
3. **Information leakage endpoints**: `/api/health/status` exposes event/sensor/rule counts
   unauthenticated; already flagged in the plan (split public liveness from detailed status at auth time).
4. **Mutable "immutable" history**: no dedup + open ingest means history can be silently
   duplicated or forged; the append-only guarantee is only as strong as the write path's
   authentication and idempotency.
5. **Dev Swagger UI loads JS/CSS from a CDN** — dev-only, but a supply-chain-sensitive
   commercial posture would self-host those assets (the PWA service worker already deliberately avoids external caching).
6. **Dependency advisories are handled maturely** (pinned SQLitePCLRaw fix; documented
   OpenAPI advisory with an exploitability argument and a revisit condition). Keep that bar.
7. **Missing for a commercial trajectory**: SECURITY.md/disclosure policy, secrets story
   (no secrets exist yet — good; keep it that way with user-secrets/env when broker creds
   arrive), and a threat model for the physical-actuation path (the docs' safety analysis is
   crop-safety, not adversarial).

---

## 14. Reliability concerns

The edge is the strong half: offline-first, outbox-buffered, fault-latching, and the
stuck-valve scenario proves the Guardian catches silent hardware failure. Remaining gaps:

1. **Edge process lifecycle is undefined.** No systemd unit, no watchdog, no restart-on-crash
   story, no behavior spec for power loss mid-tick (ToDo names normally-closed valves +
   watchdog — correctly — but nothing is written). A latched fault currently lives only in
   process memory: **a restart clears `fault_latched`**, so the one state that is supposed to
   require a human survives neither crash nor reboot. Persist latched faults to the Twin/state
   table and re-load them on start.
2. **`run.py` deletes the Twin database on every start.** Right for demos; catastrophic the
   first time it runs on a Pi with real history. Gate it behind the sim scenario, never the default path.
3. **Server-side single points**: one process hosts API + dashboard + ingest; one SQLite
   file with no backup/restore procedure documented. `EnsureCreated` means the first schema
   evolution is itself a reliability event (§10).
4. **No alerting path.** Safety events land in the Twin and the dashboard shows them — if
   someone is looking. Phase-2 ToDo has notifications; given the Guardian can latch the
   system into "waiting for a human," a push/e-mail channel is arguably a Phase-1 need, since
   the whole point is that nobody is watching.
5. **Clock integrity** (see §11.4): event ordering, daily-volume reset, and staleness checks
   all assume a sane clock on a device with no RTC. Define NTP-loss behavior.
6. **Sensor-loss safe state is specified but not implemented** (`fault` quality → close
   valves is on the ToDo; the loop currently uses the moisture value regardless of its
   quality tag — `_moisture()` picks the reading by name and ignores `quality`). The
   Guardian's no-rise interlock provides a partial backstop, but acting on `fault`-quality
   data contradicts the stated design; wire quality into the decision before hardware arrives.

---

## 15. Maintainability concerns

1. **Bilingual documentation is a standing tax.** Root docs in English, `pl/` mirror of four
   of them, but `ToDo.md` and `web-dashboard-plan.md` — the two most active files — are
   Polish-only, and decision records now live in both `project.md` (EN) and the plan (PL,
   DEC-007). One sync commit exists already. For an open-source future, pick English as
   normative, keep Polish as a best-effort mirror with a banner saying so, and move all
   DEC-* records into one file.
2. **Doc drift is beginning**: edge README's "Next slices" still lists moving publishing
   off-thread (done); ToDo says the multi-metric seam is Faza-1 pending in one line and done
   in another; the plan's W2 claims RS485-ready charts (false per §9.1); `architecture.md`
   still labels the ADC approach implicitly superseded by DEC-005. Small, but this project's
   docs are its best asset — they deserve the same regression discipline as the code.
3. **Contract knowledge lives in comments** ("SQLite can't ORDER BY DateTimeOffset", "keep
   this record single-constructor", "payload.sensor not sensorId") scattered across files.
   Three of these have already recurred once each. Centralize as: a contract test (schema), an
   analyzer/test (single-constructor DTOs — the memory rule), and one documented DB-constraints note.
4. **Test asymmetry** (§8.5) will bite exactly when hardware arrives: the ingest path,
   Guardian, and registry — the code the Pi talks to — are the untested parts.
5. **Naming/language mixing in code-adjacent surfaces**: dashboard routes are Polish
   (`/uprawa`, `/czujniki`, `/alerty`) while the API is English; fine for a Polish household
   product, a small friction for OSS contributors — decide deliberately.
6. **`Other.txt`** (Polish exotic-crops brainstorm, no heading, root directory) should move
   into `docs/` with a name, or into an issue tracker.

---

## 16. Prioritized recommendations

**P0 — before any more dashboard or server features (days, not weeks):**

1. **Heal the schema fork** (§9.1): make SeedData, SensorSimulator, Twin.razor, EventRow,
   and TimeSeriesQueryService speak the contract (`reading` + `sensor`); decide and document
   the metric-name ↔ device-id relationship in `docs/twin-schema.md`; delete the `sensor_id`
   variant.
2. **Add the cross-language contract test** (already envisioned in ToDo): one golden JSON
   fixture consumed by both the Python and .NET test suites; make the seed/simulator emit
   through the same DTO path the ingest endpoint validates.
3. **Add CI** (GitHub Actions: `python -m unittest` + `dotnet test` on push/PR) and
   `.gitattributes`. Every finding in this review that recurred did so without a gate.
4. **Choose a LICENSE** (and add CONTRIBUTING.md stub) — nothing is legally open-source today.

**P1 — before real hardware writes real history (aligns with DEC-007 trigger 3):**

5. EF Core migrations replace `EnsureCreated()`; write down backup/restore for the server DB.
6. Ingest idempotency (dedup key including metric/event id) + quarantine for rejected events
   (§9.3), and update `SensorMetadata.LastReadingUtc` from ingest so staleness is real.
7. Persist edge latched faults across restarts; stop deleting `twin.db` by default; ship a
   systemd unit + watchdog note (restore/replace the lost `RUNNING_ON_PI.md`).
8. Wire reading `quality` into the control decision (fault → safe state), per the ToDo spec.
9. Re-scope the server Guardian (§9.2): move verdict annotation out of the historical
   payload (own column/event), point command validation at the future W-control path, and
   either implement or remove the DB rule conditions the dashboard displays.

**P2 — with W-control / before any exposure beyond the LAN (DEC-007 triggers 1–2):**

10. Auth + HTTPS + authenticated ingest (device identity), the `IGreenhouseApi` in-process
    split, and the public/private health split — as one unit of work, as DEC-007 already plans.
11. Postgres migration decision point; audit and remove the scattered SQLite workarounds.
12. Expose a real time-series endpoint (rebuilt on the fixed contract, with tests) and add
    retention/rollup policy before Phase-4 analytics.

**P3 — housekeeping:**

13. Consolidate DEC records into one English-normative file; fix the noted doc drift;
    relocate `Other.txt`; delete or finish the dead time-series/anomaly code (fixing the
    bucket math if kept); move response DTOs into `Contracts/`.

---

## 17. Closing assessment

For its stage, this is a **well-governed project with one systemic flaw**. The architecture
documents are not aspirational fiction — the code follows them, the decisions have rationale
and reversal triggers, and the safety thinking is real. The flaw is that the project's most
important invariant (one Twin schema, edge to pixel) was left to prose, and every component
that didn't talk to the real edge drifted immediately. The fix is small today. The same fix
after Phase 4's learning pipeline is built on top of forked history would be exactly the
"most expensive mistake" the roadmap warned about.

Fix the contract, gate it with CI, license the repo — then the existing foundations are
genuinely strong enough to carry the roadmap's next rungs.
