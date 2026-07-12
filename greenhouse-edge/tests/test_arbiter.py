"""Arbiter + FanRule tests, plus the two-loop integration scenario.

The Arbiter exists for exactly one reason (architecture.md): the moment a
second control loop appears, uncoordinated domains fight — watering raises
humidity while the fan tries to dry the air. The integration test proves the
canonical conflict resolves without oscillation.
"""

import unittest
from datetime import datetime

from greenhouse.control.arbiter import Arbiter
from greenhouse.control.climate import FanRule
from greenhouse.control.loop import ControlLoop
from greenhouse.control.rule import IrrigationRule
from greenhouse.control.safety import SafetyGuardian
from greenhouse.devices.actuator import SimFan, SimValve
from greenhouse.devices.sensor import SimAirSensor, SimMoistureSensor
from greenhouse.sim.air_model import AirModel
from greenhouse.sim.soil_model import SoilModel
from greenhouse.twin.event_log import EventLog


class TestArbiterPolicy(unittest.TestCase):
    def setUp(self):
        self.arbiter = Arbiter()

    def test_defers_a_new_watering_while_climate_dries(self):
        want, reason = self.arbiter.resolve(
            irrigation_want_open=True, currently_watering=False, climate_drying=True)
        self.assertFalse(want)
        self.assertIn("deferred", reason)

    def test_ongoing_watering_may_finish_its_cycle(self):
        # Cutting a running cycle mid-way is the oscillation we exist to stop.
        want, reason = self.arbiter.resolve(
            irrigation_want_open=True, currently_watering=True, climate_drying=True)
        self.assertTrue(want)
        self.assertIsNone(reason)

    def test_no_conflict_passes_through(self):
        want, reason = self.arbiter.resolve(True, False, climate_drying=False)
        self.assertTrue(want)
        self.assertIsNone(reason)


class TestFanRule(unittest.TestCase):
    def setUp(self):
        self.rule = FanRule(temp_on=30.0, temp_off=26.0, humidity_on=85.0, humidity_off=75.0)

    def test_turns_on_when_hot(self):
        d = self.rule.decide(31.0, 50.0, fan_running=False)
        self.assertTrue(d.want_on)
        self.assertFalse(d.drying, "cooling is not drying — the Arbiter cares")

    def test_turns_on_when_humid_and_flags_drying(self):
        d = self.rule.decide(22.0, 90.0, fan_running=False)
        self.assertTrue(d.want_on)
        self.assertTrue(d.drying)

    def test_hysteresis_keeps_running_inside_the_band(self):
        d = self.rule.decide(28.0, 50.0, fan_running=True)  # between off (26) and on (30)
        self.assertTrue(d.want_on)

    def test_stops_when_cooled_and_dried(self):
        d = self.rule.decide(25.0, 70.0, fan_running=True)
        self.assertFalse(d.want_on)

    def test_missing_readings_mean_fan_off(self):
        d = self.rule.decide(None, 90.0, fan_running=True)
        self.assertFalse(d.want_on)

    def test_rejects_inverted_bands(self):
        with self.assertRaises(ValueError):
            FanRule(temp_on=26.0, temp_off=30.0, humidity_on=85.0, humidity_off=75.0)


class TestTwoLoopsWithArbiter(unittest.TestCase):
    """Canonical conflict: soil is dry (irrigation wants to water) while the
    air is too humid (fan is drying). Expected story: watering is deferred
    until the fan finishes drying, then runs one clean cycle — no thrash."""

    def _build(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        soil = SoilModel(30.0, decay_per_hour=1.0, fill_per_hour=20.0)   # dry: wants water
        air = AirModel(25.0, 90.0,                                        # humid: fan drying
                       fan_dry_per_hour=30.0,       # fast, so the test story fits in ~40 ticks
                       night_cool_per_hour=0.0, day_heat_per_hour=0.0,    # temp out of the picture
                       watering_humidify_per_hour=10.0, passive_dry_per_hour=0.0)
        fan = SimFan()
        valve = SimValve()
        loop = ControlLoop(
            cultivation_id="cult-arb",
            tick_seconds=300,
            sensor=SimMoistureSensor(soil),
            valve=valve,
            soil=soil,
            rule=IrrigationRule(40.0, 55.0),
            guardian=SafetyGuardian(
                max_daily_volume_l=1000.0, max_continuous_minutes=100000,
                no_rise_grace_minutes=100000, no_rise_min_delta=-999, valve_flow_lpm=0.1),
            log=log,
            start_time=datetime(2026, 7, 1, 6, 0, 0),
            air_sensor=SimAirSensor(air), fan=fan, air=air,
            fan_rule=FanRule(temp_on=100.0, temp_off=90.0, humidity_on=85.0, humidity_off=75.0),
            arbiter=Arbiter(),
        )
        return loop, log, valve, fan

    def test_conflict_resolves_without_oscillation(self):
        loop, log, valve, fan = self._build()

        for _ in range(40):
            loop.tick()

        commands = [p for _, p in log.of_type("command")]
        valve_opens = [c for c in commands if c["command_type"] == "valve.open"]
        fan_commands = [c for c in commands if c["domain"] == "climate"]

        # The Arbiter visibly deferred at least one watering start...
        deferrals = [p for _, p in log.of_type("decision") if p.get("action") == "defer_irrigation"]
        self.assertGreater(len(deferrals), 0, "the conflict must be refereed, and explainably so")

        # ...watering eventually happened (the soil was genuinely dry)...
        self.assertGreaterEqual(len(valve_opens), 1)

        # ...and nothing thrashed: one clean watering cycle, a handful of fan
        # transitions — not dozens of toggles over 40 ticks.
        self.assertLessEqual(len(valve_opens), 2, f"valve thrash: {valve_opens}")
        self.assertLessEqual(len(fan_commands), 6, f"fan thrash: {fan_commands}")

    def test_watering_waits_until_drying_is_done(self):
        loop, log, valve, fan = self._build()

        # While the fan is drying (first ticks), the valve must stay shut.
        for _ in range(3):
            loop.tick()
            self.assertFalse(valve.is_open, "watering must not start while the fan is drying")
        self.assertTrue(fan.is_open)


if __name__ == "__main__":
    unittest.main()
