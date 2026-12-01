"""Step 7: BLE passkey pairing, via a BlueZ agent (dbus-next).

`bless` has no pairing agent, so this module adds one. The flow (Protocol.md,
"Pairing"):

  1. The caregiver holds the button 3 s -> the sketch notifies `pair_hold`.
  2. `on_pair_hold()` makes the adapter pairable + discoverable for 2 minutes.
  3. The phone starts pairing. BlueZ (capability "DisplayOnly") generates a
     6-digit passkey and calls our agent's `DisplayPasskey`, which we forward to
     the sketch's LCD via `bridge.pair_show(passkey)`.
  4. On a successful pair or after the 2 minutes, we call `bridge.pair_end()`
     and stop being pairable. "Successful pair" is any of: a Device1's `Paired`
     or `Bonded` going true, or the first write from a phone after a passkey
     was shown (writes need an authenticated link, so pairing must have
     worked). `Paired` alone isn't enough: a phone the board already knew
     re-pairs without `Paired` changing.
  5. Whenever a passkey is on the LCD, a timer clears it. Without this, a
     pairing that starts after the 2-minute window (the agent is still
     registered) would leave PAIR MODE on the LCD until the sketch restarts.

Everything here runs on the asyncio loop, same as the rest of the server. The
agent methods return immediately (they only schedule the Bridge call as a task),
so BlueZ never waits on the sketch for its D-Bus reply.

Encryption itself (which forces pairing before any read/write) is set in
ble_server.py via the characteristics' *_encryption_required permissions; this
module only runs the pairing handshake.
"""

import asyncio
import logging

from dbus_next.aio import MessageBus
from dbus_next.constants import BusType
from dbus_next.errors import DBusError
from dbus_next.service import ServiceInterface, method

logger = logging.getLogger(__name__)

BLUEZ = "org.bluez"
AGENT_PATH = "/com/atlist/agent"
CAPABILITY = "DisplayOnly"   # BlueZ generates the passkey; we only display it.
PAIR_SECONDS = 120           # Protocol.md: pair mode lasts 2 minutes.
PASSKEY_SECONDS = 60         # A passkey shown outside pair mode is cleared after this.

DEVICE_IFACE = "org.bluez.Device1"
PROPS_IFACE = "org.freedesktop.DBus.Properties"


class Agent(ServiceInterface):
    """An org.bluez.Agent1 object. BlueZ calls these over D-Bus during pairing.

    Only `DisplayPasskey` matters for a DisplayOnly device: we show the passkey.
    The input methods are rejected (we can display, not type), and `Cancel`
    tells us pairing was aborted.
    """

    def __init__(self, on_passkey, on_cancel) -> None:
        super().__init__("org.bluez.Agent1")
        self._on_passkey = on_passkey   # (code: str) -> None
        self._on_cancel = on_cancel     # () -> None

    @method(name="Release")
    def release(self) -> None:
        logger.info("Agent released by BlueZ")

    @method(name="DisplayPasskey")
    def display_passkey(self, device: "o", passkey: "u", entered: "q") -> None:
        # passkey is a uint32 0..999999; the LCD shows 6 digits (Protocol.md).
        code = f"{passkey:06d}"
        logger.info("DisplayPasskey %s for %s (entered=%d)", code, device, entered)
        self._on_passkey(code)

    @method(name="DisplayPinCode")
    def display_pin_code(self, device: "o", pincode: "s") -> None:
        # Legacy BR/EDR pin flow; BLE uses passkeys. Nothing to show.
        logger.info("DisplayPinCode %s for %s (ignored)", pincode, device)

    @method(name="RequestConfirmation")
    def request_confirmation(self, device: "o", passkey: "u") -> None:
        # Numeric-comparison / Just Works. A DisplayOnly device shouldn't be
        # asked this; reject so a wrong passkey can't slip through unconfirmed.
        raise DBusError("org.bluez.Error.Rejected", "confirmation not supported")

    @method(name="RequestAuthorization")
    def request_authorization(self, device: "o") -> None:
        raise DBusError("org.bluez.Error.Rejected", "authorization not supported")

    @method(name="RequestPasskey")
    def request_passkey(self, device: "o") -> "u":
        raise DBusError("org.bluez.Error.Rejected", "cannot enter a passkey")

    @method(name="RequestPinCode")
    def request_pin_code(self, device: "o") -> "s":
        raise DBusError("org.bluez.Error.Rejected", "cannot enter a pincode")

    @method(name="AuthorizeService")
    def authorize_service(self, device: "o", uuid: "s") -> None:
        # Allow our GATT service to be used once paired. (returns = accept)
        logger.info("AuthorizeService %s for %s", uuid, device)

    @method(name="Cancel")
    def cancel(self) -> None:
        logger.info("Pairing cancelled by BlueZ")
        self._on_cancel()


class PairMode:
    """Owns the agent and drives the 2-minute pairable window.

    Build it with `await PairMode.create(bridge)`, then wire
    `bridge.on_pair_hold(pair.on_pair_hold)`. Call `await pair.close()` on
    shutdown to unregister the agent and leave BlueZ clean.
    """

    def __init__(self, bridge, adapter: str) -> None:
        self._bridge = bridge
        self._adapter_name = adapter
        self._loop = asyncio.get_running_loop()
        self._pairing = False         # adapter is pairable + discoverable
        self._passkey_shown = False   # LCD shows PAIR MODE (pair_show sent, no pair_end yet)
        self._timeout_task: asyncio.Task | None = None
        self._bus: MessageBus | None = None
        self._adapter = None          # org.bluez.Adapter1 proxy interface
        self._agent: Agent | None = None
        self._om = None               # ObjectManager proxy interface
        self._watched: dict[str, tuple] = {}  # device path -> (proxy, props)

    @classmethod
    async def create(cls, bridge, adapter: str = "hci0") -> "PairMode":
        self = cls(bridge, adapter)
        await self._setup()
        return self

    # --- setup / teardown -------------------------------------------------

    async def _setup(self) -> None:
        self._bus = await MessageBus(bus_type=BusType.SYSTEM).connect()

        # Export and register the agent, and make it the default so BlueZ
        # routes phone-initiated pairing to it.
        self._agent = Agent(on_passkey=self._show_passkey, on_cancel=self._cancelled)
        self._bus.export(AGENT_PATH, self._agent)
        manager = await self._interface("/org/bluez", "org.bluez.AgentManager1")
        await manager.call_register_agent(AGENT_PATH, CAPABILITY)
        try:
            await manager.call_request_default_agent(AGENT_PATH)
        except DBusError as e:
            logger.warning("RequestDefaultAgent failed (%s); another agent may "
                           "be default (e.g. bluetoothctl)", e)
        logger.info("BlueZ pairing agent registered (%s) at %s", CAPABILITY, AGENT_PATH)

        # Adapter, for the pairable/discoverable window.
        self._adapter = await self._interface(
            f"/org/bluez/{self._adapter_name}", "org.bluez.Adapter1"
        )

        # Watch every known/new device so we notice when one becomes Paired.
        self._om = await self._interface("/", "org.freedesktop.DBus.ObjectManager")
        self._om.on_interfaces_added(self._on_interfaces_added)
        for path, ifaces in (await self._om.call_get_managed_objects()).items():
            if DEVICE_IFACE in ifaces:
                await self._watch_device(path)

    async def _interface(self, path: str, iface: str):
        intro = await self._bus.introspect(BLUEZ, path)
        return self._bus.get_proxy_object(BLUEZ, path, intro).get_interface(iface)

    async def close(self) -> None:
        try:
            if self._pairing or self._passkey_shown:
                await self._exit("shutdown")
            if self._bus is not None:
                manager = await self._interface("/org/bluez", "org.bluez.AgentManager1")
                await manager.call_unregister_agent(AGENT_PATH)
        except Exception as e:  # cleanup is best-effort
            logger.warning("Pairing cleanup: %r", e)
        finally:
            if self._bus is not None:
                self._bus.disconnect()

    # --- entering / leaving pair mode -------------------------------------

    def on_pair_hold(self) -> None:
        """Bridge calls this on the loop thread when the button is held 3 s."""
        self._loop.create_task(self.enter())

    async def enter(self) -> None:
        if self._pairing:
            logger.info("Already in pair mode")
            return
        self._pairing = True
        try:
            # PairableTimeout makes BlueZ drop pairable on its own after the
            # window; our own timer (below) handles the pair_end() call.
            await self._adapter.set_pairable_timeout(PAIR_SECONDS)
            await self._adapter.set_discoverable_timeout(PAIR_SECONDS)
            await self._adapter.set_pairable(True)
            await self._adapter.set_discoverable(True)
        except DBusError as e:
            logger.error("Couldn't enter pair mode: %s", e)
            self._pairing = False
            return
        logger.info("Pair mode: pairable + discoverable for %d s", PAIR_SECONDS)
        self._start_timer(PAIR_SECONDS)

    def _start_timer(self, seconds: float) -> None:
        if self._timeout_task is not None:
            self._timeout_task.cancel()
        self._timeout_task = self._loop.create_task(self._run_timeout(seconds))

    async def _run_timeout(self, seconds: float) -> None:
        try:
            await asyncio.sleep(seconds)
        except asyncio.CancelledError:
            return
        self._timeout_task = None  # finished; don't let _exit cancel ourselves
        logger.info("Pair mode timed out")
        await self._exit("timeout")

    async def _exit(self, reason: str) -> None:
        """Leave pair mode: stop being pairable and clear the LCD.

        Runs if either is still on, so a passkey shown after the window
        closed is cleared too.
        """
        was_pairing, was_shown = self._pairing, self._passkey_shown
        if not was_pairing and not was_shown:
            return
        self._pairing = False
        self._passkey_shown = False
        if self._timeout_task is not None:
            self._timeout_task.cancel()
            self._timeout_task = None
        if was_pairing:
            try:
                await self._adapter.set_pairable(False)
                await self._adapter.set_discoverable(False)
            except DBusError as e:
                logger.warning("Couldn't clear pairable/discoverable: %s", e)
        logger.info("Pair mode ended (%s)", reason)
        self._loop.create_task(self._bridge.pair_end())

    def on_write(self) -> None:
        """ble_server calls this after any accepted phone write.

        Writes need an authenticated link, so a write while the passkey is
        on the LCD means pairing worked, even if BlueZ never sent a
        Paired/Bonded change we could see.
        """
        if self._passkey_shown:
            self._loop.create_task(self._exit("first write"))

    # --- callbacks from the agent -----------------------------------------

    def _show_passkey(self, code: str) -> None:
        logger.info("Passkey %s -> LCD via pair_show", code)
        self._passkey_shown = True
        if not self._pairing:
            # Outside the 2-minute window (it already timed out, or the phone
            # started pairing on its own): nothing else would clear the LCD.
            self._start_timer(PASSKEY_SECONDS)
        self._loop.create_task(self._bridge.pair_show(code))

    def _cancelled(self) -> None:
        self._loop.create_task(self._exit("cancelled"))

    # --- watching devices for a successful pair ---------------------------

    def _on_interfaces_added(self, path: str, interfaces: dict) -> None:
        if DEVICE_IFACE not in interfaces:
            return
        self._loop.create_task(self._watch_device(path))
        if self._is_paired(interfaces[DEVICE_IFACE]) and self._in_pair_mode():
            self._loop.create_task(self._exit("paired"))

    @staticmethod
    def _is_paired(props: dict) -> bool:
        """True if `Paired` or `Bonded` is (or just became) true."""
        for key in ("Paired", "Bonded"):
            value = props.get(key)
            if value is not None and value.value:
                return True
        return False

    def _in_pair_mode(self) -> bool:
        return self._pairing or self._passkey_shown

    async def _watch_device(self, path: str) -> None:
        if path in self._watched:
            return
        try:
            intro = await self._bus.introspect(BLUEZ, path)
            obj = self._bus.get_proxy_object(BLUEZ, path, intro)
            props = obj.get_interface(PROPS_IFACE)
        except Exception as e:
            logger.debug("Can't watch device %s: %r", path, e)
            return
        self._watched[path] = (obj, props)
        props.on_properties_changed(self._paired_watcher(path))

    def _paired_watcher(self, path: str):
        """Build the PropertiesChanged handler for one device.

        dbus-next requires exactly 3 parameters (interface, changed,
        invalidated), so `path` is captured by closure, not a 4th argument.
        """
        def on_changed(iface: str, changed: dict, invalidated: list) -> None:
            if iface != DEVICE_IFACE:
                return
            if self._is_paired(changed) and self._in_pair_mode():
                logger.info("Device %s paired", path)
                self._loop.create_task(self._exit("paired"))

        return on_changed
