"""Control loop — one tick of the closed control loop.

    read soil sensor ─► log READING(s)     (multi-metric: one event per metric)
        │
        ▼  soil_moisture quality != ok? ─► SAFE STATE: close valve, log, skip tick
        │
        ▼ (optional climate) read air ─► fan rule ─► log DECISION
        │
        ▼
    irrigation rule.decide ─► log DECISION
        │
        ▼ (optional) arbiter ─► may defer a new watering while the fan dries the air
        │
        ▼
    guardian.review ─► log SAFETY_EVENT(s)   (authoritative — may veto / force-close)
        │
        ▼
    actuate valve + fan (only on state change) ─► log COMMAND + COMMAND_RESULT
        │
        ▼
    persist guardian state, advance the simulated world

Crash safety: any exception inside a tick force-closes the valve BEFORE the
process dies — hardware first, logging second. Safe boot: after a restart the
physical actuator state is unknown, so `safe_boot()` closes everything.

The loop owns no policy of its own. Judgment lives in the rules and the
Arbiter; limits live in the Guardian; the loop sequences them and records
everything to the Digital Twin.
"""

from __future__ import annotations

from datetime import datetime, timedelta

from ..devices.sensor import AIR_HUMIDITY, AIR_TEMPERATURE, SOIL_MOISTURE, Reading
from ..twin import events
from ..twin.event_log import EventLog


class ControlLoop:
    def __init__(
        self,
        cultivation_id: str,
        tick_seconds: int,
        sensor,
        valve,
        soil,
        rule,
        guardian,
        log: EventLog,
        start_time: datetime,
        # Optional second domain (Phase 2, simulation first). All-or-nothing:
        # pass every climate part, or none.
        air_sensor=None,
        fan=None,
        air=None,
        fan_rule=None,
        arbiter=None,
    ) -> None:
        self.cid = cultivation_id
        self.dt = tick_seconds
        self.sensor = sensor
        self.valve = valve
        self.soil = soil
        self.rule = rule
        self.guardian = guardian
        self.log = log
        self.sim_time = start_time
        self.watering = False

        self.air_sensor = air_sensor
        self.fan = fan
        self.air = air
        self.fan_rule = fan_rule
        self.arbiter = arbiter
        # True while we are refusing to act on untrusted data — used to log the
        # sensor_fault safety event once per outage, not once per tick.
        self._sensor_fault_active = False

    # --- lifecycle safety -------------------------------------------------

    def safe_boot(self) -> None:
        """Force actuators into the safe state at start. After a crash, reboot
        or power cut the real actuator position is unknown — assume the worst."""
        was_open = self.valve.is_open or (self.fan is not None and self.fan.is_open)
        self.valve.set(False)
        if self.fan is not None:
            self.fan.set(False)
        self.watering = False
        if was_open:
            self.log.append(events.safety_event(
                self.sim_time, self.cid, "safe_boot", "close_actuators",
                "actuator state unknown after start — everything forced closed"))

    def emergency_close(self) -> None:
        """Last-resort close when a tick blows up. Hardware first: the valve
        closes even if logging is what broke."""
        try:
            self.valve.set(False)
            if self.fan is not None:
                self.fan.set(False)
        finally:
            self.watering = False
            try:
                self.log.append(events.safety_event(
                    self.sim_time, self.cid, "crash_safety", "close_valve",
                    "unhandled error in control tick — actuators forced closed"))
            except Exception:
                pass  # the log may be the thing that broke; the valve is already closed

    # --- one tick -----------------------------------------------------------

    def tick(self) -> None:
        try:
            self._tick()
        except Exception:
            self.emergency_close()
            raise

    def _tick(self) -> None:
        t = self.sim_time

        # 1. Sense — one poll may yield several metrics (e.g. the RS485 probe).
        readings = self.sensor.read()
        for r in readings:
            self.log.append(events.reading(t, self.cid, r.sensor, r.value, r.unit, r.quality))

        soil_reading = self._find_soil_moisture(readings)

        # A reading we cannot trust must never drive the valve: a dead probe
        # reports value 0.0 with quality "fault", and 0.0 < any threshold
        # would water nonstop.
        if soil_reading.quality != "ok":
            self._enter_safe_state(t, soil_reading)
            self._advance_world()
            return

        moisture = soil_reading.value
        self._sensor_fault_active = False  # trusted data again -> outage over

        # 2a. Optional climate domain: read air, decide the fan.
        fan_want: bool | None = None
        climate_drying = False
        if self.fan_rule is not None:
            air_values = self._read_air(t)
            fd = self.fan_rule.decide(
                air_values.get(AIR_TEMPERATURE), air_values.get(AIR_HUMIDITY), self.fan.is_open)
            fan_want, climate_drying = fd.want_on, fd.drying
            self.log.append(events.decision(
                t, self.cid, self.fan_rule.name,
                {"air_temperature": air_values.get(AIR_TEMPERATURE),
                 "air_humidity": air_values.get(AIR_HUMIDITY),
                 "fan_on": self.fan.is_open},
                "fan_on" if fd.want_on else "fan_off", fd.reason))

        # 2b. Irrigation decision.
        d = self.rule.decide(moisture, self.watering, t)
        self.log.append(events.decision(
            t, self.cid, self.rule.name,
            {"moisture": moisture, "watering": self.watering},
            "water" if d.want_open else "idle", d.reason))

        # 3. Arbiter — cross-domain conflicts (only exists once there are two loops).
        want_open = d.want_open
        if self.arbiter is not None:
            want_open, arb_reason = self.arbiter.resolve(want_open, self.watering, climate_drying)
            if arb_reason:
                self.log.append(events.decision(
                    t, self.cid, self.arbiter.name,
                    {"irrigation_want": d.want_open, "climate_drying": climate_drying},
                    "defer_irrigation", arb_reason))

        # 4. Safety review (authoritative — may override everything above).
        result = self.guardian.review(t, moisture, want_open, self.dt)
        for check, act, reason in result.events:
            self.log.append(events.safety_event(t, self.cid, check, act, reason))

        # 5. Actuate (only on state change).
        self._apply_valve(t, result.final_open)
        if fan_want is not None:
            self._apply_fan(t, fan_want)
        self.watering = result.final_open

        # 6. Guardian state must survive a restart (latched fault, daily budget).
        self.log.set_state_json("guardian", self.guardian.snapshot())

        self._advance_world()

    # --- helpers ------------------------------------------------------------

    def _enter_safe_state(self, t: datetime, bad: Reading) -> None:
        # Log once per outage — a 2 h probe failure is one incident, not 24.
        # (The degraded readings themselves are still logged every tick.)
        if not self._sensor_fault_active:
            self.log.append(events.safety_event(
                t, self.cid, "sensor_fault", "close_valve",
                f"{bad.sensor} quality '{bad.quality}' — refusing to act on untrusted data"))
            self._sensor_fault_active = True
        self._apply_valve(t, False)
        self.watering = False

    def _read_air(self, t: datetime) -> dict[str, float]:
        values: dict[str, float] = {}
        for r in self.air_sensor.read():
            self.log.append(events.reading(t, self.cid, r.sensor, r.value, r.unit, r.quality))
            if r.quality == "ok":
                values[r.sensor] = r.value
        return values

    def _apply_valve(self, t: datetime, open_: bool) -> None:
        if open_ == self.valve.is_open:
            return
        cmd = "open" if open_ else "close"
        self.valve.set(open_)
        self.log.append(events.command(
            t, self.cid, "water_valve", cmd,
            domain="irrigation", command_type=f"valve.{cmd}"))
        self.log.append(events.command_result(t, self.cid, "water_valve", cmd, ok=True))

    def _apply_fan(self, t: datetime, on: bool) -> None:
        if on == self.fan.is_open:
            return
        cmd = "on" if on else "off"
        self.fan.set(on)
        self.log.append(events.command(
            t, self.cid, "vent_fan", cmd,
            domain="climate", command_type=f"fan.{cmd}"))
        self.log.append(events.command_result(t, self.cid, "vent_fan", cmd, ok=True))

    def _advance_world(self) -> None:
        self.soil.tick(self.dt, self.valve.flow_on())
        if self.air is not None:
            self.air.tick(self.dt, hour=self.sim_time.hour,
                          fan_on=self.fan.is_open, watering=self.valve.flow_on())
        self.sim_time = self.sim_time + timedelta(seconds=self.dt)

    @staticmethod
    def _find_soil_moisture(readings) -> Reading:
        """The irrigation loop cannot run without soil moisture, so its absence
        is a programming/config error, not a runtime condition to paper over."""
        for r in readings:
            if r.sensor == SOIL_MOISTURE:
                return r
        raise ValueError(f"no {SOIL_MOISTURE!r} reading in this poll: {readings!r}")
