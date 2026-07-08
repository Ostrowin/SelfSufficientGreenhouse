"""Digital Twin event model.

Everything the edge does is recorded as an append-only stream of typed events.
This log IS the Digital Twin in its v0 form. The schema here is the one thing
that is expensive to change later, so keep it stable and additive.

Event shape (one row per event):

    ts              ISO-8601 simulated timestamp
    cultivation_id  which cultivation this belongs to
    type            one of EventType
    payload         type-specific dict (stored as JSON)
"""

from __future__ import annotations

from dataclasses import dataclass, field
from datetime import datetime
from enum import Enum


class EventType(str, Enum):
    CULTIVATION_STARTED = "cultivation_started"
    READING = "reading"
    DECISION = "decision"
    COMMAND = "command"
    COMMAND_RESULT = "command_result"
    SAFETY_EVENT = "safety_event"


@dataclass
class Event:
    ts: str
    cultivation_id: str
    type: str
    payload: dict = field(default_factory=dict)


def _iso(t: datetime) -> str:
    return t.replace(microsecond=0).isoformat()


def cultivation_started(t: datetime, cid: str, crop: str) -> Event:
    return Event(_iso(t), cid, EventType.CULTIVATION_STARTED, {"crop": crop})


def reading(t: datetime, cid: str, sensor: str, value: float, unit: str, quality: str) -> Event:
    return Event(_iso(t), cid, EventType.READING,
                 {"sensor": sensor, "value": value, "unit": unit, "quality": quality})


def decision(t: datetime, cid: str, rule: str, inputs: dict, action: str, reason: str) -> Event:
    return Event(_iso(t), cid, EventType.DECISION,
                 {"rule": rule, "inputs": inputs, "action": action, "reason": reason})


def command(t: datetime, cid: str, actuator: str, command: str,
            domain: str, command_type: str) -> Event:
    # `domain` + `command_type` are the fields the server's Safety Guardian
    # validates on. `actuator` + `command` stay for local readability.
    return Event(_iso(t), cid, EventType.COMMAND,
                 {"domain": domain, "command_type": command_type,
                  "actuator": actuator, "command": command})


def command_result(t: datetime, cid: str, actuator: str, command: str, ok: bool, detail: str = "") -> Event:
    return Event(_iso(t), cid, EventType.COMMAND_RESULT,
                 {"actuator": actuator, "command": command, "ok": ok, "detail": detail})


def safety_event(t: datetime, cid: str, check: str, action: str, reason: str) -> Event:
    return Event(_iso(t), cid, EventType.SAFETY_EVENT,
                 {"check": check, "action": action, "reason": reason})
