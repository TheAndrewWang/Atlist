"""Atlist BLE server: the checklist device's Bluetooth side (steps 1-10).

Advertises, validates writes, forwards them to the sketch over Bridge,
notifies presses, keeps clock, config and schedule in state.json, and fires
scheduled reminders on local time.

Runs on the UNO Q's Linux side. See docs/Protocol.md for the contract.
"""

import argparse
import asyncio
import logging
import re
import subprocess
import time

from bless import (
    BlessServer,
    BlessGATTCharacteristic,
    GATTCharacteristicProperties,
    GATTAttributePermissions,
)
from dbus_next.errors import DBusError

# Force authenticated (passkey) pairing.
#
# bless 0.3.0 maps *_encryption_required to BlueZ's UNauthenticated flags
# ("encrypt-read"/"encrypt-write"), which a "Just Works" pairing already
# satisfies - so the phone bonds with no passkey and our DisplayOnly agent is
# never asked to display one. Protocol.md's Pairing rules need the 6-digit
# passkey (MITM protection), so we swap in the authenticated flags
# ("encrypt-authenticated-read"/"-write"), which make BlueZ demand passkey
# entry. bless has no public API for these, so we replace the private flag
# transform; it must run before add_new_characteristic builds the D-Bus objects.
import bless.backends.bluezdbus.characteristic as _bless_char
from bless.backends.bluezdbus.dbus.characteristic import Flags as _BlueZFlags


def _authenticated_flags(flag, permissions):
    if (
        flag == _BlueZFlags.READ
        and GATTAttributePermissions.read_encryption_required in permissions
    ):
        return _BlueZFlags.ENCRYPT_AUTHENTICATED_READ
    if (
        flag == _BlueZFlags.WRITE
        and GATTAttributePermissions.write_encryption_required in permissions
    ):
        return _BlueZFlags.ENCRYPT_AUTHENTICATED_WRITE
    return flag


_bless_char.transform_flags_with_permissions = _authenticated_flags

from bridge import Bridge, FakeBridge, RealBridge
from pairing import PairMode
from rest_sync import keep_rest_synced
from protocol import (
    MAX_REMINDERS,
    Clock,
    Config,
    Message,
    ProtocolError,
    Reminder,
    ScheduleOp,
    encode_press,
    parse_clock,
    parse_config,
    parse_message,
    parse_schedule,
)
from state import State, load_state, reminders_due_at, reset_is_due, save_state

# UUIDs from docs/Protocol.md
SERVICE_UUID = "101ef69f-fe23-4d35-8a19-caa905720000"
MESSAGE_UUID = "101ef69f-fe23-4d35-8a19-caa905720001"
PRESS_UUID = "101ef69f-fe23-4d35-8a19-caa905720002"
CLOCK_UUID = "101ef69f-fe23-4d35-8a19-caa905720003"
CONFIG_UUID = "101ef69f-fe23-4d35-8a19-caa905720004"
SCHEDULE_UUID = "101ef69f-fe23-4d35-8a19-caa905720005"

# For printing, so the log says "message" instead of a long UUID.
NAMES = {
    MESSAGE_UUID: "message",
    PRESS_UUID: "press",
    CLOCK_UUID: "clock",
    CONFIG_UUID: "config",
    SCHEDULE_UUID: "schedule",
}

# Which parser checks each writable characteristic.
PARSERS = {
    MESSAGE_UUID: parse_message,
    CLOCK_UUID: parse_clock,
    CONFIG_UUID: parse_config,
    SCHEDULE_UUID: parse_schedule,
}

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

# Set in main(). on_write is a plain callback from bless, so it reaches the
# bridge and the loop through these.
bridge: Bridge | None = None
loop: asyncio.AbstractEventLoop | None = None
pairing: PairMode | None = None
state: State = State()

# Strong references to running bridge tasks, so they aren't garbage
# collected before they finish. Each removes itself when done.
_tasks: set[asyncio.Task] = set()

# Step 10 schedule. The in-progress draft (None = none open) is memory-only,
# so a dropped sync can never leave a partial schedule live; only `commit`
# lands it in `state.schedule`. `_last_fire_minute` is the local
# (year, month, day, hour, minute) we last stepped past, so each reminder
# fires at most once per minute and a minute that passed while we were down
# isn't replayed (no catch-up). Both are process-local, reset on restart.
_draft: list[Reminder] | None = None
_last_fire_minute: tuple | None = None


def bluetooth_address() -> str:
    """Return the adapter's address, e.g. '14:B5:CD:F0:F2:79'.

    Reads the 'Controller XX:XX:XX:XX:XX:XX' line from `bluetoothctl show`.
    """
    out = subprocess.run(
        ["bluetoothctl", "show"], capture_output=True, text=True, check=True
    ).stdout
    match = re.search(r"Controller ((?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2})", out)
    if not match:
        raise RuntimeError(f"No Bluetooth controller found in:\n{out}")
    return match.group(1)


def device_name(address: str) -> str:
    """'AA:BB:CC:DD:3F:2A' -> 'Checklist-3F2A' (Protocol.md, Device name)."""
    last4 = address.replace(":", "")[-4:].upper()
    return f"Checklist-{last4}"


def label(characteristic: BlessGATTCharacteristic) -> str:
    uuid = str(characteristic.uuid).lower()
    return NAMES.get(uuid, uuid)


def on_read(characteristic: BlessGATTCharacteristic) -> bytearray:
    """bless calls this whenever a phone reads a characteristic."""
    logger.info(f"Read {label(characteristic)} -> {characteristic.value!r}")
    return characteristic.value


def on_write(characteristic: BlessGATTCharacteristic, value: bytearray) -> None:
    """bless calls this whenever a phone writes a characteristic.

    The payload is parsed first. If it breaks a Protocol.md rule, nothing is
    stored and a DBusError named org.bluez.Error.Failed is raised. bless
    passes it up to dbus-next, which replies to BlueZ with that error, and
    BlueZ fails the phone's write with ATT error 0x80. Any other error name
    (a plain ProtocolError, for example) is reported to the phone as a
    successful write.
    """
    name = label(characteristic)
    parser = PARSERS.get(str(characteristic.uuid).lower())
    try:
        if parser is None:
            raise ProtocolError(f"{name} is not writable")
        parsed = parser(value)
    except ProtocolError as e:
        logger.warning(f"Rejected {name} write {bytes(value)!r}: {e}")
        raise DBusError("org.bluez.Error.Failed", str(e)) from e

    if isinstance(parsed, Clock):
        _commit(name, state.with_clock(parsed))
    elif isinstance(parsed, Config):
        new = state.with_config(parsed)
        if new.last_reset is None:  # first config starts the reset cycle now
            new = new.with_reset()
        _commit(name, new)
    elif isinstance(parsed, ScheduleOp):
        # May raise org.bluez.Error.Failed for the stateful rules (no open
        # draft, or the cap), before the write is acknowledged below.
        _apply_schedule(name, parsed)

    characteristic.value = value
    print(f"Write {name}: {parsed}", flush=True)

    # An accepted write means the phone is paired, so pair mode can end.
    if pairing is not None:
        pairing.on_write()

    if isinstance(parsed, Message):
        _run(bridge.show(parsed.line1, parsed.line2, parsed.beep, parsed.hold))
    elif isinstance(parsed, Config):
        _run(bridge.rest(parsed.rest1, parsed.rest2))
    elif isinstance(parsed, Clock):
        logger.info(f"Local now: {state.local_now():%Y-%m-%d %H:%M:%S %z}")


def _rest_lines() -> tuple[str, str]:
    """The resting screen: the last config's, or the default before any config
    (an unconfigured device still needs a rest, or its button stays dead)."""
    if state.config is not None:
        return state.config.rest1, state.config.rest2
    return "Atlist", "No task loaded"


def _commit(name: str, new_state: State) -> None:
    """Save `new_state` to state.json, then make it current.

    If the save fails, the write is rejected and nothing changes, so the
    phone knows the setting didn't stick.
    """
    global state
    try:
        save_state(new_state)
    except OSError as e:
        logger.error(f"Couldn't save {name} to state.json: {e!r}")
        raise DBusError("org.bluez.Error.Failed", f"couldn't save {name}") from e
    state = new_state


def _run(coro) -> None:
    """Start a bridge call from a sync callback and log its outcome.

    The BLE write has already succeeded by now: the payload was valid, and
    a slow or failed sketch shouldn't hold up or fail the phone's write.
    """
    task = loop.create_task(coro)
    _tasks.add(task)
    task.add_done_callback(_finished)


def _finished(task: asyncio.Task) -> None:
    _tasks.discard(task)
    if task.cancelled():
        return
    if (e := task.exception()) is not None:
        logger.error(f"Bridge call failed: {e!r}")
    elif task.result() is not True:
        logger.warning(f"Bridge call returned {task.result()!r}")


def _maybe_reset(now: float | None = None) -> None:
    """Fire `clear_done` when a reset cycle is due, then persist the anchor.

    Called once a second from the main loop; `reset_hours` is coarse (1-168),
    so a per-second check is cheap enough. The new anchor is saved *before*
    `clear_done` runs, so a reboot resumes the cycle instead of repeating it.
    If the save fails we skip this tick and retry on the next, rather than
    clearing without a saved anchor.
    """
    global state
    now = time.time() if now is None else now
    if not reset_is_due(state, now):
        return
    anchored = state.with_reset(now)
    try:
        save_state(anchored)
    except OSError as e:
        logger.error(f"Couldn't persist reset time, will retry: {e!r}")
        return
    state = anchored
    logger.info(f"Reset cycle ({state.config.reset_hours}h): clear_done")
    _run(bridge.clear_done())


def _apply_schedule(name: str, op: ScheduleOp) -> None:
    """Run one schedule write against the in-progress draft (step 10).

    `clear` opens an empty draft, `add` appends to it, `commit` swaps the draft
    into the live schedule and persists it. The stateful rules that parse_schedule
    can't see are enforced here, each as a rejected BLE write (org.bluez.Error.Failed):
    an `add`/`commit` needs an open draft, and a draft holds at most MAX_REMINDERS.
    """
    global _draft
    if op.verb == "clear":
        _draft = []
    elif op.verb == "add":
        if _draft is None:
            raise DBusError("org.bluez.Error.Failed", "add without a clear first")
        if len(_draft) >= MAX_REMINDERS:
            raise DBusError(
                "org.bluez.Error.Failed", f"more than {MAX_REMINDERS} reminders"
            )
        _draft.append(op.reminder)
    elif op.verb == "commit":
        if _draft is None:
            raise DBusError("org.bluez.Error.Failed", "commit without a clear first")
        _commit(name, state.with_schedule(_draft))  # may raise on a save failure
        logger.info(f"Schedule committed: {len(_draft)} reminder(s)")
        _draft = None


def _maybe_fire_schedule(now: float | None = None) -> None:
    """Fire any schedule reminders due this local minute (step 10).

    Called once a second from the main loop. We act only when the local minute
    changes, so each reminder fires once; the very first change after start (or
    after the clock first syncs) only sets the baseline, so a minute that
    already passed while we were down isn't replayed.
    """
    global _last_fire_minute
    if not state.clock_synced:  # no local time yet; wait for a clock write
        return
    local = state.local_now(now)
    minute = (local.year, local.month, local.day, local.hour, local.minute)
    if minute == _last_fire_minute:
        return
    first = _last_fire_minute is None
    _last_fire_minute = minute
    if first:
        return  # baseline only; fire from the next minute on
    for r in reminders_due_at(state, local):
        logger.info(f"Reminder due {local:%H:%M}: {r.line1!r} / {r.line2!r}")
        _run(bridge.show(r.line1, r.line2, r.beep, r.hold))


def notify_press(server: BlessServer, count: int) -> None:
    """Set `press` to the new count and notify subscribed phones.

    The bridge calls this on the asyncio loop's thread, so touching bless
    here is safe. In bless 0.3.0, update_value() pushes the characteristic's
    stored value to subscribers, so set .value first.
    """
    press = server.get_characteristic(PRESS_UUID)
    press.value = bytearray(encode_press(count))
    if server.update_value(SERVICE_UUID, PRESS_UUID):
        logger.info(f"Notify press -> {count}")
    else:
        logger.error("Notify press failed: service not found")


async def main(use_real_bridge: bool) -> None:
    global bridge, loop, state, pairing
    loop = asyncio.get_running_loop()
    bridge = RealBridge() if use_real_bridge else FakeBridge()
    logger.info(f"Using {type(bridge).__name__}")
    bridge.start(loop)

    # Bring back the resting screen from the last config write.
    state = load_state()
    if state.config is not None:
        logger.info(f"Loaded state.json: {state.config}")
        if state.last_reset is None:  # configured before step 8 added the anchor
            try:
                anchored = state.with_reset()
                save_state(anchored)
                state = anchored
            except OSError as e:
                logger.error(f"Couldn't anchor reset cycle: {e!r}")
    else:
        logger.info("No config in state.json yet; sending default rest")

    # Protocol.md "Before the first rest": the sketch ignores presses until it
    # gets a rest, and forgets it whenever it restarts. Keep re-sending it
    # (rest_sync.py) instead of sending it once, which failed when the server
    # started before the sketch at boot.
    rest_task = loop.create_task(keep_rest_synced(bridge.rest, _rest_lines))

    name = device_name(bluetooth_address())
    server = BlessServer(name=name, loop=loop)
    server.read_request_func = on_read
    server.write_request_func = on_write

    await server.add_new_service(SERVICE_UUID)

    # Phone -> device: write only. Protocol.md Pairing: every characteristic
    # needs an authenticated (passkey-paired) link, so an unpaired phone can't
    # write. write_encryption_required -> BlueZ "encrypt-authenticated-write"
    # via the _authenticated_flags patch above.
    for uuid in (MESSAGE_UUID, CLOCK_UUID, CONFIG_UUID, SCHEDULE_UUID):
        await server.add_new_characteristic(
            SERVICE_UUID,
            uuid,
            GATTCharacteristicProperties.write,
            None,
            GATTAttributePermissions.writeable
            | GATTAttributePermissions.write_encryption_required,
        )

    # Device -> phone: read + notify, starting at "0". Reading also needs an
    # authenticated link (read_encryption_required ->
    # BlueZ "encrypt-authenticated-read" via the patch above).
    await server.add_new_characteristic(
        SERVICE_UUID,
        PRESS_UUID,
        GATTCharacteristicProperties.read | GATTCharacteristicProperties.notify,
        bytearray(b"0"),
        GATTAttributePermissions.readable
        | GATTAttributePermissions.read_encryption_required,
    )

    await server.start()
    bridge.on_pressed(lambda count: notify_press(server, count))

    # Step 7: passkey pairing. bless has no agent, so PairMode registers a
    # BlueZ DisplayOnly agent and drives the pairable window. It's additive, so
    # if BlueZ/D-Bus is unavailable the rest of the server still runs.
    try:
        pairing = await PairMode.create(bridge)
        bridge.on_pair_hold(pairing.on_pair_hold)
    except Exception as e:
        pairing = None
        logger.warning(f"Pairing unavailable: {e!r}")

    logger.info(f"Advertising as {name}. Ctrl+C to stop.")

    try:
        while True:
            await asyncio.sleep(1)
            now = time.time()
            _maybe_reset(now)
            _maybe_fire_schedule(now)
    finally:
        # Runs on Ctrl+C too, so BlueZ is left clean.
        rest_task.cancel()
        if pairing is not None:
            await pairing.close()
        await server.stop()
        logger.info("Stopped.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument(
        "--bridge",
        choices=("fake", "real"),
        default="fake",
        help="fake: print calls, type p/h for the button (default). "
             "real: talk to the sketch through arduino-router.",
    )
    args = parser.parse_args()
    try:
        asyncio.run(main(args.bridge == "real"))
    except KeyboardInterrupt:
        pass
