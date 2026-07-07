"""Sensor abstraction — the read side of the Device Gateway boundary.

The control logic only ever sees the `Sensor` interface, so swapping the
simulated sensor for a real GPIO/I2C moisture probe later touches nothing above
this file. That is the whole point of the seam.
"""

from __future__ import annotations

from abc import ABC, abstractmethod
from dataclasses import dataclass


@dataclass
class Reading:
    sensor: str
    value: float
    unit: str
    quality: str  # "ok" | "stale" | "fault" — real drivers will set this


class Sensor(ABC):
    @abstractmethod
    def read(self) -> Reading:
        ...


class SimMoistureSensor(Sensor):
    """Reads soil moisture straight from the simulated world."""

    def __init__(self, soil) -> None:
        self._soil = soil

    def read(self) -> Reading:
        return Reading("soil_moisture", round(self._soil.moisture, 2), "%", "ok")


# Later, on the real Pi, this becomes something like:
#
# class GpioMoistureSensor(Sensor):
#     def __init__(self, channel): ...
#     def read(self) -> Reading:
#         raw = self._adc.read(self._channel)
#         return Reading("soil_moisture", self._calibrate(raw), "%", "ok")
