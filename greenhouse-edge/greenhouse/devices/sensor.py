"""Sensor abstraction — the read side of the Device Gateway boundary.

The control logic only ever sees the `Sensor` interface, so swapping the
simulated sensor for a real RS485/Modbus soil probe later touches nothing above
this file. That is the whole point of the seam.

`read()` returns a **list** of readings, because one physical device can report
many metrics at once. The simulated moisture sensor returns a single-element
list; the RS485 soil probe (DEC-005) returns moisture + temperature + pH + EC +
NPK from one poll.
"""

from __future__ import annotations

from abc import ABC, abstractmethod
from dataclasses import dataclass

# Canonical metric names — the loop and drivers must agree with the Twin
# schema contract (docs/twin-schema.md, metric registry).
SOIL_MOISTURE = "soil_moisture"
AIR_TEMPERATURE = "air_temperature"
AIR_HUMIDITY = "air_humidity"


@dataclass
class Reading:
    sensor: str
    value: float
    unit: str
    quality: str  # "ok" | "stale" | "fault" — real drivers set this


class Sensor(ABC):
    @abstractmethod
    def read(self) -> list[Reading]:
        """Return one or more readings from a single poll of the device."""
        ...


class SimMoistureSensor(Sensor):
    """Reads soil moisture straight from the simulated world."""

    def __init__(self, soil) -> None:
        self._soil = soil

    def read(self) -> list[Reading]:
        return [Reading(SOIL_MOISTURE, round(self._soil.moisture, 2), "%", "ok")]


class SimAirSensor(Sensor):
    """Reads air temperature + humidity straight from the simulated AirModel."""

    def __init__(self, air) -> None:
        self._air = air

    def read(self) -> list[Reading]:
        return [
            Reading(AIR_TEMPERATURE, round(self._air.temperature, 2), "C", "ok"),
            Reading(AIR_HUMIDITY, round(self._air.humidity, 2), "%", "ok"),
        ]


@dataclass
class MetricSpec:
    """How to turn one raw register value into a Reading."""
    unit: str
    scale: float = 1.0


class ModbusSoilSensor(Sensor):
    """A 7-in-1 RS485 (Modbus RTU) soil probe: moisture, temperature, pH, EC, NPK.

    Hardware-free by design. The `reader` is a callable that returns a dict of
    ``{metric_name: raw_value}`` (or raises on a Modbus timeout / CRC error).
    On real hardware that callable wraps `minimalmodbus`; in tests it is a fake.
    This class just applies scaling and tags quality — no wire code lives here,
    so it is fully unit-testable before the hardware arrives.

    On a read failure every metric is emitted with quality ``"fault"`` so the
    control loop and Safety Guardian can fall back to a safe state instead of
    trusting stale numbers.
    """

    def __init__(self, reader, specs: dict[str, MetricSpec]) -> None:
        self._reader = reader
        self._specs = specs

    def read(self) -> list[Reading]:
        try:
            raw = self._reader()
        except Exception:
            return [Reading(name, 0.0, s.unit, "fault") for name, s in self._specs.items()]

        out: list[Reading] = []
        for name, spec in self._specs.items():
            if name in raw:
                out.append(Reading(name, round(raw[name] * spec.scale, 2), spec.unit, "ok"))
            else:
                out.append(Reading(name, 0.0, spec.unit, "fault"))
        return out


# Default register map for a typical 7-in-1 RS485 soil probe. Wire it up in
# run.py once the hardware is connected; the exact scales come from the device
# datasheet and calibration (see ToDo Faza 1 / DEC-005).
DEFAULT_SOIL_SPECS: dict[str, MetricSpec] = {
    SOIL_MOISTURE:     MetricSpec("%", 0.1),
    "soil_temperature": MetricSpec("C", 0.1),
    "soil_ph":          MetricSpec("pH", 0.1),
    "soil_ec":          MetricSpec("uS/cm", 1.0),
    "soil_n":           MetricSpec("mg/kg", 1.0),
    "soil_p":           MetricSpec("mg/kg", 1.0),
    "soil_k":           MetricSpec("mg/kg", 1.0),
}
