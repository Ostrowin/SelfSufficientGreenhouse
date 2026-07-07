"""Append-only event store backed by SQLite.

Boring by default: a single file, queryable with plain SQL, zero external
dependencies. The edge writes here locally; a later slice will also publish
these events upward to the .NET server over MQTT. The store is append-only:
no UPDATE, no DELETE. History is immutable truth.
"""

from __future__ import annotations

import json
import sqlite3
from collections import Counter

from .events import Event


class EventLog:
    def __init__(self, path: str):
        self.conn = sqlite3.connect(path)
        self.conn.execute("PRAGMA journal_mode=WAL")
        self._init_schema()

    def _init_schema(self) -> None:
        self.conn.execute(
            """
            CREATE TABLE IF NOT EXISTS events (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                ts              TEXT    NOT NULL,
                cultivation_id  TEXT    NOT NULL,
                type            TEXT    NOT NULL,
                payload         TEXT    NOT NULL
            )
            """
        )
        self.conn.execute("CREATE INDEX IF NOT EXISTS idx_events_ts ON events(ts)")
        self.conn.execute("CREATE INDEX IF NOT EXISTS idx_events_type ON events(type)")
        self.conn.commit()

    def append(self, event: Event) -> None:
        self.conn.execute(
            "INSERT INTO events (ts, cultivation_id, type, payload) VALUES (?, ?, ?, ?)",
            (event.ts, event.cultivation_id, event.type, json.dumps(event.payload)),
        )
        self.conn.commit()

    def count_by_type(self) -> Counter:
        rows = self.conn.execute("SELECT type, COUNT(*) FROM events GROUP BY type").fetchall()
        return Counter({t: n for t, n in rows})

    def total(self) -> int:
        return self.conn.execute("SELECT COUNT(*) FROM events").fetchone()[0]

    def of_type(self, event_type: str) -> list[tuple[str, dict]]:
        rows = self.conn.execute(
            "SELECT ts, payload FROM events WHERE type = ? ORDER BY id", (event_type,)
        ).fetchall()
        return [(ts, json.loads(p)) for ts, p in rows]

    def close(self) -> None:
        self.conn.close()
