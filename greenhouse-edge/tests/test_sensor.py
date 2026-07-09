"""Sensor seam tests — multi-metric readings and the RS485 soil probe.

No hardware: the Modbus probe takes an injected `reader` callable, so we prove
scaling, quality tagging, and fault fallback with a fake reader.
"""

import unittest

from greenhouse.devices.sensor import (
    SOIL_MOISTURE,
    MetricSpec,
    ModbusSoilSensor,
    SimMoistureSensor,
)


class _FakeSoil:
    moisture = 42.0


class TestSimMoistureSensor(unittest.TestCase):
    def test_read_returns_single_reading_list(self):
        readings = SimMoistureSensor(_FakeSoil()).read()
        self.assertEqual(len(readings), 1)
        r = readings[0]
        self.assertEqual(r.sensor, SOIL_MOISTURE)
        self.assertEqual(r.value, 42.0)
        self.assertEqual(r.quality, "ok")


class TestModbusSoilSensor(unittest.TestCase):
    def _specs(self):
        return {
            SOIL_MOISTURE: MetricSpec("%", 0.1),
            "soil_ph": MetricSpec("pH", 0.1),
            "soil_ec": MetricSpec("uS/cm", 1.0),
        }

    def test_scales_and_tags_ok(self):
        raw = {SOIL_MOISTURE: 385, "soil_ph": 65, "soil_ec": 1200}
        readings = ModbusSoilSensor(lambda: raw, self._specs()).read()
        by_name = {r.sensor: r for r in readings}

        self.assertEqual(by_name[SOIL_MOISTURE].value, 38.5)
        self.assertEqual(by_name[SOIL_MOISTURE].unit, "%")
        self.assertEqual(by_name["soil_ph"].value, 6.5)
        self.assertEqual(by_name["soil_ec"].value, 1200.0)
        self.assertTrue(all(r.quality == "ok" for r in readings))

    def test_missing_metric_is_faulted(self):
        raw = {SOIL_MOISTURE: 385}  # ph/ec absent this poll
        readings = ModbusSoilSensor(lambda: raw, self._specs()).read()
        by_name = {r.sensor: r for r in readings}

        self.assertEqual(by_name[SOIL_MOISTURE].quality, "ok")
        self.assertEqual(by_name["soil_ph"].quality, "fault")
        self.assertEqual(by_name["soil_ec"].quality, "fault")

    def test_read_error_faults_every_metric(self):
        def boom():
            raise TimeoutError("modbus timeout / CRC error")

        readings = ModbusSoilSensor(boom, self._specs()).read()
        self.assertEqual(len(readings), 3)
        self.assertTrue(all(r.quality == "fault" for r in readings))
        self.assertTrue(all(r.value == 0.0 for r in readings))


if __name__ == "__main__":
    unittest.main()
