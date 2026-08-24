# Digital Twin — Event Schema Contract

Version: 0.1

This is the **single source of truth** for the shape of Twin events, so the edge
(Python) and the server (.NET) never drift. The Twin is an append-only stream of
typed events; this schema is the one thing that is expensive to change later
(roadmap Phase 0 risk). Keep changes **additive and backward-compatible**.

Sources this pins together:
- edge: [`greenhouse/twin/events.py`](../greenhouse-edge/greenhouse/twin/events.py)
- server: `TwinEvent` entity + ingest DTO in `greenhouse-server`
- **executable form:** [`twin-schema.examples.json`](twin-schema.examples.json) — one golden
  wire event per type, pinned by tests on both sides
  (`greenhouse-edge/tests/test_contract.py` ⇄ server `SchemaContractTests`)

---

## Envelope

Every event, on the wire (edge → server) and at rest, has the same envelope:

| Field            | Wire (JSON)      | Type    | Notes                                             |
|------------------|------------------|---------|---------------------------------------------------|
| timestamp        | `ts`             | string  | ISO-8601, seconds precision, edge/simulated clock |
| cultivation id   | `cultivationId`  | string  | which cultivation this belongs to                 |
| type             | `type`           | string  | one of the event types below                      |
| payload          | `payload`        | object  | type-specific, shapes below                       |
| server receipt   | `receivedAtUtc`  | string  | **server-only**, set on ingest (not sent by edge) |

> Naming: the edge stores snake_case columns locally (`cultivation_id`) but the
> **wire DTO is camelCase** (`cultivationId`) — see `_to_wire` in the publisher.
> The `payload` is nested JSON, never a stringified blob.

Delivery is at-least-once (outbox + watermark). Server-side dedup by
(`cultivationId`, `ts`, `type`) is planned (ToDo Faza 1) to make it exactly-once.

---

## Event types & payloads

### `cultivation_started`
| key    | type   | notes            |
|--------|--------|------------------|
| `crop` | string | e.g. `"tomato"`  |

### `reading`
One row **per metric**. A multi-metric device (RS485 soil probe) emits several
`reading` events per poll, one for each `sensor`.

| key       | type   | notes                                        |
|-----------|--------|----------------------------------------------|
| `sensor`  | string | metric name — see the metric registry below  |
| `value`   | number | scaled, human-facing value                   |
| `unit`    | string | unit of `value`                              |
| `quality` | string | `ok` \| `stale` \| `fault`                   |

> The server reads `payload.sensor` (not the whole payload) when it needs the
> latest value for a metric — e.g. freeze/overheat checks in the Safety Guardian.

### `decision`
| key      | type   | notes                                          |
|----------|--------|------------------------------------------------|
| `rule`   | string | rule name, e.g. `threshold_hysteresis`         |
| `inputs` | object | inputs the rule saw, e.g. `{moisture, watering}` |
| `action` | string | e.g. `water` \| `idle`                         |
| `reason` | string | human-readable "why" (explainability)          |

### `command`
| key            | type   | notes                                                    |
|----------------|--------|----------------------------------------------------------|
| `domain`       | string | `irrigation` \| `climate` \| `nutrient`                  |
| `command_type` | string | e.g. `valve.open`, `valve.close` — server validates this |
| `actuator`     | string | local readability, e.g. `water_valve`                   |
| `command`      | string | `open` \| `close` \| ...                                 |

> `domain` + `command_type` are the fields the server's Safety Guardian
> validates on. Keep them stable.

### `command_result`
| key        | type    | notes                    |
|------------|---------|--------------------------|
| `actuator` | string  |                          |
| `command`  | string  |                          |
| `ok`       | boolean | did the actuation apply? |
| `detail`   | string  | optional failure detail  |

### `safety_event`
| key      | type   | notes                                            |
|----------|--------|--------------------------------------------------|
| `check`  | string | which interlock, e.g. `force_close`, `max_daily_volume` |
| `action` | string | e.g. `close_valve`, `veto_open`                  |
| `reason` | string | human-readable explanation                       |

---

## Metric registry (`reading.sensor` names)

Canonical metric names and units. Drivers must use exactly these so the server
and later analytics can rely on them. NPK/pH/EC arrive already in Phase 1 via the
single RS485 probe (DEC-005) — hence they live here from the start.

| `sensor`           | unit     | source                    | drives                 |
|--------------------|----------|---------------------------|------------------------|
| `soil_moisture`    | `%`      | sim / RS485 probe         | irrigation loop        |
| `soil_temperature` | `C`      | RS485 probe               | freeze/overheat, twin  |
| `soil_ph`          | `pH`     | RS485 probe               | nutrient (later)       |
| `soil_ec`          | `uS/cm`  | RS485 probe               | nutrient (later)       |
| `soil_n`           | `mg/kg`  | RS485 probe               | nutrient (later)       |
| `soil_p`           | `mg/kg`  | RS485 probe               | nutrient (later)       |
| `soil_k`           | `mg/kg`  | RS485 probe               | nutrient (later)       |
| `air_temperature`  | `C`      | RS485 air probe (Faza 2)  | climate                |
| `air_humidity`     | `%`      | RS485 air probe (Faza 2)  | climate                |
| `co2`              | `ppm`    | CO₂ sensor (Faza 2, opc.) | climate                |

The irrigation loop selects `soil_moisture` by name (`SOIL_MOISTURE` constant in
`greenhouse/devices/sensor.py`); it ignores the other metrics for now but records
them all to the Twin.

> **Namespaces:** `reading.sensor` is a **metric name**, not a device id. It must
> never be compared against the sensor registry's `SensorMetadata.SensorId`
> (e.g. `temp-01`) — those are different namespaces. The device↔metric mapping is
> still to be defined here (ToDo Faza 0).

---

## Rules for evolving this schema

1. **Additive only.** New event types or new payload keys are fine. Renaming or
   removing a key is a breaking change — don't.
2. **New metric = new row in the registry above**, with a canonical name + unit.
3. Update both sides (`events.py` and the server DTO/entity) in the same change,
   and update this file **plus `twin-schema.examples.json`** — the golden examples
   are enforced by tests in both codebases, so a one-sided change fails the other
   side's suite. If the sources disagree, this file wins.
4. **Every producer emits exactly this schema — including dev seeds and
   simulators.** A second "dev dialect" trains consumers (dashboard, services) on
   fiction and becomes a product bug. This happened once
   (`sensor_reading`/`sensorId` vs `reading`/`sensor` — see ToDo Faza 0); the
   guard is the cross-language contract test, not this sentence.
