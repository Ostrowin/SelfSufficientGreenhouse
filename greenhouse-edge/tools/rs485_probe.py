#!/usr/bin/env python3
"""RS485 bring-up tool — find the device, read its registers, prove the seam.

Runs on the Pi only (needs `minimalmodbus`); nothing in the simulation imports
it. Three subcommands, meant to be used in this order:

    python tools/rs485_probe.py scan                 # which address + baudrate?
    python tools/rs485_probe.py dump --address 1     # which register is what?
    python tools/rs485_probe.py read  --address 1    # through the PRODUCTION path

`read` is the one that matters: it goes through MinimalModbusReader ->
ModbusSensor -> Reading, i.e. exactly what the control loop will use. If `dump`
shows numbers but `read` does not, the bug is in the register map or the scaling
(config), not in the wiring.
"""

from __future__ import annotations

import argparse
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

DEFAULT_PORT = "/dev/serial0"
COMMON_BAUDRATES = [9600, 4800, 19200, 115200]
FUNCTION_CODES = {3: "holding", 4: "input"}


def _instrument(port: str, address: int, baudrate: int, timeout: float):
    import minimalmodbus
    import serial

    inst = minimalmodbus.Instrument(port, address)
    inst.serial.baudrate = baudrate
    inst.serial.bytesize = 8
    inst.serial.parity = serial.PARITY_NONE
    inst.serial.stopbits = 1
    inst.serial.timeout = timeout
    inst.clear_buffers_before_each_transaction = True
    return inst


def _enable_gpio_direction(instrument, gpio: int, de=None):
    """Drive the transceiver's DE/RE pin from a GPIO, around every write.

    Needed only while the HAT's direction jumper sits in the DIR CTRL position
    (the KAmodRPi factory default: GPIO4 selects transmit/receive). With the
    jumper on AUTO the transceiver flips direction by itself and this whole
    function is dead code — which is why it lives in the bring-up tool and not
    in the driver. If you find yourself needing it permanently, move the solder
    jumper to AUTO instead: a blob of tin beats timing-sensitive code inside a
    control loop that must never miss a reading.

    Pass an existing `de` back in (and reuse the return value) to re-wrap a new
    instrument's `write` without re-reserving the pin — gpiozero raises
    GPIOPinInUse if you build a second DigitalOutputDevice on the same GPIO,
    which is exactly what a multi-baudrate scan loop would otherwise do.
    """
    from gpiozero import DigitalOutputDevice

    if de is None:
        de = DigitalOutputDevice(gpio, initial_value=False)  # low = receive
    port = instrument.serial
    original_write = port.write
    bit_time = 10.0 / port.baudrate  # 8N1: 10 bits on the wire per byte

    def write(data):
        de.on()
        n = original_write(data)
        port.flush()                               # tcdrain: FIFO emptied...
        time.sleep(len(data) * bit_time + 0.001)   # ...shift register too
        de.off()                                   # receive before the reply lands
        return n

    port.write = write
    return de


def cmd_scan(args) -> int:
    """Ask every plausible (baudrate, address) pair for one register.

    A device that answers ANYTHING — even an illegal-address exception — is
    alive on the bus; only silence (timeout) means nothing is there.
    """
    import minimalmodbus

    baudrates = [args.baudrate] if args.baudrate else COMMON_BAUDRATES
    last = 247 if args.full else 16
    found: list[tuple[int, int, int]] = []

    print(f"scanning {args.port}: addresses 1-{last}, baudrates {baudrates}")
    de = None  # one GPIO4 handle, reused across baudrates (gpiozero won't re-reserve a pin)
    for baudrate in baudrates:
        inst = _instrument(args.port, 1, baudrate, args.timeout)
        if args.dir_gpio:
            de = _enable_gpio_direction(inst, args.dir_gpio, de)
        for address in range(1, last + 1):
            inst.address = address
            for code in FUNCTION_CODES:
                try:
                    value = inst.read_register(args.register, functioncode=code)
                except minimalmodbus.ModbusException as exc:
                    # The device replied with an error frame -> it EXISTS.
                    print(f"  addr {address:>3} @ {baudrate:>6} fc{code}: replied ({exc.__class__.__name__})")
                    found.append((address, baudrate, code))
                    break
                except Exception:
                    continue  # timeout / CRC — nothing there (or wrong baudrate)
                print(f"  addr {address:>3} @ {baudrate:>6} fc{code} ({FUNCTION_CODES[code]}): "
                      f"reg{args.register} = {value}")
                found.append((address, baudrate, code))
                break
        inst.serial.close()

    print()
    if not found:
        print("NOTHING FOUND. Check, in this order: A/B swapped (harmless, just swap them),")
        print("common GND between sensor supply and Pi, DIR jumper on AUTO, sensor powered,")
        print("serial console still holding the port (raspi-config), --full for addresses >16.")
        return 1
    a, b, code = found[0]
    print(f"use: --address {a} --baudrate {b}   (function code {code} = {FUNCTION_CODES[code]} registers)")
    return 0


def cmd_dump(args) -> int:
    """Read the first N registers as holding AND input, raw + scaled.

    Datasheets for these probes are often wrong or 1-off. This tells you what
    the device actually holds: look for a register that tracks room temperature
    at x10 (e.g. 234 = 23.4 C) and one that tracks humidity the same way.
    """
    inst = _instrument(args.port, args.address, args.baudrate, args.timeout)
    if args.dir_gpio:
        _enable_gpio_direction(inst, args.dir_gpio)
    for code, label in FUNCTION_CODES.items():
        print(f"\n--- {label} registers (function code {code}) ---")
        print(f"{'reg':>4} {'raw':>8} {'signed':>8} {'/10':>8}")
        for reg in range(args.count):
            try:
                raw = inst.read_register(reg, functioncode=code)
                signed = inst.read_register(reg, functioncode=code, signed=True)
            except Exception as exc:
                print(f"{reg:>4} {'-':>8} {'-':>8} {'-':>8}   ({exc.__class__.__name__})")
                continue
            print(f"{reg:>4} {raw:>8} {signed:>8} {signed / 10:>8.1f}")
    inst.serial.close()
    return 0


def cmd_read(args) -> int:
    """Read through the production driver stack, repeatedly.

    Breathe on the sensor: humidity must rise within a few seconds. That is the
    end of bring-up — from here the control loop just needs the config entries.
    """
    from greenhouse.devices.modbus_reader import (AIR_PROBE_FUNCTIONCODE,
                                                  AIR_PROBE_REGISTERS,
                                                  SOIL_PROBE_FUNCTIONCODE,
                                                  SOIL_PROBE_REGISTERS,
                                                  MinimalModbusReader)
    from greenhouse.devices.sensor import (DEFAULT_AIR_SPECS,
                                           DEFAULT_SOIL_SPECS, ModbusSensor)

    registers, specs, code = (
        (AIR_PROBE_REGISTERS, DEFAULT_AIR_SPECS, AIR_PROBE_FUNCTIONCODE) if args.kind == "air"
        else (SOIL_PROBE_REGISTERS, DEFAULT_SOIL_SPECS, SOIL_PROBE_FUNCTIONCODE))
    code = args.functioncode or code
    # The reader builds its own instrument unless we hand it one — that seam is
    # what lets the GPIO direction hack stay out of the driver.
    instrument = None
    if args.dir_gpio:
        instrument = _instrument(args.port, args.address, args.baudrate, args.timeout)
        _enable_gpio_direction(instrument, args.dir_gpio)
    reader = MinimalModbusReader(args.port, args.address, registers, functioncode=code,
                                 baudrate=args.baudrate, timeout=args.timeout,
                                 instrument=instrument)
    sensor = ModbusSensor(reader, specs)

    for _ in range(args.count):
        line = "  ".join(f"{r.sensor}={r.value}{r.unit} [{r.quality}]" for r in sensor.read())
        print(f"{time.strftime('%H:%M:%S')}  {line}")
        time.sleep(args.interval)
    return 0


def cmd_set_address(args) -> int:
    """Write a new Modbus slave address to the sensor's address-config register.

    DANGER: run with **only ONE sensor on the bus**. The write goes to whatever
    device answers at --current, so two probes on the wire both get rewritten
    (and then collide on the same new address).

    The address register is device-specific. `0x07D0` (2000) is the common one
    for the 7-in-1 NPK soil probes this project uses; if the write errors or the
    verify fails, try `--register 256` (0x0100), or check the datasheet. Baud is
    left untouched — only the address changes.
    """
    import minimalmodbus

    if not 1 <= args.new <= 247:
        sys.exit("new address must be in 1..247")

    inst = _instrument(args.port, args.current, args.baudrate, args.timeout)
    de = _enable_gpio_direction(inst, args.dir_gpio) if args.dir_gpio else None
    print(f"writing new address {args.new} to register {args.register} "
          f"(device now at address {args.current} @ {args.baudrate})...")
    try:
        inst.write_register(args.register, args.new, functioncode=args.functioncode)
        print("  write acknowledged")
    except Exception as exc:
        # Some probes apply the change but reply from the NEW address, so the ACK
        # never arrives — treat a write error as "maybe", and let verify decide.
        print(f"  no clean ACK ({exc.__class__.__name__}: {exc}) — verifying anyway")
    inst.serial.close()

    time.sleep(0.5)  # a few probes need a moment before answering on the new address
    inst2 = _instrument(args.port, args.new, args.baudrate, args.timeout)
    if args.dir_gpio:
        _enable_gpio_direction(inst2, args.dir_gpio, de)
    try:
        value = inst2.read_register(0, functioncode=3, signed=True)
        print(f"OK: device now answers at address {args.new} (reg0 = {value})")
        rc = 0
    except Exception as exc:
        print(f"NOT confirmed at {args.new} ({exc.__class__.__name__}). "
              f"Try a different --register (e.g. 256), power-cycle the probe, then `scan`.")
        rc = 1
    inst2.serial.close()
    return rc


def main() -> int:
    parser = argparse.ArgumentParser(description="RS485/Modbus bring-up helper")
    parser.add_argument("--port", default=DEFAULT_PORT)
    parser.add_argument("--dir-gpio", type=int, default=None, metavar="N",
                        help="drive DE/RE from this GPIO (KAmodRPi HAT with the "
                             "jumper on DIR CTRL uses GPIO 4); omit if it is on AUTO")
    sub = parser.add_subparsers(dest="cmd", required=True)

    # --timeout lives on each subcommand: a scan wants to give up fast, a read
    # wants to wait. (A parent-level default would be silently overwritten by
    # the subparser namespace anyway.)
    p = sub.add_parser("scan", help="find address + baudrate of whatever is on the bus")
    p.add_argument("--baudrate", type=int, default=None, help="only this one (default: try the common four)")
    p.add_argument("--register", type=int, default=1, help="register to poke (default 1)")
    p.add_argument("--full", action="store_true", help="addresses 1-247 instead of 1-16 (slow)")
    p.add_argument("--timeout", type=float, default=0.15)
    p.set_defaults(func=cmd_scan)

    p = sub.add_parser("dump", help="print the first N registers, raw and scaled")
    p.add_argument("--address", type=int, required=True)
    p.add_argument("--baudrate", type=int, default=9600)
    p.add_argument("--count", type=int, default=10)
    p.add_argument("--timeout", type=float, default=0.5)
    p.set_defaults(func=cmd_dump)

    p = sub.add_parser("read", help="read via MinimalModbusReader + ModbusSensor (production path)")
    p.add_argument("--address", type=int, required=True)
    p.add_argument("--baudrate", type=int, default=9600)
    p.add_argument("--kind", choices=["air", "soil"], default="air")
    p.add_argument("--functioncode", type=int, choices=[3, 4], default=None,
                   help="override the device family default (3 holding / 4 input)")
    p.add_argument("--count", type=int, default=20)
    p.add_argument("--interval", type=float, default=1.0)
    p.add_argument("--timeout", type=float, default=0.5)
    p.set_defaults(func=cmd_read)

    p = sub.add_parser("set-address", help="change a sensor's Modbus address (ONE sensor on the bus!)")
    p.add_argument("--new", type=int, required=True, help="new address 1..247")
    p.add_argument("--current", type=int, default=1, help="address the sensor answers on now (default 1)")
    p.add_argument("--baudrate", type=int, default=4800)
    p.add_argument("--register", type=int, default=0x07D0,
                   help="address-config register (default 2000/0x07D0; try 256 if that fails)")
    p.add_argument("--functioncode", type=int, choices=[6, 16], default=6,
                   help="write function code (default 6 = write single register)")
    p.add_argument("--timeout", type=float, default=0.5)
    p.set_defaults(func=cmd_set_address)

    args = parser.parse_args()
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
