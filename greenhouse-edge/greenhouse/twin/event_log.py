"""Append-only event store backed by SQLite.

Boring by default: a single file, queryable with plain SQL, zero external
dependencies. The edge writes here locally; the TwinPublisher also ships these
events upward to the .NET server (REST now, MQTT later). The store is
append-only: no UPDATE, no DELETE. History is immutable truth.

The `sync_state` table holds a per-destination high-water mark (the id of the
last event confirmed delivered), which makes this log double as the publish
outbox: unsent events are simply those with id > watermark.
"""

from __future__ import annotations

import json
import sqlite3
from collections import Counter

from .events import Event


class EventLog:
    def __init__(self, path: str, check_same_thread: bool = True):
        # The background publisher opens its own EventLog on the same file from
        # another thread (check_same_thread=False). WAL lets one writer (the
        # control loop) and readers coexist; busy_timeout avoids "database is
        # locked" when the publisher writes its watermark.
        self.conn = sqlite3.connect(path, check_same_thread=check_same_thread)
        self.conn.execute("PRAGMA journal_mode=WAL")
        self.conn.execute("PRAGMA busy_timeout=5000")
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
        self.conn.execute(
            """
            CREATE TABLE IF NOT EXISTS sync_state (
                name        TEXT    PRIMARY KEY,
                watermark   INTEGER NOT NULL
            )
            """
        )
        # Small JSON key-value store for state that must survive a restart
        # (e.g. the Safety Guardian's latched fault and daily water budget).
        # Not part of the append-only event history — this is runtime state.
        self.conn.execute(
            """
            CREATE TABLE IF NOT EXISTS kv_state (
                name    TEXT    PRIMARY KEY,
                value   TEXT    NOT NULL
            )
            """
        )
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

    # --- outbox / publish support ---------------------------------------

    def events_after(self, after_id: int, limit: int) -> list[tuple]:
        """Unsent events (id > after_id), oldest first, capped at `limit`.

        Returns raw rows: (id, ts, cultivation_id, type, payload_json).
        """
        return self.conn.execute(
            "SELECT id, ts, cultivation_id, type, payload FROM events "
            "WHERE id > ? ORDER BY id ASC LIMIT ?",
            (after_id, limit),
        ).fetchall()

    def count_after(self, after_id: int) -> int:
        return self.conn.execute(
            "SELECT COUNT(*) FROM events WHERE id > ?", (after_id,)
        ).fetchone()[0]

    def get_watermark(self, name: str = "server") -> int:
        row = self.conn.execute(
            "SELECT watermark FROM sync_state WHERE name = ?", (name,)
        ).fetchone()
        return row[0] if row else 0

    def set_watermark(self, watermark: int, name: str = "server") -> None:
        self.conn.execute(
            "INSERT INTO sync_state (name, watermark) VALUES (?, ?) "
            "ON CONFLICT(name) DO UPDATE SET watermark = excluded.watermark",
            (name, watermark),
        )
        self.conn.commit()

    # --- restart-surviving runtime state ---------------------------------

    def set_state_json(self, name: str, obj: dict) -> None:
        self.conn.execute(
            "INSERT INTO kv_state (name, value) VALUES (?, ?) "
            "ON CONFLICT(name) DO UPDATE SET value = excluded.value",
            (name, json.dumps(obj)),
        )
        self.conn.commit()

    def get_state_json(self, name: str) -> dict | None:
        row = self.conn.execute(
            "SELECT value FROM kv_state WHERE name = ?", (name,)
        ).fetchone()
        return json.loads(row[0]) if row else None

    def close(self) -> None:
        self.conn.close()
