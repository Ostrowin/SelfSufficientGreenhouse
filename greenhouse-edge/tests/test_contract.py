"""Schema contract test — the edge half of the golden-file guard.

`docs/twin-schema.md` is the single source of truth for the wire format, and
`docs/twin-schema.examples.json` is its executable form: one golden event per
contract type. This test builds the same events through the edge's own
factories, pushes them through the REAL wire path (EventLog -> outbox rows ->
`_to_wire`), and requires byte-for-byte-equivalent JSON structures.

The server pins the same file from the other side (SchemaContractTests in
greenhouse-server), so the two codebases cannot drift apart silently again —
that already happened once (`sensor_reading`/`sensorId` vs `reading`/`sensor`).
"""

import json
import unittest
from datetime import datetime
from pathlib import Path

from greenhouse.sync.publisher import _to_wire
from greenhouse.twin import events
from greenhouse.twin.event_log import EventLog

GOLDEN_PATH = Path(__file__).resolve().parents[2] / "docs" / "twin-schema.examples.json"

ENVELOPE_KEYS = {"ts", "cultivationId", "type", "payload"}
CONTRACT_TYPES = {
    "cultivation_started", "reading", "decision",
    "command", "command_result", "safety_event",
}


def load_golden() -> list[dict]:
    with open(GOLDEN_PATH, "r", encoding="utf-8") as f:
        return json.load(f)["events"]


def build_golden_events() -> list[events.Event]:
    """The same six events, built through the edge's own factories."""
    cid = "cult-golden"

    def t(minute: int) -> datetime:
        return datetime(2026, 7, 1, 6, minute, 0)

    return [
        events.cultivation_started(t(0), cid, "tomato"),
        events.reading(t(5), cid, "soil_moisture", 41.3, "%", "ok"),
        events.decision(
            t(5), cid, "threshold_hysteresis",
            {"moisture": 41.3, "watering": False},
            "idle", "moisture 41.3 >= start 40.0, sufficient",
        ),
        events.command(t(10), cid, "water_valve", "open",
                       domain="irrigation", command_type="valve.open"),
        events.command_result(t(10), cid, "water_valve", "open", ok=True),
        events.safety_event(t(25), cid, "max_daily_volume", "veto_open",
                            "daily volume 20.0L >= cap 20.0L"),
    ]


class TestWireContract(unittest.TestCase):
    def test_golden_file_exists_next_to_the_contract(self):
        self.assertTrue(GOLDEN_PATH.is_file(),
                        f"golden examples missing: {GOLDEN_PATH}")

    def test_golden_covers_every_contract_event_type(self):
        types = [e["type"] for e in load_golden()]
        self.assertEqual(set(types), CONTRACT_TYPES,
                         "golden file must hold exactly one example per contract type")
        self.assertEqual(len(types), len(set(types)), "one example per type, no duplicates")

    def test_every_golden_event_has_exactly_the_envelope(self):
        for e in load_golden():
            self.assertEqual(set(e.keys()), ENVELOPE_KEYS, f"envelope drift in: {e}")
            self.assertIsInstance(e["payload"], dict,
                                  "payload is nested JSON, never a stringified blob")

    def test_edge_wire_output_matches_golden_exactly(self):
        """Factories -> append-only log -> outbox row -> wire dict == golden."""
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        for event in build_golden_events():
            log.append(event)

        wire = [_to_wire(row) for row in log.events_after(0, 100)]

        self.assertEqual(wire, load_golden(),
                         "edge wire output drifted from docs/twin-schema.examples.json — "
                         "either fix the producer or evolve the contract on BOTH sides")


if __name__ == "__main__":
    unittest.main()
