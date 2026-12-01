"""Tests for PairMode's enter/exit logic, with a fake adapter and bridge.

No BlueZ or D-Bus: PairMode is built without `_setup()`, and the adapter is a
stand-in that records the pairable/discoverable calls. Run with `pytest` in
device/server/.
"""

import asyncio

import pytest
from dbus_next import Variant

import pairing
from pairing import PairMode


class FakeBridge:
    def __init__(self):
        self.calls = []

    async def pair_show(self, passkey):
        self.calls.append(("pair_show", passkey))
        return True

    async def pair_end(self):
        self.calls.append(("pair_end",))
        return True


class FakeAdapter:
    def __init__(self):
        self.pairable = False
        self.discoverable = False

    async def set_pairable_timeout(self, s): pass
    async def set_discoverable_timeout(self, s): pass

    async def set_pairable(self, v):
        self.pairable = v

    async def set_discoverable(self, v):
        self.discoverable = v


def make():
    bridge = FakeBridge()
    pm = PairMode(bridge, "hci0")
    pm._adapter = FakeAdapter()
    return pm, bridge


async def settle():
    # Let tasks made with create_task (pair_show, _exit, pair_end) run.
    for _ in range(5):
        await asyncio.sleep(0)


def run(coro):
    asyncio.run(coro)


def test_paired_change_ends_pair_mode():
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm._show_passkey("481732")
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Paired": Variant("b", True)}, [])
        await settle()
        assert bridge.calls == [("pair_show", "481732"), ("pair_end",)]
        assert not pm._adapter.pairable and not pm._adapter.discoverable
    run(body())


def test_bonded_change_ends_pair_mode():
    # A phone the board already knew: Paired stays true, only Bonded changes.
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm._show_passkey("000123")
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Bonded": Variant("b", True)}, [])
        await settle()
        assert bridge.calls[-1] == ("pair_end",)
    run(body())


def test_first_write_after_passkey_ends_pair_mode():
    # BlueZ sent no change we could see, but the phone wrote, so it's paired.
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm._show_passkey("111111")
        await settle()
        pm.on_write()
        await settle()
        assert bridge.calls == [("pair_show", "111111"), ("pair_end",)]
        assert not pm._pairing and not pm._passkey_shown
    run(body())


def test_write_without_passkey_keeps_pair_mode():
    # An already-paired phone writing its clock mustn't end someone's pairing.
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm.on_write()
        await settle()
        assert pm._pairing
        assert bridge.calls == []
    run(body())


def test_passkey_after_window_is_cleared(monkeypatch):
    # The 2-minute window timed out, then a phone paired anyway: the LCD
    # showed PAIR MODE forever before this fix.
    monkeypatch.setattr(pairing, "PAIR_SECONDS", 0.01)
    monkeypatch.setattr(pairing, "PASSKEY_SECONDS", 0.01)

    async def body():
        pm, bridge = make()
        await pm.enter()
        await asyncio.sleep(0.05)
        assert bridge.calls == [("pair_end",)]  # window timed out

        pm._show_passkey("222222")
        await asyncio.sleep(0.05)
        assert bridge.calls == [("pair_end",), ("pair_show", "222222"), ("pair_end",)]
        assert not pm._passkey_shown
    run(body())


def test_paired_after_window_clears_passkey():
    async def body():
        pm, bridge = make()
        pm._show_passkey("333333")  # never entered pair mode
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Paired": Variant("b", True)}, [])
        await settle()
        assert bridge.calls == [("pair_show", "333333"), ("pair_end",)]
        assert pm._timeout_task is None
    run(body())


def test_timeout_still_ends_pair_mode(monkeypatch):
    monkeypatch.setattr(pairing, "PAIR_SECONDS", 0.01)

    async def body():
        pm, bridge = make()
        await pm.enter()
        assert pm._adapter.pairable
        await asyncio.sleep(0.05)
        assert bridge.calls == [("pair_end",)]
        assert not pm._adapter.pairable
    run(body())


def test_exit_runs_once():
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm._show_passkey("444444")
        pm.on_write()
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Paired": Variant("b", True)}, [])
        await settle()
        assert bridge.calls.count(("pair_end",)) == 1
    run(body())


def test_unrelated_property_change_ignored():
    async def body():
        pm, bridge = make()
        await pm.enter()
        pm._show_passkey("555555")
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Connected": Variant("b", True)}, [])
        pm._paired_watcher("/dev1")("org.bluez.Device1", {"Paired": Variant("b", False)}, [])
        await settle()
        assert pm._pairing
        assert ("pair_end",) not in bridge.calls
    run(body())
