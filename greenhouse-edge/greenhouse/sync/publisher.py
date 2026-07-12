"""TwinPublisher — outbox-pattern shipping of Twin events to the server.

The local append-only log IS the buffer. The publisher reads events past the
last-delivered watermark, ships a batch, and advances the watermark ONLY on
success. If the transport fails (server or network down), the watermark stays
put and the same events retry next cycle. Meanwhile the control loop keeps
sensing, deciding, acting, and logging — publishing never blocks it. That is
the DEC-004 "keep running safely offline" guarantee made concrete.

    local log (append-only)                 server
    ┌───────────────────────┐   batch       ┌──────────────┐
    │ ... id 41 42 43 44 45  │──────────────►│  ingest      │
    │        ▲watermark=42   │   HTTP 200    └──────────────┘
    └────────┼───────────────┘      │
             └── advance to 45 ◄────┘  (only on success)

Delivery is at-least-once: a crash between a successful POST and the watermark
write would re-send that batch next run. Server-side dedup (ToDo Faza 1) makes
it exactly-once; until then duplicates are possible in that narrow window.
"""

from __future__ import annotations

import json
import logging
import threading
from dataclasses import dataclass

from .transport import Transport, TransportError

log = logging.getLogger(__name__)


@dataclass
class PublishReport:
    sent: int
    ok: bool
    buffered: int
    error: str = ""


def _to_wire(row: tuple) -> dict:
    # row = (id, ts, cultivation_id, type, payload_json)
    _id, ts, cid, type_, payload = row
    return {"ts": ts, "cultivationId": cid, "type": type_, "payload": json.loads(payload)}


class TwinPublisher:
    def __init__(self, log, transport: Transport, batch_size: int = 200, name: str = "server") -> None:
        self.log = log
        self.transport = transport
        self.batch_size = batch_size
        self.name = name

    def publish_once(self) -> PublishReport:
        """Ship at most one batch. Advances the watermark only on success."""
        watermark = self.log.get_watermark(self.name)
        rows = self.log.events_after(watermark, self.batch_size)
        if not rows:
            return PublishReport(sent=0, ok=True, buffered=0)

        batch = [_to_wire(r) for r in rows]
        try:
            self.transport.send(batch)
        except TransportError as e:
            # Not delivered — leave the watermark; these events retry next time.
            return PublishReport(sent=0, ok=False,
                                 buffered=self.log.count_after(watermark), error=str(e))

        last_id = rows[-1][0]
        self.log.set_watermark(last_id, self.name)
        return PublishReport(sent=len(rows), ok=True, buffered=self.log.count_after(last_id))

    def drain(self, max_batches: int = 10_000) -> PublishReport:
        """Ship batches until caught up or a failure stops us."""
        total_sent = 0
        for _ in range(max_batches):
            rep = self.publish_once()
            total_sent += rep.sent
            if not rep.ok:
                return PublishReport(total_sent, ok=False, buffered=rep.buffered, error=rep.error)
            if rep.buffered == 0:
                return PublishReport(total_sent, ok=True, buffered=0)
        remaining = self.log.count_after(self.log.get_watermark(self.name))
        return PublishReport(total_sent, ok=True, buffered=remaining)


class BackgroundPublisher:
    """Runs a TwinPublisher on its own thread so publishing never blocks control.

    DEC-004: the edge must keep sensing/deciding/acting even when the server is
    slow or unreachable. Draining the outbox involves network I/O, so it must
    not share the control-loop thread. This wraps a publisher, drains it every
    `interval_seconds`, and does a final catch-up drain on `stop()`.

    The wrapped publisher must hold its **own** EventLog connection (opened with
    check_same_thread=False) — see run.py.
    """

    def __init__(self, publisher: TwinPublisher, interval_seconds: float = 2.0) -> None:
        self._pub = publisher
        self._interval = interval_seconds
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None
        self._total_sent = 0
        self._last = PublishReport(sent=0, ok=True, buffered=0)

    def start(self) -> None:
        self._thread = threading.Thread(target=self._run, name="twin-publisher", daemon=True)
        self._thread.start()

    def _run(self) -> None:
        while not self._stop.is_set():
            try:
                self._drain_once()
            except Exception:
                # The thread must survive anything — a silently dead publisher
                # means the backlog grows with no signal (worse than a crash).
                # TransportError is already handled inside publish_once; this
                # catches the rest (e.g. a broken SQLite connection).
                log.exception("publisher cycle failed; will retry next interval")
            self._stop.wait(self._interval)

    def _drain_once(self) -> None:
        rep = self._pub.drain()
        # Log only on state change, so a long outage is two lines, not thousands.
        if not rep.ok and self._last.ok:
            log.warning("delivery failing, buffering locally: %s (%d events waiting)",
                        rep.error, rep.buffered)
        elif rep.ok and not self._last.ok:
            log.info("delivery recovered (%d sent, backlog %d)", rep.sent, rep.buffered)
        self._total_sent += rep.sent
        self._last = rep

    def stop(self) -> PublishReport:
        """Signal the thread to stop, join it, then drain once more to catch up."""
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=self._interval + 10.0)
        try:
            self._drain_once()  # final catch-up, on the caller's thread (no overlap)
        except Exception:
            log.exception("final catch-up drain failed")
        return PublishReport(self._total_sent, self._last.ok, self._last.buffered, self._last.error)
