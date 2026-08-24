"""Sensor driver tests — the generic RS485 ModbusSensor and its quality rules.

No hardware: the `reader` is a fake. The rules under test are what the loop's
safe state depends on (docs/twin-schema.md: ok | stale | fault):
scaling + calibration offset, physical-range sanity check, and the
"one hiccup is stale, a dead bus is fault" degradation.
"""

import unittest

from greenhouse.devices.sensor import (
    SOIL_MOISTURE,
    MetricSpec,
    ModbusSensor,
    SimMoistureSensor,
)


class _FakeSoil:
    moisture = 42.0


class FlakyReader:
    """Scripted reader: returns dicts from a list, or raises when told to."""

    def __init__(self, results):
        self.results = list(results)  # dict -> returned; Exception -> raised

    def __call__(self):
        result = self.results.pop(0)
        if isinstance(result, Exception):
            raise result
        return result


class TestSimMoistureSensor(unittest.TestCase):
    def test_read_returns_single_reading_list(self):
        readings = SimMoistureSensor(_FakeSoil()).read()
        self.assertEqual(len(readings), 1)
        r = readings[0]
        self.assertEqual(r.sensor, SOIL_MOISTURE)
        self.assertEqual(r.value, 42.0)
        self.assertEqual(r.quality, "ok")


class TestModbusSensorScaling(unittest.TestCase):
    def _specs(self):
        return {
            SOIL_MOISTURE: MetricSpec("%", 0.1),
            "soil_ph": MetricSpec("pH", 0.1),
            "soil_ec": MetricSpec("uS/cm", 1.0),
        }

    def test_scales_and_tags_ok(self):
        raw = {SOIL_MOISTURE: 385, "soil_ph": 65, "soil_ec": 1200}
        readings = ModbusSensor(lambda: raw, self._specs()).read()
        by_name = {r.sensor: r for r in readings}

        self.assertEqual(by_name[SOIL_MOISTURE].value, 38.5)
        self.assertEqual(by_name[SOIL_MOISTURE].unit, "%")
        self.assertEqual(by_name["soil_ph"].value, 6.5)
        self.assertEqual(by_name["soil_ec"].value, 1200.0)
        self.assertTrue(all(r.quality == "ok" for r in readings))

    def test_calibration_offset_is_applied(self):
        # Field calibration (ToDo Faza 1): probe reads 1.5 pp too high.
        specs = {SOIL_MOISTURE: MetricSpec("%", 0.1, offset=-1.5)}
        (reading,) = ModbusSensor(lambda: {SOIL_MOISTURE: 415}, specs).read()
        self.assertEqual(reading.value, 40.0)

    def test_physically_impossible_value_is_fault_but_recorded(self):
        # 120% moisture is a broken sensor, not a wet greenhouse. The Twin
        # still records what the device said — just never trusted.
        specs = {SOIL_MOISTURE: MetricSpec("%", 0.1, valid_range=(0.0, 100.0))}
        (reading,) = ModbusSensor(lambda: {SOIL_MOISTURE: 1200}, specs).read()
        self.assertEqual(reading.quality, "fault")
        self.assertEqual(reading.value, 120.0)

    def test_missing_metric_is_faulted(self):
        raw = {SOIL_MOISTURE: 385}  # ph/ec absent this poll
        readings = ModbusSensor(lambda: raw, self._specs()).read()
        by_name = {r.sensor: r for r in readings}

        self.assertEqual(by_name[SOIL_MOISTURE].quality, "ok")
        self.assertEqual(by_name["soil_ph"].quality, "fault")
        self.assertEqual(by_name["soil_ec"].quality, "fault")


class TestModbusSensorDegradation(unittest.TestCase):
    """Device silence: recent good values ride out a hiccup as 'stale';
    a longer outage (or no history at all) is an honest 'fault'."""

    SPECS = {SOIL_MOISTURE: MetricSpec("%", 0.1)}

    def test_first_ever_failure_is_fault(self):
        # No history to fall back on -> nothing trustworthy to report.
        sensor = ModbusSensor(FlakyReader([TimeoutError("no response")]), self.SPECS)
        (reading,) = sensor.read()
        self.assertEqual(reading.quality, "fault")
        self.assertEqual(reading.value, 0.0)

    def test_hiccup_returns_last_known_values_as_stale(self):
        sensor = ModbusSensor(
            FlakyReader([{SOIL_MOISTURE: 413}, TimeoutError("CRC error")]), self.SPECS)
        sensor.read()                       # 41.3, ok
        (reading,) = sensor.read()          # device silent
        self.assertEqual(reading.quality, "stale")
        self.assertEqual(reading.value, 41.3, "stale = last KNOWN value, not 0.0 garbage")

    def test_prolonged_silence_degrades_stale_to_fault(self):
        boom = TimeoutError("no response")
        sensor = ModbusSensor(
            FlakyReader([{SOIL_MOISTURE: 413}, boom, boom, boom, boom]),
            self.SPECS, stale_reads_allowed=3)
        sensor.read()
        qualities = [sensor.read()[0].quality for _ in range(4)]
        self.assertEqual(qualities, ["stale", "stale", "stale", "fault"])

    def test_successful_read_resets_the_failure_counter(self):
        boom = TimeoutError("no response")
        sensor = ModbusSensor(
            FlakyReader([{SOIL_MOISTURE: 413}, boom, {SOIL_MOISTURE: 420}, boom]),
            self.SPECS, stale_reads_allowed=1)
        sensor.read()
        self.assertEqual(sensor.read()[0].quality, "stale")   # 1st failure
        self.assertEqual(sensor.read()[0].quality, "ok")      # recovered
        self.assertEqual(sensor.read()[0].quality, "stale")   # counter started over

    def test_partial_history_never_pretends_to_be_stale(self):
        # ph was never read successfully -> "stale" would silently mix trusted
        # and missing data. The honest answer is fault for the whole poll.
        specs = {SOIL_MOISTURE: MetricSpec("%", 0.1), "soil_ph": MetricSpec("pH", 0.1)}
        sensor = ModbusSensor(
            FlakyReader([{SOIL_MOISTURE: 413}, TimeoutError("no response")]), specs)
        sensor.read()                       # ph missing -> no full history
        readings = sensor.read()
        self.assertTrue(all(r.quality == "fault" for r in readings))


if __name__ == "__main__":
    unittest.main()
