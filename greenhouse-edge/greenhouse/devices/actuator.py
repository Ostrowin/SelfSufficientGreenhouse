"""Actuator abstraction — the write side of the Device Gateway boundary.

A valve is the simplest actuator: open or closed. `SimValve` supports a `stuck`
flag so we can inject a hardware fault (valve reports its commanded state, but no
water actually flows) and prove the Safety Guardian catches it.
"""

from __future__ import annotations

from abc import ABC, abstractmethod


class Actuator(ABC):
    @property
    @abstractmethod
    def is_open(self) -> bool:
        ...

    @abstractmethod
    def set(self, open_: bool) -> None:
        ...


class SimValve(Actuator):
    def __init__(self, stuck: bool = False) -> None:
        self._open = False
        self.stuck = stuck  # fault injection: commanded open but no real flow

    @property
    def is_open(self) -> bool:
        return self._open

    def set(self, open_: bool) -> None:
        self._open = open_

    def flow_on(self) -> bool:
        """Whether water is *actually* flowing (unknowable to the controller)."""
        return self._open and not self.stuck


class SimFan(Actuator):
    """On/off ventilation fan. `is_open` reads as "is running" — the Actuator
    seam is a binary switch; the property name just leans towards valves."""

    def __init__(self) -> None:
        self._on = False

    @property
    def is_open(self) -> bool:
        return self._on

    def set(self, open_: bool) -> None:
        self._on = open_


# Later, on the real Pi:
#
# class GpioValve(Actuator):
#     def __init__(self, pin): self._pin = pin; self._open = False
#     def set(self, open_): GPIO.output(self._pin, open_); self._open = open_
