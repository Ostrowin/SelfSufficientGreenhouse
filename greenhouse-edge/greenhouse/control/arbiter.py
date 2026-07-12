"""Control Orchestration / Arbiter — resolves cross-domain conflicts.

architecture.md: one brain and several actuation domains, with no coordinator,
means the domains fight each other — watering raises humidity at the exact
moment the fan is trying to dry the air.

Policy v0 (deliberately tiny — grows only when a real conflict appears):

  * while the climate loop is actively DRYING (fan on because humidity is too
    high), do not START new irrigation — the water would fight the fan;
  * irrigation that is already running may finish its hysteresis cycle;
    cutting it mid-cycle would cause exactly the oscillation we exist to stop.
"""

from __future__ import annotations


class Arbiter:
    name = "arbiter"

    def resolve(self, irrigation_want_open: bool, currently_watering: bool,
                climate_drying: bool) -> tuple[bool, str | None]:
        """Return (final_irrigation_want, reason) — reason is set only when the
        Arbiter changed the outcome, so the loop can log an explainable event."""
        starting_new_watering = irrigation_want_open and not currently_watering
        if starting_new_watering and climate_drying:
            return False, "irrigation start deferred: climate is dehumidifying (fan is drying the air)"
        return irrigation_want_open, None
