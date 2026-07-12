"""Safety Guardian — independent interlocks that can veto or force-close.

The Guardian is deliberately simpler and more trusted than the irrigation rule.
It does not care *why* the rule wants to water; it only enforces hard physical
limits, and it can override any command. On the real system this is what keeps
the greenhouse safe when the network, the server, or the "brain" is unavailable.

    rule wants open ─┐
                     ▼
              ┌──────────────┐   force_close?  ── yes ──► valve CLOSED + trip
   moisture ─►│   Guardian   │   over volume?  ── yes ──► veto open
      dt     ─►│  (interlocks)│   otherwise     ───────►  pass rule's wish
              └──────────────┘
                     │
                     ▼  latched fault ► refuse all watering until human clears

Interlocks:
  1. max continuous runtime   — flood / stuck-open backstop
  2. no moisture rise         — valve open but moisture not climbing => stuck
                                valve or dry line. Latches a fault.
  3. max daily volume         — cap total water per day
"""

from __future__ import annotations

from dataclasses import dataclass
from datetime import date, datetime


@dataclass
class SafetyResult:
    final_open: bool
    events: list  # list[(check, action, reason)]
    tripped: bool = False


class SafetyGuardian:
    def __init__(
        self,
        max_daily_volume_l: float,
        max_continuous_minutes: float,
        no_rise_grace_minutes: float,
        no_rise_min_delta: float,
        valve_flow_lpm: float,
    ) -> None:
        self.max_daily_volume_l = max_daily_volume_l
        self.max_continuous_minutes = max_continuous_minutes
        self.no_rise_grace_minutes = no_rise_grace_minutes
        self.no_rise_min_delta = no_rise_min_delta
        self.valve_flow_lpm = valve_flow_lpm

        self.valve_open = False
        self.watering_since: datetime | None = None
        self.moisture_at_open: float = 0.0
        self.volume_today_l = 0.0
        self._day = None
        self.fault_latched = False
        self.fault_reason = ""

    def review(self, t: datetime, moisture: float, desired_open: bool, dt_seconds: float) -> SafetyResult:
        events: list = []
        self._maybe_reset_day(t)

        # A latched fault means a human must intervene. Refuse all watering.
        if self.fault_latched:
            self._transition(t, moisture, False)
            return SafetyResult(False, events, tripped=False)

        force_close_reason = None
        latch = False

        if self.valve_open and self.watering_since is not None:
            elapsed_min = (t - self.watering_since).total_seconds() / 60.0
            if elapsed_min >= self.max_continuous_minutes:
                force_close_reason = (
                    f"continuous runtime {elapsed_min:.0f}min >= limit {self.max_continuous_minutes}min"
                )
            elif (
                elapsed_min >= self.no_rise_grace_minutes
                and (moisture - self.moisture_at_open) < self.no_rise_min_delta
            ):
                force_close_reason = (
                    f"no moisture rise after {elapsed_min:.0f}min "
                    f"(delta {moisture - self.moisture_at_open:+.2f} < {self.no_rise_min_delta}) "
                    f"— stuck valve or dry line"
                )
                latch = True

        over_volume = self.volume_today_l >= self.max_daily_volume_l

        if force_close_reason:
            final_open = False
            events.append(("force_close", "close_valve", force_close_reason))
            if latch:
                self.fault_latched = True
                self.fault_reason = force_close_reason
        elif desired_open and over_volume:
            final_open = False
            events.append((
                "max_daily_volume",
                "veto_open",
                f"daily volume {self.volume_today_l:.1f}L >= cap {self.max_daily_volume_l}L",
            ))
        else:
            final_open = desired_open

        # Account water actually commanded this tick (worst case = commanded open).
        if final_open:
            self.volume_today_l += self.valve_flow_lpm * (dt_seconds / 60.0)

        self._transition(t, moisture, final_open)
        return SafetyResult(final_open, events, tripped=bool(force_close_reason))

    def _transition(self, t: datetime, moisture: float, final_open: bool) -> None:
        if final_open and not self.valve_open:
            self.watering_since = t
            self.moisture_at_open = moisture
        elif not final_open:
            self.watering_since = None
        self.valve_open = final_open

    def _maybe_reset_day(self, t: datetime) -> None:
        if self._day != t.date():
            self._day = t.date()
            self.volume_today_l = 0.0

    # --- restart survival --------------------------------------------------
    # A latched fault means "wait for a human" — a reboot must not clear it.
    # The daily water budget must survive too, or a crash-restart loop could
    # water past the daily cap. The loop persists this snapshot every tick.

    def snapshot(self) -> dict:
        return {
            "fault_latched": self.fault_latched,
            "fault_reason": self.fault_reason,
            "volume_today_l": self.volume_today_l,
            "day": self._day.isoformat() if self._day else None,
        }

    def restore(self, state: dict) -> None:
        """Inverse of snapshot(). Day rollover needs no special handling here:
        if the restored day is yesterday, the next review() resets the budget."""
        self.fault_latched = bool(state.get("fault_latched", False))
        self.fault_reason = str(state.get("fault_reason", ""))
        self.volume_today_l = float(state.get("volume_today_l", 0.0))
        day = state.get("day")
        self._day = date.fromisoformat(day) if day else None
