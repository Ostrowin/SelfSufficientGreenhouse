"""Control loop — one tick of the closed irrigation loop.

    read sensor ─► log READING
        │
        ▼
    rule.decide ─► log DECISION
        │
        ▼
    guardian.review ─► log SAFETY_EVENT(s)   (can veto / force-close)
        │
        ▼
    actuate valve ─► log COMMAND + COMMAND_RESULT
        │
        ▼
    advance simulated world by dt

The loop owns no policy of its own. All judgment lives in the rule; all limits
live in the guardian; the loop just sequences them and records everything to the
Digital Twin.
"""

from __future__ import annotations

from datetime import datetime, timedelta

from ..twin import events
from ..twin.event_log import EventLog
from .rule import IrrigationRule
from .safety import SafetyGuardian


class ControlLoop:
    def __init__(
        self,
        cultivation_id: str,
        tick_seconds: int,
        sensor,
        valve,
        soil,
        rule: IrrigationRule,
        guardian: SafetyGuardian,
        log: EventLog,
        start_time: datetime,
    ) -> None:
        self.cid = cultivation_id
        self.dt = tick_seconds
        self.sensor = sensor
        self.valve = valve
        self.soil = soil
        self.rule = rule
        self.guardian = guardian
        self.log = log
        self.sim_time = start_time
        self.watering = False

    def tick(self) -> None:
        t = self.sim_time

        # 1. Sense
        r = self.sensor.read()
        self.log.append(events.reading(t, self.cid, r.sensor, r.value, r.unit, r.quality))

        # 2. Decide
        d = self.rule.decide(r.value, self.watering)
        action = "water" if d.want_open else "idle"
        self.log.append(events.decision(
            t, self.cid, self.rule.name,
            {"moisture": r.value, "watering": self.watering}, action, d.reason,
        ))

        # 3. Safety review (authoritative — may override the rule)
        result = self.guardian.review(t, r.value, d.want_open, self.dt)
        for check, act, reason in result.events:
            self.log.append(events.safety_event(t, self.cid, check, act, reason))

        # 4. Actuate (only on state change)
        if result.final_open != self.valve.is_open:
            cmd = "open" if result.final_open else "close"
            self.valve.set(result.final_open)
            self.log.append(events.command(
                t, self.cid, "water_valve", cmd,
                domain="irrigation", command_type=f"valve.{cmd}"))
            self.log.append(events.command_result(t, self.cid, "water_valve", cmd, ok=True))
        self.watering = result.final_open

        # 5. Advance the simulated world over this tick
        self.soil.tick(self.dt, self.valve.flow_on())
        self.sim_time = t + timedelta(seconds=self.dt)
