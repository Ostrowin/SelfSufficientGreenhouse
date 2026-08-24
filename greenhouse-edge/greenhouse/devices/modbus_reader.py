"""Real RS485 reader — the only file that will ever touch the serial port.

Wraps `minimalmodbus` (lazy import: the simulation and tests never need it —
see requirements.txt). One instance = one slave device on the bus.

Hardware bring-up checklist (ToDo Faza 1) — driven by `tools/rs485_probe.py`:
  1. RS485 on the Pi UART (`/dev/serial0`, KAmodRPi CAN RS485 HAT with the
     direction jumper on AUTO) or a USB-RS485 adapter (`/dev/ttyUSB0`),
  2. `rs485_probe.py scan` -> address + baudrate into config.json,
  3. `rs485_probe.py dump` -> confirm the register numbers below and the
     function code (soil probes answer on 3, XY-MD02 measurements on 4),
  4. calibrate: measured offsets go into MetricSpec.offset via config.

Everything above this file (ModbusSensor, the loop, the Guardian) is already
proven against SimModbusBus — this reader is the only untested seam left.
"""

from __future__ import annotations

# Register maps: {metric_name: register_number}. Numbers below are the typical
# layout for these device families — CONFIRM against the actual datasheet.
SOIL_PROBE_REGISTERS: dict[str, int] = {
    "soil_moisture":    0,
    "soil_temperature": 1,
    "soil_ec":          2,
    "soil_ph":          3,
    "soil_n":           4,
    "soil_p":           5,
    "soil_k":           6,
}

# Deployed air probe (white IP67 RS485 temp/humidity, 2026-08 bring-up): reg0 =
# relative humidity, reg1 = temperature, both x10, on holding registers (fc3).
# CONFIRMED against the real device (`rs485_probe.py dump`), not the datasheet —
# it is NOT the XY-MD02 (temp@1/humidity@2, fc4) the code first assumed. This
# unit happens to mirror the same data on fc4 too; fc3 matches the soil family.
AIR_PROBE_REGISTERS: dict[str, int] = {
    "air_humidity":    0,
    "air_temperature": 1,
}

# Modbus function code per device family — reading with the wrong one gets you an
# "illegal data address" exception, not data. Both our probe families answer on
# holding registers (fc3); an XY-MD02-style probe would need fc4 (input).
SOIL_PROBE_FUNCTIONCODE = 3   # holding registers
AIR_PROBE_FUNCTIONCODE = 3    # holding registers (reg0 = RH, reg1 = temperature)


class MinimalModbusReader:
    """Reader callable for ModbusSensor: returns {metric: raw_register}.

    Any serial/Modbus error propagates as an exception — ModbusSensor turns
    that into stale/fault quality; nothing here should swallow errors.
    """

    def __init__(self, port: str, address: int, registers: dict[str, int],
                 baudrate: int = 9600, timeout: float = 1.0,
                 functioncode: int = SOIL_PROBE_FUNCTIONCODE, instrument=None) -> None:
        if instrument is None:
            import minimalmodbus  # lazy: only real hardware needs it
            instrument = minimalmodbus.Instrument(port, address)
            instrument.serial.baudrate = baudrate
            instrument.serial.timeout = timeout
            # These probes answer within milliseconds; leftover bytes from a
            # timed-out previous transaction would be read as the next reply.
            instrument.clear_buffers_before_each_transaction = True
        self._instrument = instrument
        self._registers = registers
        self._functioncode = functioncode

    def __call__(self) -> dict[str, int]:
        # signed: temperature below zero comes back as two's complement, which
        # unsigned would report as ~65000 -> "fault" instead of a frosty night.
        return {metric: self._instrument.read_register(
                    register, functioncode=self._functioncode, signed=True)
                for metric, register in self._registers.items()}
