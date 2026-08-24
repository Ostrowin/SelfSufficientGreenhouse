"""SimModbusBus + MinimalModbusReader tests.

The bus is the fake wire: the production ModbusSensor driver reads through it
exactly the way it will read through minimalmodbus on the Pi. These tests pin
that end-to-end path (model -> raw registers -> driver -> scaled Reading) and
the fault injection used by the `probe-timeout` scenario.
"""

import unittest

from greenhouse.devices.modbus_reader import (
    AIR_PROBE_FUNCTIONCODE,
    AIR_PROBE_REGISTERS,
    MinimalModbusReader,
)
from greenhouse.devices.sensor import (
    AIR_HUMIDITY,
    AIR_TEMPERATURE,
    DEFAULT_AIR_SPECS,
    DEFAULT_SOIL_SPECS,
    SOIL_MOISTURE,
    ModbusSensor,
)
from greenhouse.sim.air_model import AirModel
from greenhouse.sim.modbus_bus import SimModbusBus, air_probe_registers, soil_probe_registers
from greenhouse.sim.soil_model import SoilModel


class TestSimModbusBus(unittest.TestCase):
    def test_soil_probe_end_to_end_through_the_production_driver(self):
        soil = SoilModel(41.3, decay_per_hour=1.0, fill_per_hour=20.0)
        bus = SimModbusBus()
        bus.add_device(1, soil_probe_registers(soil))
        sensor = ModbusSensor(bus.reader(1), DEFAULT_SOIL_SPECS)

        readings = {r.sensor: r for r in sensor.read()}

        self.assertEqual(readings[SOIL_MOISTURE].value, 41.3)
        self.assertEqual(readings[SOIL_MOISTURE].quality, "ok")
        self.assertEqual(len(readings), 7, "the 7-in-1 probe reports all metrics")

    def test_air_probe_end_to_end(self):
        air = AirModel(23.4, 61.0)
        bus = SimModbusBus()
        bus.add_device(2, air_probe_registers(air))
        sensor = ModbusSensor(bus.reader(2), DEFAULT_AIR_SPECS)

        readings = {r.sensor: r for r in sensor.read()}

        self.assertEqual(readings[AIR_TEMPERATURE].value, 23.4)
        self.assertEqual(readings[AIR_HUMIDITY].value, 61.0)

    def test_failed_device_times_out_and_recovers(self):
        soil = SoilModel(41.3, decay_per_hour=1.0, fill_per_hour=20.0)
        bus = SimModbusBus()
        bus.add_device(1, soil_probe_registers(soil))
        sensor = ModbusSensor(bus.reader(1), DEFAULT_SOIL_SPECS, stale_reads_allowed=1)

        self.assertEqual(sensor.read()[0].quality, "ok")

        bus.fail(1)
        first = {r.sensor: r for r in sensor.read()}
        self.assertEqual(first[SOIL_MOISTURE].quality, "stale")
        self.assertEqual(first[SOIL_MOISTURE].value, 41.3, "stale keeps the last known value")
        second = {r.sensor: r for r in sensor.read()}
        self.assertEqual(second[SOIL_MOISTURE].quality, "fault")

        bus.restore(1)
        self.assertEqual(sensor.read()[0].quality, "ok")

    def test_unknown_address_is_an_error_not_zeros(self):
        sensor = ModbusSensor(SimModbusBus().reader(9), DEFAULT_AIR_SPECS)
        (temp, hum) = sensor.read()
        self.assertEqual((temp.quality, hum.quality), ("fault", "fault"))


class FakeInstrument:
    """Stands in for minimalmodbus.Instrument — records how each register was read."""

    def __init__(self, values):
        self.values = values
        self.reads = []
        self.calls = []

    def read_register(self, register, functioncode=3, signed=False):
        self.reads.append(register)
        self.calls.append((register, functioncode, signed))
        return self.values[register]


class TestMinimalModbusReader(unittest.TestCase):
    def test_reads_every_mapped_register(self):
        instrument = FakeInstrument({0: 610, 1: 234})  # deployed air probe: reg0 = RH, reg1 = temp
        reader = MinimalModbusReader("unused", address=2, registers=AIR_PROBE_REGISTERS,
                                     functioncode=AIR_PROBE_FUNCTIONCODE, instrument=instrument)

        raw = reader()

        self.assertEqual(raw, {"air_temperature": 234, "air_humidity": 610})
        self.assertEqual(sorted(instrument.reads), [0, 1])

    def test_uses_the_devices_function_code_and_reads_signed(self):
        # Wrong function code = "illegal data address" from the real device;
        # unsigned = a frosty night reported as +6500 C and quality "fault".
        instrument = FakeInstrument({1: 234, 2: 610})
        reader = MinimalModbusReader("unused", address=2, registers={"air_temperature": 1},
                                     functioncode=AIR_PROBE_FUNCTIONCODE, instrument=instrument)

        reader()

        self.assertEqual(instrument.calls, [(1, AIR_PROBE_FUNCTIONCODE, True)])

    def test_errors_propagate_to_the_driver(self):
        class DeadInstrument:
            def read_register(self, register, functioncode=3, signed=False):
                raise OSError("serial port gone")

        reader = MinimalModbusReader("unused", address=1,
                                     registers={"soil_moisture": 0}, instrument=DeadInstrument())

        # ModbusSensor turns this into stale/fault; the reader must not hide it.
        with self.assertRaises(OSError):
            reader()


if __name__ == "__main__":
    unittest.main()
