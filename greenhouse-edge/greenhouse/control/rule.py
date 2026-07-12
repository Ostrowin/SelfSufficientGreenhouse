"""Irrigation rule — the (dumb, deterministic) decision policy.

Hysteresis band: start watering when moisture drops below `start_threshold`,
keep watering until it reaches `stop_threshold`. The gap between the two stops
the valve from chattering on/off around a single setpoint.

This is deliberately simple and explainable. All learning/optimization lives on
the server side later; the edge just follows the rule.
"""

from __future__ import annotations

from dataclasses import dataclass


@dataclass
class Decision:
    want_open: bool
    reason: str


class IrrigationRule:
    name = "threshold_hysteresis"

    def __init__(self, start_threshold: float, stop_threshold: float) -> None:
        if start_threshold >= stop_threshold:
            raise ValueError("start_threshold must be below stop_threshold")
        self.start_threshold = start_threshold
        self.stop_threshold = stop_threshold

    def decide(self, moisture: float, currently_watering: bool, t=None) -> Decision:
        # `t` is unused here — the loop passes the clock so time-aware rules
        # (DayNightRule) can share this exact signature.
        if currently_watering:
            if moisture >= self.stop_threshold:
                return Decision(False, f"moisture {moisture} >= stop {self.stop_threshold}")
            return Decision(True, f"moisture {moisture} < stop {self.stop_threshold}, keep watering")
        else:
            if moisture < self.start_threshold:
                return Decision(True, f"moisture {moisture} < start {self.start_threshold}")
            return Decision(False, f"moisture {moisture} >= start {self.start_threshold}, sufficient")


class DayNightRule:
    """Two threshold sets: one for day, one for night (e.g. water less after
    dark, when evaporation is low). Which set decided is part of the reason —
    explainability is a product requirement, not polish.
    """

    name = "threshold_hysteresis_day_night"

    def __init__(self, day: IrrigationRule, night: IrrigationRule,
                 day_start_hour: int = 6, day_end_hour: int = 22) -> None:
        if not (0 <= day_start_hour < day_end_hour <= 24):
            raise ValueError("day hours must satisfy 0 <= start < end <= 24")
        self.day = day
        self.night = night
        self.day_start_hour = day_start_hour
        self.day_end_hour = day_end_hour

    def decide(self, moisture: float, currently_watering: bool, t) -> Decision:
        if t is None:
            raise ValueError("DayNightRule needs the current time to pick a threshold set")
        is_day = self.day_start_hour <= t.hour < self.day_end_hour
        label, active = ("day", self.day) if is_day else ("night", self.night)
        d = active.decide(moisture, currently_watering)
        return Decision(d.want_open, f"[{label}] {d.reason}")


def rule_from_config(cfg: dict):
    """Build the irrigation rule from the `rule` config section.

    Flat shape (one set for the whole day):
        {"start_threshold": 40.0, "stop_threshold": 55.0}
    Day/night shape:
        {"day": {...}, "night": {...}, "day_start_hour": 6, "day_end_hour": 22}
    """
    if "day" in cfg or "night" in cfg:
        for key in ("day", "night"):
            if key not in cfg:
                raise ValueError(f"rule config: day/night mode needs both sets, missing '{key}'")
        return DayNightRule(
            day=IrrigationRule(cfg["day"]["start_threshold"], cfg["day"]["stop_threshold"]),
            night=IrrigationRule(cfg["night"]["start_threshold"], cfg["night"]["stop_threshold"]),
            day_start_hour=cfg.get("day_start_hour", 6),
            day_end_hour=cfg.get("day_end_hour", 22),
        )
    return IrrigationRule(cfg["start_threshold"], cfg["stop_threshold"])
