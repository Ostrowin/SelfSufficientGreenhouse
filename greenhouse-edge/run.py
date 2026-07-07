#!/usr/bin/env python3
"""Slice 0 entrypoint — run the simulated irrigation loop end to end.

    python run.py                       # normal 7-day run
    python run.py --scenario stuck-valve   # inject a stuck valve on day 3
    python run.py --db my.db --config config.json

Writes every reading/decision/command/safety event to a SQLite Digital Twin,
then prints a summary. Swap the Sim* devices for real GPIO devices later and the
rest of this file is unchanged.
"""

from __future__ import annotations

import argparse
import json
import os
from datetime import datetime, timedelta

from greenhouse.control.loop import ControlLoop
from greenhouse.control.rule import IrrigationRule
from greenhouse.control.safety import SafetyGuardian
from greenhouse.devices.actuator import SimValve
from greenhouse.devices.sensor import SimMoistureSensor
from greenhouse.sim.soil_model import SoilModel
from greenhouse.twin import events
from greenhouse.twin.event_log import EventLog


def load_config(path: str) -> dict:
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def main() -> None:
    parser = argparse.ArgumentParser(description="SSGreenhouse edge — Slice 0")
    parser.add_argument("--config", default="config.json")
    parser.add_argument("--db", default="twin.db")
    parser.add_argument("--scenario", choices=["normal", "stuck-valve"], default="normal")
    args = parser.parse_args()

    cfg = load_config(args.config)
    sim = cfg["simulation"]
    cid = cfg["cultivation"]["id"]

    # Fresh Twin each run so the demo is reproducible.
    if os.path.exists(args.db):
        os.remove(args.db)

    start_time = datetime.fromisoformat(sim["start_time"])
    soil = SoilModel(sim["start_moisture"], cfg["soil"]["decay_per_hour"], cfg["soil"]["fill_per_hour"])
    sensor = SimMoistureSensor(soil)
    valve = SimValve()
    rule = IrrigationRule(cfg["rule"]["start_threshold"], cfg["rule"]["stop_threshold"])
    guardian = SafetyGuardian(**cfg["safety"])
    log = EventLog(args.db)

    log.append(events.cultivation_started(start_time, cid, cfg["cultivation"]["crop"]))

    loop = ControlLoop(
        cultivation_id=cid,
        tick_seconds=sim["tick_seconds"],
        sensor=sensor,
        valve=valve,
        soil=soil,
        rule=rule,
        guardian=guardian,
        log=log,
        start_time=start_time,
    )

    total_ticks = int(sim["run_days"] * 24 * 3600 / sim["tick_seconds"])
    fault_time = start_time + timedelta(days=3) if args.scenario == "stuck-valve" else None
    fault_injected = False

    for _ in range(total_ticks):
        if fault_time is not None and not fault_injected and loop.sim_time >= fault_time:
            valve.stuck = True
            fault_injected = True
            print(f"[{loop.sim_time.isoformat()}]  >>> FAULT INJECTED: water valve stuck (no flow)")
        loop.tick()

    _print_summary(log, soil, guardian, args)
    log.close()


def _print_summary(log: EventLog, soil: SoilModel, guardian: SafetyGuardian, args) -> None:
    counts = log.count_by_type()
    commands = log.of_type("command")
    waterings = sum(1 for _, p in commands if p["command"] == "open")
    safety = log.of_type("safety_event")

    print("\n" + "=" * 60)
    print(f"  SSGreenhouse edge — Slice 0  ({args.scenario})")
    print("=" * 60)
    print(f"  Twin database        : {args.db}")
    print(f"  Total events logged  : {log.total()}")
    for etype, n in sorted(counts.items()):
        print(f"      {etype:<22}: {n}")
    print(f"  Watering sessions    : {waterings}")
    print(f"  Safety events        : {len(safety)}")
    print(f"  Final soil moisture  : {soil.moisture:.1f}%")
    print(f"  Water used today     : {guardian.volume_today_l:.2f} L")
    print(f"  Latched fault        : {guardian.fault_reason or 'none'}")
    if safety:
        print("\n  --- safety events ---")
        for ts, p in safety:
            print(f"    [{ts}] {p['action']:<12} {p['check']:<20} {p['reason']}")
    print("=" * 60)
    print("  Inspect the Twin:  python report.py --db " + args.db)
    print()


if __name__ == "__main__":
    main()
