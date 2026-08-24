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
    """How to turn one raw register value into a Reading.

    `offset` is the field-calibration correction (ToDo Faza 1: measured against
    a known reference, stored in config). `valid_range` is the PHYSICAL range —
    a value outside it is a broken sensor, not a greenhouse condition.
    """
    unit: str
    scale: float = 1.0
    offset: float = 0.0
    valid_range: tuple[float, float] | None = None


class ModbusSensor(Sensor):
    """Any RS485 (Modbus RTU) sensor: the 7-in-1 soil probe, an air
    temperature/humidity probe (e.g. XY-MD02) — one bus, one driver.

    Hardware-free by design. The `reader` is a callable returning
    ``{metric_name: raw_register_value}`` (or raising on a Modbus timeout /
    CRC error). On real hardware that callable is a MinimalModbusReader; in
    the simulation it comes from SimModbusBus; in tests it is a plain fake.
    This class only scales, calibrates and tags quality — no wire code here.

    Quality rules (docs/twin-schema.md: ok | stale | fault):
      * read OK, value physically plausible          -> "ok"
      * read OK, value outside `valid_range`         -> "fault" (value kept, untrusted)
      * device silent, we have recent good values    -> "stale" (last known values,
        at most `stale_reads_allowed` polls — one CRC hiccup is not an emergency)
      * device silent longer, or no history          -> "fault" with value 0.0
    """

    def __init__(self, reader, specs: dict[str, MetricSpec], stale_reads_allowed: int = 3) -> None:
        self._reader = reader
        self._specs = specs
        self._stale_reads_allowed = stale_reads_allowed
        self._failed_polls = 0
        self._last_good: dict[str, Reading] = {}

    def read(self) -> list[Reading]:
        try:
            raw = self._reader()
        except Exception:
            self._failed_polls += 1
            return self._degraded_readings()

        self._failed_polls = 0
        out: list[Reading] = []
        for name, spec in self._specs.items():
            if name not in raw:
                out.append(Reading(name, 0.0, spec.unit, "fault"))
                continue

            value = round(raw[name] * spec.scale + spec.offset, 2)
            if spec.valid_range is not None and not (spec.valid_range[0] <= value <= spec.valid_range[1]):
                # Physically impossible -> broken sensor. Keep the value so the
                # Twin records what the device actually said, but never trust it.
                out.append(Reading(name, value, spec.unit, "fault"))
                continue

            reading = Reading(name, value, spec.unit, "ok")
            self._last_good[name] = reading
            out.append(reading)
        return out

    def _degraded_readings(self) -> list[Reading]:
        # "stale" only when we have a recent good value for EVERY metric —
        # a partial memory would silently mix trusted and missing data.
        have_full_history = all(name in self._last_good for name in self._specs)
        if have_full_history and self._failed_polls <= self._stale_reads_allowed:
            return [Reading(r.sensor, r.value, r.unit, "stale")
                    for r in (self._last_good[name] for name in self._specs)]
        return [Reading(name, 0.0, spec.unit, "fault") for name, spec in self._specs.items()]


# Metric maps for the two RS485 devices we plan for. Raw-register scales are
# typical for these device families — confirm against the datasheet and store
# calibration offsets in config once the hardware arrives (ToDo Faza 1, DEC-005).
DEFAULT_SOIL_SPECS: dict[str, MetricSpec] = {
    SOIL_MOISTURE:      MetricSpec("%", 0.1, valid_range=(0.0, 100.0)),
    "soil_temperature": MetricSpec("C", 0.1, valid_range=(-20.0, 60.0)),
    "soil_ph":          MetricSpec("pH", 0.1, valid_range=(0.0, 14.0)),
    "soil_ec":          MetricSpec("uS/cm", 1.0, valid_range=(0.0, 20000.0)),
    "soil_n":           MetricSpec("mg/kg", 1.0, valid_range=(0.0, 3000.0)),
    "soil_p":           MetricSpec("mg/kg", 1.0, valid_range=(0.0, 3000.0)),
    "soil_k":           MetricSpec("mg/kg", 1.0, valid_range=(0.0, 3000.0)),
}

# Air probe over the same bus (e.g. XY-MD02: temperature + humidity, 0.1 scale).
DEFAULT_AIR_SPECS: dict[str, MetricSpec] = {
    AIR_TEMPERATURE: MetricSpec("C", 0.1, valid_range=(-30.0, 70.0)),
    AIR_HUMIDITY:    MetricSpec("%", 0.1, valid_range=(0.0, 100.0)),
}
