"""Simulated soil moisture — the fake world the edge acts on.

Dead simple physics: moisture drifts down over time (evaporation + plant
uptake), and rises while water is flowing. This is not meant to be agronomically
accurate — it is a legible test harness that lets us run weeks of cultivation in
seconds and generate real Digital Twin data.

    moisture(t+dt) = clamp( moisture(t)
                            - decay_per_hour * hours
                            + (fill_per_hour * hours if watering else 0),
                            0, 100 )
"""

from __future__ import annotations


class SoilModel:
    def __init__(self, start_moisture: float, decay_per_hour: float, fill_per_hour: float) -> None:
        self.moisture = start_moisture
        self.decay_per_hour = decay_per_hour
        self.fill_per_hour = fill_per_hour

    def tick(self, dt_seconds: float, watering: bool) -> None:
        hours = dt_seconds / 3600.0
        self.moisture -= self.decay_per_hour * hours
        if watering:
            self.moisture += self.fill_per_hour * hours
        self.moisture = max(0.0, min(100.0, self.moisture))
