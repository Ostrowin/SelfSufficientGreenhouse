# greenhouse-edge — Slice 0

The edge component of SSGreenhouse: the closed irrigation loop that runs on the
Raspberry Pi. Slice 0 runs entirely in simulation — no hardware, no server, no
network — so the control logic and safety interlocks can be proven first.

See `../architecture.md` for how this maps to the full system (this is the
**Device Gateway + a domain controller + the Safety Guardian**, writing to the
**Digital Twin**).

## Requirements

Python 3.11+ (matches Raspberry Pi OS Bookworm). No third-party packages —
standard library only.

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

The tests cover the Safety Guardian interlocks: stuck-valve / no-moisture-rise,
max continuous runtime, and the daily volume cap (including daily reset).

## Layout

```
config.json              tunables: thresholds, safety limits, tick length
run.py                   entrypoint — wires everything, runs the sim
report.py                reads the Twin and prints a summary
greenhouse/
  devices/   sensor.py   Sensor interface + SimMoistureSensor   (Device Gateway, read)
             actuator.py Actuator interface + SimValve          (Device Gateway, write)
  sim/       soil_model.py   fake moisture physics (the test world)
  control/   rule.py     threshold-hysteresis irrigation policy
             safety.py   Safety Guardian — independent interlocks
             loop.py     one tick: read → decide → safety → act → log
  twin/      events.py   Digital Twin event schema
             event_log.py  append-only SQLite store
tests/       test_safety.py
```

## What Slice 0 is NOT (deferred by design)

No AI, no Crop Profiles, no Arbiter (only one loop = no conflicts), no energy
management, no server/MQTT, no UI. Those are later phases — see
`../roadmap.md`.

## Next slices

1. Move the loop + guardian onto the real Pi with GPIO sensor/valve drivers
   (implement `GpioMoistureSensor` / `GpioValve` behind the existing interfaces).
2. Publish Twin events upward to the .NET server over MQTT (telemetry up,
   commands/config down). The Pi keeps running the loop locally even when the
   server is unreachable.
```
