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

from ..devices.sensor import SOIL_MOISTURE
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

        # 1. Sense — one poll may yield several metrics (e.g. the RS485 soil probe).
        readings = self.sensor.read()
        for r in readings:
            self.log.append(events.reading(t, self.cid, r.sensor, r.value, r.unit, r.quality))

        # The irrigation loop is driven by soil moisture; other metrics are
        # recorded to the Twin now and consumed by later phases (Nutrient, etc.).
        moisture = self._moisture(readings)

        # 2. Decide
        d = self.rule.decide(moisture, self.watering)
        action = "water" if d.want_open else "idle"
        self.log.append(events.decision(
            t, self.cid, self.rule.name,
            {"moisture": moisture, "watering": self.watering}, action, d.reason,
        ))

        # 3. Safety review (authoritative — may override the rule)
        result = self.guardian.review(t, moisture, d.want_open, self.dt)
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

    @staticmethod
    def _moisture(readings) -> float:
        """Pull the soil-moisture value out of a poll's readings.

        The irrigation loop cannot run without it, so its absence is a
        programming/config error, not a runtime condition to paper over.
        """
        for r in readings:
            if r.sensor == SOIL_MOISTURE:
                return r.value
        raise ValueError(f"no {SOIL_MOISTURE!r} reading in this poll: {readings!r}")
