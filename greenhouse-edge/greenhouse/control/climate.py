"""Climate domain rule — fan control with hysteresis (Phase 2, simulation first).

The fan serves two purposes: cooling (temperature too high) and drying
(humidity too high). Both use a hysteresis band, like the irrigation rule,
so the fan does not chatter around a single setpoint.

`drying` is exposed as its own flag because the Arbiter needs to know WHY the
fan runs: watering while the fan is drying the air would be two subsystems
fighting each other — exactly the conflict the Arbiter exists to referee.
"""

from __future__ import annotations

from dataclasses import dataclass


@dataclass
class FanDecision:
    want_on: bool
    reason: str
    drying: bool  # fan runs (also) because humidity is too high


class FanRule:
    name = "fan_threshold_hysteresis"

    def __init__(self, temp_on: float, temp_off: float,
                 humidity_on: float, humidity_off: float) -> None:
        if temp_off >= temp_on:
            raise ValueError("temp_off must be below temp_on (hysteresis band)")
        if humidity_off >= humidity_on:
            raise ValueError("humidity_off must be below humidity_on (hysteresis band)")
        self.temp_on = temp_on
        self.temp_off = temp_off
        self.humidity_on = humidity_on
        self.humidity_off = humidity_off

    def decide(self, temperature: float | None, humidity: float | None,
               fan_running: bool) -> FanDecision:
        if temperature is None or humidity is None:
            # No trustworthy air data -> no climate demand. The fan off is the
            # safe default; the missing readings surface via quality flags.
            return FanDecision(False, "air readings unavailable — fan off", drying=False)

        if fan_running:
            # Keep running until BOTH signals drop below their off-thresholds.
            hot = temperature > self.temp_off
            humid = humidity > self.humidity_off
            if hot or humid:
                why = " and ".join(w for w, on in (("still hot", hot), ("still humid", humid)) if on)
                return FanDecision(True, f"{why} (temp {temperature}, humidity {humidity})", drying=humid)
            return FanDecision(
                False,
                f"cooled and dried (temp {temperature} <= {self.temp_off}, "
                f"humidity {humidity} <= {self.humidity_off})",
                drying=False,
            )

        hot = temperature >= self.temp_on
        humid = humidity >= self.humidity_on
        if hot or humid:
            why = " and ".join(w for w, on in (("too hot", hot), ("too humid", humid)) if on)
            return FanDecision(True, f"{why} (temp {temperature}, humidity {humidity})", drying=humid)
        return FanDecision(
            False,
            f"comfortable (temp {temperature} < {self.temp_on}, humidity {humidity} < {self.humidity_on})",
            drying=False,
        )
