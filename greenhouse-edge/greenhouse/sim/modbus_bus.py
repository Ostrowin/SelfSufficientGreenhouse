"""Simulated RS485/Modbus bus — the fake wire between drivers and the fake world.

The point: the simulation exercises the PRODUCTION driver stack. ModbusSensor
reads raw registers through `bus.reader(address)` exactly the way it will read
them through MinimalModbusReader on the real Pi — scaling, calibration and
quality tagging are all proven before any hardware exists. Swapping to real
devices changes only the reader, nothing above it.

Fault injection: `fail(address)` makes a device stop answering (Modbus timeout),
`restore(address)` brings it back — that is the `probe-timeout` scenario.
"""

from __future__ import annotations

from ..devices.sensor import AIR_HUMIDITY, AIR_TEMPERATURE, SOIL_MOISTURE


class SimModbusBus:
    def __init__(self) -> None:
        self._devices: dict[int, callable] = {}
        self._down: set[int] = set()

    def add_device(self, address: int, read_registers) -> None:
        """`read_registers` is a callable returning {metric_name: raw_register}."""
        self._devices[address] = read_registers

    def reader(self, address: int):
        """A reader callable for ModbusSensor — raw registers or a timeout."""
        def read() -> dict[str, int]:
            if address in self._down:
                raise TimeoutError(f"no response from Modbus slave {address}")
            if address not in self._devices:
                raise KeyError(f"no device at Modbus address {address}")
            return self._devices[address]()
        return read

    def fail(self, address: int) -> None:
        self._down.add(address)

    def restore(self, address: int) -> None:
        self._down.discard(address)


def soil_probe_registers(soil_model):
    """Raw registers of the 7-in-1 probe wired to the simulated soil.

    Moisture tracks the SoilModel; the chemistry channels are static, plausible
    values (raw device units, 0.1 scale where applicable) until the simulation
    models them — they exist so the full multi-metric path is exercised.
    """
    def read() -> dict[str, int]:
        return {
            SOIL_MOISTURE:      round(soil_model.moisture * 10),
            "soil_temperature": 185,    # 18.5 C
            "soil_ph":          65,     # pH 6.5
            "soil_ec":          1200,   # uS/cm
            "soil_n":           45,     # mg/kg
            "soil_p":           30,
            "soil_k":           210,
        }
    return read


def air_probe_registers(air_model):
    """Raw registers of an XY-MD02-style air probe wired to the simulated air."""
    def read() -> dict[str, int]:
        return {
            AIR_TEMPERATURE: round(air_model.temperature * 10),
            AIR_HUMIDITY:    round(air_model.humidity * 10),
        }
    return read
