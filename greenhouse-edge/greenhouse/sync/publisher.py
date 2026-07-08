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
from dataclasses import dataclass

from .transport import Transport, TransportError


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
