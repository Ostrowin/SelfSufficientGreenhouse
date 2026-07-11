# greenhouse-edge — Slice 0

The edge component of SSGreenhouse: the closed irrigation loop that runs on the
Raspberry Pi. Slice 0 runs entirely in simulation — no hardware, no server, no
network — so the control logic and safety interlocks can be proven first.

See `../architecture.md` for how this maps to the full system (this is the
**Device Gateway + a domain controller + the Safety Guardian**, writing to the
**Digital Twin**).

## Requirements

Python 3.11+ (matches Raspberry Pi OS Bookworm). The simulation and tests are
**standard library only** — no `pip install`, no venv. The real RS485 soil probe
(DEC-005) adds `pyserial` + `minimalmodbus` later; that dependency lands only
when the hardware does. Everything below runs today without it.

## Run it

```bash
python run.py                        # normal 7-day simulated cultivation
python run.py --scenario stuck-valve # inject a stuck valve on day 3
python report.py --db twin.db        # per-day summary from the Digital Twin
```

Each run writes an append-only event log to `twin.db` (SQLite) and prints a
summary. The `stuck-valve` scenario demonstrates the Safety Guardian catching a
hardware fault (valve commanded open, no water flowing) and latching a fault so
the system stops firing a broken valve and waits for a human.

## Tests

```bash
python -m unittest discover -s tests -v
```

The tests cover the Safety Guardian interlocks and the publisher outbox
(delivery, failure-retains-and-retries, ordering, wire format).

## Publishing to the server (Slice 1)

By default the edge runs fully offline (local Twin only). With `--publish` it
also ships events to the .NET server:

```bash
python run.py --publish
python run.py --publish --server-url http://127.0.0.1:5080/api/telemetry/events
```

It uses an **outbox**: the local log is the buffer. The publisher ships events
past a stored watermark and advances it only on a confirmed 200. If the server
is down, the watermark stays put and events retry next cycle — the control loop
never blocks or loses data. Transport is pluggable (`RestTransport` now, MQTT
later) behind `sync/transport.py`.

Verified end-to-end: a 7-day sim publishing to a live server delivered all 4073
events; the server's `/summary` count matched the local Twin exactly.

Publishing runs on a **background thread** (`BackgroundPublisher`), decoupled
from the control loop: a slow or unreachable server can never stall sensing,
deciding, or acting. The loop and the publisher use separate SQLite connections
to the same WAL-mode Twin.

> On Windows, `localhost` resolves to IPv6 `::1` first; if the server is down,
> a connect attempt waits for the full timeout instead of refusing fast. Use a
> `127.0.0.1` URL to force IPv4.

## Layout

```
config.json              tunables: thresholds, safety limits, tick length, server
run.py                   entrypoint — wires everything, runs the sim, optional --publish
report.py                reads the Twin and prints a summary
greenhouse/
  devices/   sensor.py   Sensor interface + SimMoistureSensor + ModbusSoilSensor (Device Gateway, read)
             actuator.py Actuator interface + SimValve          (Device Gateway, write)
  sim/       soil_model.py   fake moisture physics (the test world)
  control/   rule.py     threshold-hysteresis irrigation policy
             safety.py   Safety Guardian — independent interlocks
             loop.py     one tick: read → decide → safety → act → log
  twin/      events.py   Digital Twin event schema
             event_log.py  append-only SQLite store + publish watermark (outbox)
  sync/      transport.py  Transport interface + RestTransport
             publisher.py  TwinPublisher — outbox shipping to the server
tests/       test_safety.py · test_publisher.py · test_sensor.py
```

## What this is NOT yet (deferred by design)

No AI, no Crop Profiles, no Arbiter (only one loop = no conflicts), no energy
management, no UI. Those are later phases — see `../roadmap.md`.

## Next slices

1. Move the loop + guardian onto the real Pi with GPIO sensor/valve drivers
   (implement `GpioMoistureSensor` / `GpioValve` behind the existing interfaces).
2. Swap `RestTransport` for `MqttTransport` (Mosquitto) — same publisher, tolerant
   of intermittent connectivity. (Publishing already runs off the control-loop
   thread via `BackgroundPublisher`.)
3. Server-side idempotency (dedup) so delivery becomes exactly-once.
```
