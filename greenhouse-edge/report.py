#!/usr/bin/env python3
"""Read the Digital Twin and print a per-day irrigation summary.

    python report.py --db twin.db

This queries the same SQLite store the loop wrote to. It proves the Twin is a
usable source of truth — the exact thing later optimization will read from.
"""

from __future__ import annotations

import argparse
import sqlite3
from collections import defaultdict


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--db", default="twin.db")
    args = parser.parse_args()

    conn = sqlite3.connect(args.db)

    # Moisture range per day from READING events.
    rows = conn.execute(
        """
        SELECT substr(ts, 1, 10) AS day,
               MIN(json_extract(payload, '$.value')) AS min_m,
               MAX(json_extract(payload, '$.value')) AS max_m,
               COUNT(*) AS readings
        FROM events
        WHERE type = 'reading' AND json_extract(payload, '$.sensor') = 'soil_moisture'
        GROUP BY day ORDER BY day
        """
    ).fetchall()

    # Valve opens per day from COMMAND events.
    opens = defaultdict(int)
    for (day,) in conn.execute(
        "SELECT substr(ts,1,10) FROM events WHERE type='command' "
        "AND json_extract(payload,'$.command')='open'"
    ).fetchall():
        opens[day] += 1

    # Safety events per day.
    trips = defaultdict(int)
    for (day,) in conn.execute(
        "SELECT substr(ts,1,10) FROM events WHERE type='safety_event'"
    ).fetchall():
        trips[day] += 1

    print(f"\n  Digital Twin report — {args.db}\n")
    print(f"  {'day':<12}{'moisture min–max':<20}{'waterings':<12}{'safety':<8}")
    print("  " + "-" * 50)
    for day, min_m, max_m, _readings in rows:
        rng = f"{min_m:.0f}% – {max_m:.0f}%"
        print(f"  {day:<12}{rng:<20}{opens.get(day, 0):<12}{trips.get(day, 0):<8}")
    print()
    conn.close()


if __name__ == "__main__":
    main()
