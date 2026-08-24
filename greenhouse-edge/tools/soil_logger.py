#!/usr/bin/env python3
"""Dead-simple soil-probe logger — read RS485, append every reading to a file.

Runs on the Pi only (needs `minimalmodbus`). Reads the 7-in-1 soil probe through
the SAME production stack the control loop uses (MinimalModbusReader ->
ModbusSensor), so what lands in the file is already scaled, calibrated and
quality-tagged — not raw registers.

    python tools/soil_logger.py                       # config.json settings, ./soil_log.csv
    python tools/soil_logger.py --address 1 --interval 5
    python tools/soil_logger.py --file /home/pi/soil.csv --count 100

Output is tidy CSV, one row per metric per poll:

    timestamp,sensor,value,unit,quality
    2026-08-09T14:03:11,soil_moisture,42.3,%,ok
    2026-08-09T14:03:11,soil_temperature,19.4,C,ok
    ...

ModbusSensor never raises (a silent device becomes quality=stale/fault), so this
logger keeps running unattended through timeouts and CRC hiccups — the file is
the record of what happened, including the gaps.
"""

from __future__ import annotations

import argparse
import csv
import json
import sys
import time
from datetime import datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_CONFIG = REPO_ROOT / "config.json"
CSV_HEADER = ["timestamp", "sensor", "value", "unit", "quality"]


def _load_rs485(config_path: Path) -> dict:
    """Pull the rs485 block from config.json; fall back to sane defaults."""
    try:
        cfg = json.loads(config_path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return {}
    return cfg.get("rs485", {})


def main() -> int:
    rs485 = _load_rs485(DEFAULT_CONFIG)

    parser = argparse.ArgumentParser(description="Log RS485 soil-probe readings to a CSV file")
    parser.add_argument("--file", type=Path, default=Path("soil_log.csv"),
                        help="output CSV, appended to (default ./soil_log.csv)")
    parser.add_argument("--port", default=rs485.get("port", "/dev/serial0"))
    parser.add_argument("--address", type=int, default=rs485.get("soil", {}).get("address", 1))
    parser.add_argument("--baudrate", type=int, default=rs485.get("baudrate", 9600))
    parser.add_argument("--interval", type=float, default=5.0, help="seconds between polls")
    parser.add_argument("--count", type=int, default=0, help="number of polls, 0 = forever")
    parser.add_argument("--timeout", type=float, default=0.5)
    args = parser.parse_args()

    # Imported here (not at module top) so the file stays importable off-Pi.
    from greenhouse.devices.modbus_reader import (SOIL_PROBE_FUNCTIONCODE,
                                                  SOIL_PROBE_REGISTERS,
                                                  MinimalModbusReader)
    from greenhouse.devices.sensor import DEFAULT_SOIL_SPECS, ModbusSensor

    reader = MinimalModbusReader(args.port, args.address, SOIL_PROBE_REGISTERS,
                                 baudrate=args.baudrate, timeout=args.timeout,
                                 functioncode=SOIL_PROBE_FUNCTIONCODE)
    sensor = ModbusSensor(reader, DEFAULT_SOIL_SPECS)

    write_header = not args.file.exists() or args.file.stat().st_size == 0
    print(f"logging soil @ {args.port} addr {args.address} -> {args.file}  (Ctrl-C to stop)")

    # Line-buffered append + flush per poll: pull the power and you lose at most
    # the reading in flight, never the whole run.
    with args.file.open("a", newline="", encoding="utf-8") as fh:
        writer = csv.writer(fh)
        if write_header:
            writer.writerow(CSV_HEADER)
            fh.flush()

        polls = 0
        try:
            while args.count == 0 or polls < args.count:
                ts = datetime.now().isoformat(timespec="seconds")
                for r in sensor.read():
                    writer.writerow([ts, r.sensor, r.value, r.unit, r.quality])
                    print(f"{ts}  {r.sensor}={r.value}{r.unit} [{r.quality}]")
                fh.flush()
                polls += 1
                if args.count and polls >= args.count:
                    break
                time.sleep(args.interval)
        except KeyboardInterrupt:
            print(f"\nstopped after {polls} polls -> {args.file}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
