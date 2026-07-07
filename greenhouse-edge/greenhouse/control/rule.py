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

    def decide(self, moisture: float, currently_watering: bool) -> Decision:
        if currently_watering:
            if moisture >= self.stop_threshold:
                return Decision(False, f"moisture {moisture} >= stop {self.stop_threshold}")
            return Decision(True, f"moisture {moisture} < stop {self.stop_threshold}, keep watering")
        else:
            if moisture < self.start_threshold:
                return Decision(True, f"moisture {moisture} < start {self.start_threshold}")
            return Decision(False, f"moisture {moisture} >= start {self.start_threshold}, sufficient")
