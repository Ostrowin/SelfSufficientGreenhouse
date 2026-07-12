"""Simulated greenhouse air — the fake world for the climate loop.

Same philosophy as SoilModel: legible arithmetic, not agronomy. The sun heats
the air during day hours and nights cool it; the fan cools and dries; watering
adds humidity — which is precisely the conflict the Arbiter referees.
"""

from __future__ import annotations


class AirModel:
    def __init__(
        self,
        temperature: float,
        humidity: float,
        *,
        day_heat_per_hour: float = 2.0,
        night_cool_per_hour: float = 1.5,
        fan_cool_per_hour: float = 4.0,
        fan_dry_per_hour: float = 6.0,
        watering_humidify_per_hour: float = 10.0,
        passive_dry_per_hour: float = 1.0,
        day_start_hour: int = 8,
        day_end_hour: int = 20,
    ) -> None:
        self.temperature = temperature
        self.humidity = humidity
        self.day_heat_per_hour = day_heat_per_hour
        self.night_cool_per_hour = night_cool_per_hour
        self.fan_cool_per_hour = fan_cool_per_hour
        self.fan_dry_per_hour = fan_dry_per_hour
        self.watering_humidify_per_hour = watering_humidify_per_hour
        self.passive_dry_per_hour = passive_dry_per_hour
        self.day_start_hour = day_start_hour
        self.day_end_hour = day_end_hour

    def tick(self, dt_seconds: float, hour: int, fan_on: bool, watering: bool) -> None:
        hours = dt_seconds / 3600.0

        if self.day_start_hour <= hour < self.day_end_hour:
            self.temperature += self.day_heat_per_hour * hours   # sun
        else:
            self.temperature -= self.night_cool_per_hour * hours  # night

        if fan_on:
            self.temperature -= self.fan_cool_per_hour * hours
            self.humidity -= self.fan_dry_per_hour * hours

        if watering:
            self.humidity += self.watering_humidify_per_hour * hours
        else:
            self.humidity -= self.passive_dry_per_hour * hours

        self.humidity = max(0.0, min(100.0, self.humidity))
