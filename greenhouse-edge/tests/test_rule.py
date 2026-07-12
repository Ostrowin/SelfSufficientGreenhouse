"""IrrigationRule config builder + DayNightRule tests.

Day/night thresholds are the first "explainable schedule" (Faza 2): which set
decided must be visible in every reason string, and a broken config must fail
loudly at startup, not KeyError at 3 a.m.
"""

import unittest
from datetime import datetime

from greenhouse.control.rule import DayNightRule, IrrigationRule, rule_from_config


def at_hour(hour: int) -> datetime:
    return datetime(2026, 7, 1, hour, 0, 0)


class TestDayNightRule(unittest.TestCase):
    def setUp(self):
        self.rule = DayNightRule(
            day=IrrigationRule(40.0, 55.0),
            night=IrrigationRule(30.0, 45.0),
            day_start_hour=6, day_end_hour=22,
        )

    def test_day_hours_use_the_day_set(self):
        # 35% is below the day start (40) but above the night start (30).
        d = self.rule.decide(35.0, currently_watering=False, t=at_hour(12))
        self.assertTrue(d.want_open)
        self.assertIn("[day]", d.reason)

    def test_night_hours_use_the_night_set(self):
        d = self.rule.decide(35.0, currently_watering=False, t=at_hour(23))
        self.assertFalse(d.want_open, "35% is enough at night (start threshold 30)")
        self.assertIn("[night]", d.reason)

    def test_boundary_hours(self):
        self.assertIn("[day]", self.rule.decide(50.0, False, at_hour(6)).reason)
        self.assertIn("[night]", self.rule.decide(50.0, False, at_hour(22)).reason)

    def test_requires_a_clock(self):
        with self.assertRaises(ValueError):
            self.rule.decide(35.0, False, t=None)

    def test_rejects_nonsense_hours(self):
        with self.assertRaises(ValueError):
            DayNightRule(IrrigationRule(40, 55), IrrigationRule(30, 45),
                         day_start_hour=22, day_end_hour=6)


class TestRuleFromConfig(unittest.TestCase):
    def test_flat_config_builds_a_plain_rule(self):
        rule = rule_from_config({"start_threshold": 40.0, "stop_threshold": 55.0})
        self.assertIsInstance(rule, IrrigationRule)

    def test_day_night_config_builds_a_day_night_rule(self):
        rule = rule_from_config({
            "day": {"start_threshold": 40.0, "stop_threshold": 55.0},
            "night": {"start_threshold": 30.0, "stop_threshold": 45.0},
            "day_start_hour": 6, "day_end_hour": 22,
        })
        self.assertIsInstance(rule, DayNightRule)

    def test_half_a_day_night_config_fails_loudly(self):
        with self.assertRaises(ValueError):
            rule_from_config({"day": {"start_threshold": 40.0, "stop_threshold": 55.0}})


if __name__ == "__main__":
    unittest.main()
