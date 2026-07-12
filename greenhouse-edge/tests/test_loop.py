"""ControlLoop + IrrigationRule tests.

The loop is the tick orchestrator: read → decide → safety → act → log. It owns
no policy, so these tests pin its *sequencing* contract — every metric logged,
decisions explainable, the Guardian's word final, actuation only on state
change — before quality-handling and crash-safety land in it (ToDo Faza 1).
"""

import unittest
from datetime import datetime

from greenhouse.control.loop import ControlLoop
from greenhouse.control.rule import IrrigationRule
from greenhouse.control.safety import SafetyGuardian, SafetyResult
from greenhouse.devices.actuator import SimValve
from greenhouse.devices.sensor import SOIL_MOISTURE, Reading, Sensor
from greenhouse.sim.soil_model import SoilModel
from greenhouse.twin.event_log import EventLog


class FakeSensor(Sensor):
    """Returns a scripted list of readings; multi-metric like the RS485 probe."""

    def __init__(self, readings):
        self.readings = readings

    def read(self):
        return list(self.readings)


class StubGuardian:
    """Forces a fixed verdict so loop behaviour is tested independently of interlocks."""

    def __init__(self, final_open, events=()):
        self.final_open = final_open
        self.events = list(events)
        self.calls = []

    def review(self, t, moisture, desired_open, dt_seconds):
        self.calls.append((t, moisture, desired_open, dt_seconds))
        return SafetyResult(self.final_open, list(self.events))

    def snapshot(self):
        return {}  # the loop persists guardian state after every tick


class ExplodingSensor(Sensor):
    """Simulates a driver bug: read() itself blows up mid-tick."""

    def read(self):
        raise RuntimeError("driver exploded")


def make_guardian(**overrides):
    cfg = dict(
        max_daily_volume_l=1000.0,   # generous: interlocks must not fire in loop tests
        max_continuous_minutes=100000,
        no_rise_grace_minutes=100000,
        no_rise_min_delta=-999,
        valve_flow_lpm=0.1,
    )
    cfg.update(overrides)
    return SafetyGuardian(**cfg)


def make_loop(sensor, valve, guardian, log, start_moisture=50.0):
    return ControlLoop(
        cultivation_id="cult-test",
        tick_seconds=300,
        sensor=sensor,
        valve=valve,
        soil=SoilModel(start_moisture, decay_per_hour=1.0, fill_per_hour=20.0),
        rule=IrrigationRule(40.0, 55.0),
        guardian=guardian,
        log=log,
        start_time=datetime(2026, 7, 1, 6, 0, 0),
    )


class TestControlLoopTick(unittest.TestCase):
    def test_logs_one_reading_event_per_metric(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([
            Reading(SOIL_MOISTURE, 45.0, "%", "ok"),
            Reading("soil_ph", 6.5, "pH", "ok"),
            Reading("soil_ec", 1200.0, "uS/cm", "ok"),
        ])
        loop = make_loop(sensor, SimValve(), make_guardian(), log)

        loop.tick()

        readings = log.of_type("reading")
        self.assertEqual(len(readings), 3, "every metric from one poll goes to the Twin")
        names = {p["sensor"] for _, p in readings}
        self.assertEqual(names, {SOIL_MOISTURE, "soil_ph", "soil_ec"})

    def test_decision_is_logged_with_rule_name_and_reason(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 35.0, "%", "ok")])
        loop = make_loop(sensor, SimValve(), make_guardian(), log)

        loop.tick()

        (_, decision), = log.of_type("decision")
        self.assertEqual(decision["rule"], "threshold_hysteresis")
        self.assertEqual(decision["action"], "water")
        self.assertTrue(decision["reason"], "explainability: every decision carries a reason")

    def test_opens_valve_and_logs_contract_command_fields(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 35.0, "%", "ok")])
        valve = SimValve()
        loop = make_loop(sensor, valve, make_guardian(), log)

        loop.tick()

        self.assertTrue(valve.is_open)
        (_, cmd), = log.of_type("command")
        # domain + command_type are what the server's Guardian validates on
        # (docs/twin-schema.md) — they must always be present.
        self.assertEqual(cmd["domain"], "irrigation")
        self.assertEqual(cmd["command_type"], "valve.open")
        self.assertEqual(cmd["command"], "open")
        (_, result), = log.of_type("command_result")
        self.assertTrue(result["ok"])

    def test_actuates_only_on_state_change(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        # Dry soil: rule wants to keep watering across consecutive ticks.
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 35.0, "%", "ok")])
        loop = make_loop(sensor, SimValve(), make_guardian(), log)

        loop.tick()  # closed -> open: one command
        loop.tick()  # still open: no new command
        loop.tick()

        self.assertEqual(len(log.of_type("command")), 1,
                         "no repeated open commands while state is unchanged")

    def test_guardian_veto_overrides_the_rule(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 10.0, "%", "ok")])  # rule wants water
        valve = SimValve()
        guardian = StubGuardian(final_open=False,
                                events=[("max_daily_volume", "veto_open", "cap reached")])
        loop = make_loop(sensor, valve, guardian, log)

        loop.tick()

        self.assertFalse(valve.is_open, "the Guardian's word is final")
        self.assertEqual(len(log.of_type("command")), 0)
        (_, safety), = log.of_type("safety_event")
        self.assertEqual(safety["check"], "max_daily_volume")
        # The guardian saw exactly what the rule wanted.
        self.assertTrue(guardian.calls[0][2], "desired_open must reflect the rule's wish")

    def test_missing_soil_moisture_raises(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading("soil_ph", 6.5, "pH", "ok")])  # no soil_moisture
        loop = make_loop(sensor, SimValve(), make_guardian(), log)

        with self.assertRaises(ValueError):
            loop.tick()

    def test_guardian_state_is_persisted_every_tick(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 35.0, "%", "ok")])
        guardian = make_guardian()
        loop = make_loop(sensor, SimValve(), guardian, log)

        loop.tick()

        self.assertEqual(log.get_state_json("guardian"), guardian.snapshot(),
                         "restart survival: the Twin must hold the guardian's latest state")


class TestSafeState(unittest.TestCase):
    """quality != ok must never drive the valve. A dead probe reports
    value 0.0 with quality 'fault' — acting on it would water nonstop."""

    def _tick_with_quality(self, quality, valve):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        sensor = FakeSensor([Reading(SOIL_MOISTURE, 0.0, "%", quality)])
        loop = make_loop(sensor, valve, make_guardian(), log)
        loop.watering = valve.is_open
        loop.tick()
        return log

    def test_fault_reading_closes_the_valve(self):
        valve = SimValve()
        valve.set(True)  # watering was in progress when the probe died
        log = self._tick_with_quality("fault", valve)

        self.assertFalse(valve.is_open)
        (_, safety), = [e for e in log.of_type("safety_event")]
        self.assertEqual(safety["check"], "sensor_fault")

    def test_fault_reading_makes_no_decision(self):
        log = self._tick_with_quality("fault", SimValve())
        self.assertEqual(len(log.of_type("decision")), 0,
                         "no decision on untrusted data — safe state instead")

    def test_stale_reading_is_treated_like_fault(self):
        valve = SimValve()
        valve.set(True)
        self._tick_with_quality("stale", valve)
        self.assertFalse(valve.is_open)


class TestCrashSafety(unittest.TestCase):
    def test_exception_in_tick_force_closes_the_valve(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        valve = SimValve()
        valve.set(True)  # crash strikes while watering
        loop = make_loop(ExplodingSensor(), valve, make_guardian(), log)
        loop.watering = True

        with self.assertRaises(RuntimeError):
            loop.tick()

        self.assertFalse(valve.is_open, "the process may die; the valve may not stay open")
        checks = [p["check"] for _, p in log.of_type("safety_event")]
        self.assertIn("crash_safety", checks)


class TestSafeBoot(unittest.TestCase):
    def test_open_actuators_are_forced_closed_and_logged(self):
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        valve = SimValve()
        valve.set(True)  # e.g. GPIO left high by a crashed process
        loop = make_loop(FakeSensor([Reading(SOIL_MOISTURE, 50.0, "%", "ok")]),
                         valve, make_guardian(), log)

        loop.safe_boot()

        self.assertFalse(valve.is_open)
        checks = [p["check"] for _, p in log.of_type("safety_event")]
        self.assertIn("safe_boot", checks)

    def test_already_safe_boot_stays_silent(self):
        # A fresh start with everything closed should not spam the Twin.
        log = EventLog(":memory:")
        self.addCleanup(log.close)
        loop = make_loop(FakeSensor([Reading(SOIL_MOISTURE, 50.0, "%", "ok")]),
                         SimValve(), make_guardian(), log)

        loop.safe_boot()

        self.assertEqual(len(log.of_type("safety_event")), 0)


class TestIrrigationRule(unittest.TestCase):
    def setUp(self):
        self.rule = IrrigationRule(40.0, 55.0)

    def test_opens_below_start_threshold(self):
        self.assertTrue(self.rule.decide(39.9, currently_watering=False).want_open)

    def test_stays_idle_inside_the_band_when_not_watering(self):
        self.assertFalse(self.rule.decide(45.0, currently_watering=False).want_open)

    def test_keeps_watering_inside_the_band(self):
        # Hysteresis: the gap between start and stop prevents valve chatter.
        self.assertTrue(self.rule.decide(45.0, currently_watering=True).want_open)

    def test_stops_at_stop_threshold(self):
        self.assertFalse(self.rule.decide(55.0, currently_watering=True).want_open)

    def test_rejects_inverted_thresholds(self):
        with self.assertRaises(ValueError):
            IrrigationRule(55.0, 40.0)


if __name__ == "__main__":
    unittest.main()
