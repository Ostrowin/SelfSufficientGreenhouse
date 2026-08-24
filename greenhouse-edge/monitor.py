#!/usr/bin/env python3
"""Hardware monitor — read real RS485 sensors into the Twin, optionally publish.

The sensing-only sibling of run.py: **no control loop, no actuators, no
simulation.** It exists for the phase where there are sensors but no greenhouse
yet — put a probe in real soil and watch real telemetry flow the whole chain:

    real RS485 sensor
        -> MinimalModbusReader (the wire)
        -> ModbusSensor        (scaling + calibration + ok/stale/fault quality)
        -> Twin event log      (append-only `reading` events, same contract as the loop)
        -> (optional) .NET server via the outbox publisher (--publish)

    python monitor.py --address 1 --baudrate 4800 --kind soil        # local Twin only
    python monitor.py --address 1 --baudrate 4800 --publish \
                      --server-url http://192.168.1.50:5080/api/telemetry/events
    python monitor.py                          # sensors from config.json (rs485.sensors)

Unlike run.py this NEVER wipes the Twin db — real history is appended and kept.
Publishing runs on its own thread (a slow/unreachable server never stalls
sensing), and Ctrl-C stops cleanly, draining the outbox once more on the way out.
"""

from __future__ import annotations

import argparse
import json
import logging
import logging.handlers
import os
import sys
import time
from datetime import datetime

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from greenhouse.devices.modbus_reader import (AIR_PROBE_FUNCTIONCODE,
                                              AIR_PROBE_REGISTERS,
                                              SOIL_PROBE_FUNCTIONCODE,
                                              SOIL_PROBE_REGISTERS,
                                              MinimalModbusReader)
from greenhouse.devices.sensor import (DEFAULT_AIR_SPECS, DEFAULT_SOIL_SPECS,
                                       ModbusSensor)
from greenhouse.sync.publisher import BackgroundPublisher, TwinPublisher
from greenhouse.sync.transport import RestTransport
from greenhouse.twin import events
from greenhouse.twin.event_log import EventLog

log = logging.getLogger("monitor")

# kind -> (register map, metric specs, Modbus function code). Adding a device
# family is one entry here; everything downstream (scaling, quality, schema) is
# already generic (DEC-008: one bus, one driver seam).
KINDS = {
    "soil": (SOIL_PROBE_REGISTERS, DEFAULT_SOIL_SPECS, SOIL_PROBE_FUNCTIONCODE),
    "air":  (AIR_PROBE_REGISTERS, DEFAULT_AIR_SPECS, AIR_PROBE_FUNCTIONCODE),
}


def setup_logging(log_file: str | None) -> None:
    handlers: list[logging.Handler] = [logging.StreamHandler()]
    if log_file:
        handlers.append(logging.handlers.RotatingFileHandler(
            log_file, maxBytes=1_000_000, backupCount=3, encoding="utf-8"))
    logging.basicConfig(
        level=logging.INFO,
        format="%(asctime)s %(levelname)-7s %(name)s: %(message)s",
        handlers=handlers,
    )


def load_config(path: str) -> dict:
    # Monitor needs far less than the control loop (no sim/rule/safety keys), so
    # a missing config is fine — CLI flags can supply everything.
    try:
        with open(path, "r", encoding="utf-8") as f:
            return json.load(f)
    except FileNotFoundError:
        log.warning("no %s — using CLI flags / defaults", path)
        return {}


def build_sensors(cfg: dict, args) -> tuple[str, int, list[dict]]:
    """Resolve the sensor list from CLI (single sensor) or config (many).

    Each built entry: {cid, kind, address, label, sensor}. The per-sensor
    `cultivation_id` is what lets two soil probes map onto two rows/cultivations
    (DEC-006); it defaults to the global cultivation id when omitted.
    """
    rs485 = cfg.get("rs485", {})
    port = args.port or rs485.get("port", "/dev/serial0")
    baud = args.baudrate or rs485.get("baudrate", 4800)
    default_cid = args.cultivation_id or cfg.get("cultivation", {}).get("id", "cult-001")

    if args.address is not None:
        entries = [{"kind": args.kind, "address": args.address}]
    else:
        entries = rs485.get("sensors")
        if not entries:
            # Legacy config (single soil probe under rs485.soil.address).
            entries = [{"kind": "soil", "address": rs485.get("soil", {}).get("address", 1)}]

    built: list[dict] = []
    for e in entries:
        kind = e.get("kind", "soil")
        if kind not in KINDS:
            sys.exit(f"unknown sensor kind {kind!r} in config (use one of {list(KINDS)})")
        address = e["address"]
        registers, specs, functioncode = KINDS[kind]
        reader = MinimalModbusReader(
            port, address, registers,
            baudrate=e.get("baudrate", baud), timeout=args.timeout, functioncode=functioncode)
        built.append({
            "cid": e.get("cultivation_id", default_cid),
            "kind": kind, "address": address, "label": f"{kind}@{address}",
            "sensor": ModbusSensor(reader, specs),
        })
    return port, baud, built


def main() -> int:
    parser = argparse.ArgumentParser(description="SSGreenhouse edge — real-sensor monitor (no actuation)")
    parser.add_argument("--config", default="config.json")
    parser.add_argument("--db", default="twin.db", help="Twin event store (appended, NEVER wiped)")
    parser.add_argument("--interval", type=float, default=10.0, help="seconds between polls")
    parser.add_argument("--count", type=int, default=0, help="number of polls, 0 = forever")
    parser.add_argument("--timeout", type=float, default=0.5, help="Modbus read timeout (s)")
    # Single-sensor quick start (overrides config.json sensor list):
    parser.add_argument("--address", type=int, default=None, help="one sensor at this Modbus address")
    parser.add_argument("--kind", choices=list(KINDS), default="soil", help="sensor family for --address")
    parser.add_argument("--port", default=None, help="serial port (default from config or /dev/serial0)")
    parser.add_argument("--baudrate", type=int, default=None, help="default from config or 4800")
    parser.add_argument("--cultivation-id", default=None, help="override cultivation id for all sensors")
    # Publishing to the .NET server (outbox, own thread):
    parser.add_argument("--publish", action="store_true", help="also ship events to the server")
    parser.add_argument("--server-url", default=None, help="override the REST ingest URL from config")
    parser.add_argument("--log-file", default=None, help="also log to this file (rotating, 3x1MB)")
    args = parser.parse_args()

    setup_logging(args.log_file)
    cfg = load_config(args.config)
    port, baud, sensors = build_sensors(cfg, args)

    store = EventLog(args.db)  # append-only; missing db is created, existing is kept
    # First ever run against this db: announce each cultivation so the server
    # dashboard knows the row exists before readings arrive.
    if store.total() == 0:
        crop = cfg.get("cultivation", {}).get("crop", "unknown")
        for cid in dict.fromkeys(s["cid"] for s in sensors):  # distinct, order-preserving
            store.append(events.cultivation_started(datetime.now(), cid, crop))

    background = None
    pub_store = None
    if args.publish:
        srv = cfg.get("server", {})
        url = args.server_url or srv.get("url", "http://localhost:5080/api/telemetry/events")
        pub_store = EventLog(args.db, check_same_thread=False)  # publisher's own connection
        publisher = TwinPublisher(pub_store, RestTransport(url), batch_size=srv.get("batch_size", 200))
        background = BackgroundPublisher(publisher, interval_seconds=srv.get("publish_interval_seconds", 2.0))
        background.start()
        log.info("publishing to %s (background thread)", url)

    devices = ", ".join(f"{s['label']}->{s['cid']}" for s in sensors)
    log.info("monitoring %s @ %s baud %d -> %s  (Ctrl-C to stop)", devices, port, baud, args.db)

    polls = 0
    try:
        while args.count == 0 or polls < args.count:
            now = datetime.now()
            for s in sensors:
                readings = s["sensor"].read()
                for r in readings:
                    store.append(events.reading(now, s["cid"], r.sensor, r.value, r.unit, r.quality))
                summary = "  ".join(f"{r.sensor}={r.value}{r.unit}[{r.quality}]" for r in readings)
                print(f"{now:%H:%M:%S} {s['label']:>8} -> {summary}")
            polls += 1
            if args.count and polls >= args.count:
                break
            time.sleep(args.interval)
    except KeyboardInterrupt:
        print()
        log.info("stopping after %d polls", polls)
    finally:
        if background is not None:
            rep = background.stop()  # joins the thread + final catch-up drain
            log.info("publish outbox: %d sent this run, %d still buffered%s",
                     rep.sent, rep.buffered, "" if rep.ok else f" (delivery failing: {rep.error})")
            pub_store.close()
        store.close()

    return 0


if __name__ == "__main__":
    sys.exit(main())
