#!/usr/bin/env python3
"""Edge entrypoint — run the simulated control loop end to end.

    python run.py                          # fresh 7-day run (local Twin only)
    python run.py --scenario stuck-valve   # inject a stuck valve on day 3
    python run.py --publish                # also ship events to the .NET server
    python run.py --publish --transport mqtt   # ship over MQTT (needs paho-mqtt + broker)
    python run.py --resume                 # keep twin.db, restore Guardian state
    python run.py --log-file edge.log      # rotating file log next to console

By default each run starts a FRESH Twin so the demo is reproducible. With
--resume the database is kept and the Safety Guardian's persisted state
(latched fault, daily water budget) is restored — that is the safe-boot
behaviour the real Pi will use. Swap the Sim* devices for real GPIO drivers
later and the rest of this file is unchanged.
"""

from __future__ import annotations

import argparse
import json
import logging
import logging.handlers
import os
import sys
from datetime import datetime, timedelta

from greenhouse.control.arbiter import Arbiter
from greenhouse.control.climate import FanRule
from greenhouse.control.loop import ControlLoop
from greenhouse.control.rule import rule_from_config
from greenhouse.control.safety import SafetyGuardian
from greenhouse.devices.actuator import SimFan, SimValve
from greenhouse.devices.sensor import DEFAULT_AIR_SPECS, DEFAULT_SOIL_SPECS, ModbusSensor
from greenhouse.sim.air_model import AirModel
from greenhouse.sim.modbus_bus import SimModbusBus, air_probe_registers, soil_probe_registers
from greenhouse.sim.soil_model import SoilModel
from greenhouse.sync.publisher import BackgroundPublisher, TwinPublisher
from greenhouse.sync.transport import MqttTransport, RestTransport
from greenhouse.twin import events
from greenhouse.twin.event_log import EventLog

log = logging.getLogger("edge")

# Config keys the loop cannot run without. Checked up front so a typo fails
# with a readable message instead of a KeyError mid-run (under systemd that
# would be a silent crash loop).
REQUIRED_CONFIG = [
    "cultivation.id", "cultivation.crop",
    "simulation.tick_seconds", "simulation.run_days",
    "simulation.start_moisture", "simulation.start_time",
    "soil.decay_per_hour", "soil.fill_per_hour",
    "rule", "safety",
]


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
    with open(path, "r", encoding="utf-8") as f:
        cfg = json.load(f)
    missing = []
    for dotted in REQUIRED_CONFIG:
        node = cfg
        for key in dotted.split("."):
            if not isinstance(node, dict) or key not in node:
                missing.append(dotted)
                break
            node = node[key]
    if missing:
        sys.exit(f"config error in {path}: missing keys: {', '.join(missing)}")
    return cfg


def build_transport(args, srv: dict):
    if args.transport == "mqtt":
        mq = srv.get("mqtt", {})
        return MqttTransport(
            host=mq.get("host", "localhost"),
            port=mq.get("port", 1883),
            topic=mq.get("topic", "greenhouse/events"),
        )
    url = args.server_url or srv.get("url", "http://localhost:5080/api/telemetry/events")
    return RestTransport(url)


def main() -> None:
    parser = argparse.ArgumentParser(description="SSGreenhouse edge")
    parser.add_argument("--config", default="config.json")
    parser.add_argument("--db", default="twin.db")
    parser.add_argument("--scenario", choices=["normal", "stuck-valve", "probe-timeout"], default="normal")
    parser.add_argument("--publish", action="store_true",
                        help="ship Twin events to the .NET server (outbox publisher)")
    parser.add_argument("--server-url", default=None,
                        help="override the REST ingest URL from config")
    parser.add_argument("--transport", choices=["rest", "mqtt"], default="rest",
                        help="how --publish ships events (mqtt needs paho-mqtt + a broker)")
    parser.add_argument("--cultivation-id", default=None,
                        help="override the cultivation id from config")
    parser.add_argument("--resume", action="store_true",
                        help="keep the existing Twin db and restore Guardian state (safe boot)")
    parser.add_argument("--log-file", default=None,
                        help="also log to this file (rotating, 3x1MB)")
    args = parser.parse_args()

    setup_logging(args.log_file)
    cfg = load_config(args.config)
    sim = cfg["simulation"]
    cid = args.cultivation_id or cfg["cultivation"]["id"]

    # Fresh Twin by default so the demo is reproducible; --resume keeps history
    # and restores runtime state, the way the real Pi will boot.
    if not args.resume and os.path.exists(args.db):
        os.remove(args.db)

    start_time = datetime.fromisoformat(sim["start_time"])
    soil = SoilModel(sim["start_moisture"], cfg["soil"]["decay_per_hour"], cfg["soil"]["fill_per_hour"])

    # Simulated RS485 bus: the probes are read through the PRODUCTION
    # ModbusSensor driver — only the wire is fake (sim/modbus_bus.py). Real
    # hardware swaps the bus readers for MinimalModbusReader; nothing above
    # the reader changes (DEC-005: everything on one Modbus bus).
    rs485 = cfg.get("rs485", {})
    soil_address = rs485.get("soil", {}).get("address", 1)
    air_address = rs485.get("air", {}).get("address", 2)
    bus = SimModbusBus()
    bus.add_device(soil_address, soil_probe_registers(soil))
    sensor = ModbusSensor(bus.reader(soil_address), DEFAULT_SOIL_SPECS)
    valve = SimValve()
    rule = rule_from_config(cfg["rule"])
    guardian = SafetyGuardian(**cfg["safety"])
    log_store = EventLog(args.db)

    # Safe boot: restore what must survive a restart, then force actuators closed.
    if args.resume:
        state = log_store.get_state_json("guardian")
        if state:
            guardian.restore(state)
            log.info("guardian state restored: latched=%s, volume_today=%.2fL",
                     guardian.fault_latched, guardian.volume_today_l)
    else:
        log_store.append(events.cultivation_started(start_time, cid, cfg["cultivation"]["crop"]))

    # Optional climate domain (Phase 2): second loop brings the Arbiter with it.
    air = fan = air_sensor = fan_rule = arbiter = None
    if "climate" in cfg:
        climate = cfg["climate"]
        air = AirModel(**climate["air"])
        fan = SimFan()
        bus.add_device(air_address, air_probe_registers(air))
        air_sensor = ModbusSensor(bus.reader(air_address), DEFAULT_AIR_SPECS)
        fan_rule = FanRule(**climate["fan_rule"])
        arbiter = Arbiter()

    loop = ControlLoop(
        cultivation_id=cid,
        tick_seconds=sim["tick_seconds"],
        sensor=sensor, valve=valve, soil=soil,
        rule=rule, guardian=guardian, log=log_store,
        start_time=start_time,
        air_sensor=air_sensor, fan=fan, air=air, fan_rule=fan_rule, arbiter=arbiter,
    )
    loop.safe_boot()

    # Optional outbox publisher on its own thread — a slow or unreachable
    # server can never stall the control loop (DEC-004).
    background = None
    log_pub = None
    if args.publish:
        srv = cfg.get("server", {})
        transport = build_transport(args, srv)
        log_pub = EventLog(args.db, check_same_thread=False)
        publisher = TwinPublisher(log_pub, transport, batch_size=srv.get("batch_size", 200))
        background = BackgroundPublisher(publisher, interval_seconds=srv.get("publish_interval_seconds", 2.0))
        background.start()
        log.info("publishing via %s (background thread)", type(transport).__name__)

    total_ticks = int(sim["run_days"] * 24 * 3600 / sim["tick_seconds"])
    fault_time = start_time + timedelta(days=3) if args.scenario == "stuck-valve" else None
    fault_injected = False
    # probe-timeout: the soil probe goes silent for 2 h on day 2 — the driver
    # degrades stale -> fault, the loop enters the safe state, then recovers.
    probe_down = start_time + timedelta(days=2) if args.scenario == "probe-timeout" else None
    probe_up = probe_down + timedelta(hours=2) if probe_down else None
    probe_failed = probe_restored = False

    try:
        for _ in range(total_ticks):
            if fault_time is not None and not fault_injected and loop.sim_time >= fault_time:
                valve.stuck = True
                fault_injected = True
                log.warning("FAULT INJECTED at %s: water valve stuck (no flow)", loop.sim_time.isoformat())
            if probe_down is not None and not probe_failed and loop.sim_time >= probe_down:
                bus.fail(soil_address)
                probe_failed = True
                log.warning("FAULT INJECTED at %s: soil probe silent (Modbus timeout)", loop.sim_time.isoformat())
            if probe_up is not None and not probe_restored and loop.sim_time >= probe_up:
                bus.restore(soil_address)
                probe_restored = True
                log.info("soil probe back online at %s", loop.sim_time.isoformat())
            loop.tick()
    except Exception:
        # tick() already force-closed the actuators (crash safety); make the
        # failure loud and let the process die — systemd restarts it later.
        log.exception("control loop died; actuators were forced closed")
        raise
    finally:
        if background is not None:
            last_publish = background.stop()  # joins the thread, final catch-up drain
            log_pub.close()
        else:
            last_publish = None

    _print_summary(log_store, soil, guardian, args, last_publish)
    log_store.close()


def _print_summary(log_store: EventLog, soil: SoilModel, guardian: SafetyGuardian, args, publish=None) -> None:
    counts = log_store.count_by_type()
    commands = log_store.of_type("command")
    waterings = sum(1 for _, p in commands if p["command"] == "open")
    safety = log_store.of_type("safety_event")

    print("\n" + "=" * 60)
    print(f"  SSGreenhouse edge  ({args.scenario})")
    print("=" * 60)
    print(f"  Twin database        : {args.db}")
    print(f"  Total events logged  : {log_store.total()}")
    for etype, n in sorted(counts.items()):
        print(f"      {etype:<22}: {n}")
    print(f"  Watering sessions    : {waterings}")
    print(f"  Safety events        : {len(safety)}")
    print(f"  Final soil moisture  : {soil.moisture:.1f}%")
    print(f"  Water used today     : {guardian.volume_today_l:.2f} L")
    print(f"  Latched fault        : {guardian.fault_reason or 'none'}")
    if publish is not None:
        status = "ok" if publish.ok else f"FAILED ({publish.error})"
        print(f"  Published to server  : {publish.sent} sent, {publish.buffered} buffered [{status}]")
    if safety:
        print("\n  --- safety events ---")
        for ts, p in safety:
            print(f"    [{ts}] {p['action']:<16} {p['check']:<20} {p['reason']}")
    print("=" * 60)
    print("  Inspect the Twin:  python report.py --db " + args.db)
    print()


if __name__ == "__main__":
    main()
