"""Safety Guardian tests — the one part worth testing hard in Slice 0.

The Guardian is what protects a real crop, so its interlocks must be correct
independent of the rule, the sim, or the loop.
"""

import unittest
from datetime import datetime, timedelta

from greenhouse.control.safety import SafetyGuardian


def make_guardian(**overrides):
    cfg = dict(
        max_daily_volume_l=20.0,
        max_continuous_minutes=90,
        no_rise_grace_minutes=15,
        no_rise_min_delta=1.0,
        valve_flow_lpm=0.1,
    )
    cfg.update(overrides)
    return SafetyGuardian(**cfg)


class TestNoMoistureRise(unittest.TestCase):
    def test_stuck_valve_trips_and_latches(self):
        g = make_guardian()
        t = datetime(2026, 7, 1, 6, 0, 0)
        dt = 300  # 5 min ticks

        # Open the valve; moisture keeps falling (stuck valve / dry line).
        moisture = 40.0
        tripped = False
        for _ in range(6):  # 30 min of ticks — past the 15 min grace
            res = g.review(t, moisture, desired_open=True, dt_seconds=dt)
            if res.tripped:
                tripped = True
                break
            moisture -= 0.1  # falling, not rising
            t += timedelta(seconds=dt)

        self.assertTrue(tripped, "guardian should trip when moisture does not rise")
        self.assertTrue(g.fault_latched)
        self.assertIn("stuck valve", g.fault_reason)

    def test_latched_fault_refuses_further_watering(self):
        g = make_guardian()
        g.fault_latched = True
        g.fault_reason = "prior trip"
        res = g.review(datetime(2026, 7, 1, 6, 0), 20.0, desired_open=True, dt_seconds=300)
        self.assertFalse(res.final_open, "latched fault must refuse watering")


class TestMaxContinuousRuntime(unittest.TestCase):
    def test_force_close_after_limit(self):
        g = make_guardian(max_continuous_minutes=30, no_rise_min_delta=-999)  # disable no-rise
        t = datetime(2026, 7, 1, 6, 0, 0)
        dt = 300
        moisture = 40.0
        forced = False
        for _ in range(10):  # 50 min > 30 min limit; moisture rising so only runtime can trip
            res = g.review(t, moisture, desired_open=True, dt_seconds=dt)
            if any(act == "close_valve" for _, act, _ in res.events):
                forced = True
                break
            moisture += 2.0
            t += timedelta(seconds=dt)
        self.assertTrue(forced, "guardian should force-close after max continuous runtime")


class TestSnapshotRestore(unittest.TestCase):
    """Restart survival: a latched fault and the daily water budget live in
    memory — snapshot/restore is what keeps a reboot from silently clearing
    the 'wait for a human' state or the daily cap."""

    def test_latched_fault_survives_a_restart(self):
        old = make_guardian()
        old.fault_latched = True
        old.fault_reason = "stuck valve on day 3"

        fresh = make_guardian()
        fresh.restore(old.snapshot())

        res = fresh.review(datetime(2026, 7, 4, 6, 0), 20.0, desired_open=True, dt_seconds=300)
        self.assertFalse(res.final_open, "a reboot must not clear a latched fault")
        self.assertEqual(fresh.fault_reason, "stuck valve on day 3")

    def test_daily_budget_survives_a_restart(self):
        t = datetime(2026, 7, 1, 6, 0, 0)
        old = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)
        old.review(t, 40.0, desired_open=True, dt_seconds=300)  # burns 5 L > 1 L cap

        fresh = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)
        fresh.restore(old.snapshot())

        # Same day, after "reboot": the cap must still hold (else a crash-loop
        # could water without limit).
        res = fresh.review(t + timedelta(minutes=10), 39.0, desired_open=True, dt_seconds=300)
        self.assertFalse(res.final_open)

    def test_restored_budget_still_resets_on_a_new_day(self):
        day1 = datetime(2026, 7, 1, 6, 0, 0)
        old = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)
        old.review(day1, 40.0, desired_open=True, dt_seconds=300)  # cap burned

        fresh = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)
        fresh.restore(old.snapshot())

        res = fresh.review(day1 + timedelta(days=1), 39.0, desired_open=True, dt_seconds=300)
        self.assertTrue(res.final_open, "day rollover after restore must reset the budget as usual")


class TestMaxDailyVolume(unittest.TestCase):
    def test_veto_when_cap_reached(self):
        g = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)  # 1 L/min, cap 1 L
        t = datetime(2026, 7, 1, 6, 0, 0)
        # First tick: 5 min * 1 L/min = 5 L used, exceeds the 1 L cap.
        g.review(t, 40.0, desired_open=True, dt_seconds=300)
        # Next tick must be vetoed.
        res = g.review(t + timedelta(seconds=300), 39.0, desired_open=True, dt_seconds=300)
        self.assertFalse(res.final_open)
        self.assertTrue(any(check == "max_daily_volume" for check, _, _ in res.events))

    def test_volume_resets_next_day(self):
        g = make_guardian(max_daily_volume_l=1.0, valve_flow_lpm=1.0)
        day1 = datetime(2026, 7, 1, 6, 0, 0)
        g.review(day1, 40.0, desired_open=True, dt_seconds=300)  # burns the cap
        vetoed = g.review(day1 + timedelta(seconds=300), 39.0, desired_open=True, dt_seconds=300)
        self.assertFalse(vetoed.final_open)
        # Next day: budget should reset and allow watering again.
        day2 = day1 + timedelta(days=1)
        res = g.review(day2, 39.0, desired_open=True, dt_seconds=300)
        self.assertTrue(res.final_open, "daily volume budget should reset on a new day")


if __name__ == "__main__":
    unittest.main()
