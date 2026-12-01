"""Tests for the schedule characteristic (step 10): parse_schedule in
protocol.py and reminders_due_at / schedule persistence in state.py.

Pure Python, no Bluetooth. Run with `pytest` in device/server/.

The stateful parts (the draft state machine and the firing baseline) live in
ble_server.py, which needs bless/BlueZ, so they're checked on hardware, not here.
"""

import json
from datetime import datetime

import pytest

from protocol import (
    MAX_REMINDERS,
    Clock,
    ProtocolError,
    Reminder,
    ScheduleOp,
    parse_schedule,
)
from state import State, load_state, reminders_due_at, save_state

SIXTEEN = "A" * 16
SEVENTEEN = "A" * 17
ADD = b"add|08:00|1111111|TAKE MEDS|With breakfast|1|0"


# --- parse_schedule: verbs ----------------------------------------------------


def test_clear():
    assert parse_schedule(b"clear") == ScheduleOp("clear")


def test_commit():
    assert parse_schedule(b"commit") == ScheduleOp("commit")


def test_add_protocol_example():
    assert parse_schedule(ADD) == ScheduleOp(
        "add", Reminder(8 * 60, "1111111", "TAKE MEDS", "With breakfast", 1, 0)
    )


def test_add_accepts_bytearray():
    # bless hands on_write a bytearray, not bytes.
    assert parse_schedule(bytearray(ADD)).reminder.time_min == 8 * 60


def test_unknown_verb_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule(b"delete")


def test_clear_with_extra_fields_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule(b"clear|now")


def test_commit_with_extra_fields_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule(b"commit|1")


def test_add_wrong_field_count_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule(b"add|08:00|1111111|only three")


def test_non_ascii_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule("add|08:00|1111111|café|x|0|0".encode("utf-8"))


# --- add: time ----------------------------------------------------------------


def test_midnight_is_zero():
    assert parse_schedule(b"add|00:00|1111111|a|b|0|0").reminder.time_min == 0


def test_last_minute_of_day():
    assert parse_schedule(b"add|23:59|1111111|a|b|0|0").reminder.time_min == 23 * 60 + 59


@pytest.mark.parametrize("bad", [b"24:00", b"23:60", b"8:00", b"0800", b"08:0", b"08:000"])
def test_bad_time_rejected(bad):
    with pytest.raises(ProtocolError):
        parse_schedule(b"add|" + bad + b"|1111111|a|b|0|0")


# --- add: days ----------------------------------------------------------------


def test_weekdays_pattern():
    assert parse_schedule(b"add|08:00|1111100|a|b|0|0").reminder.days == "1111100"


def test_never_pattern_allowed():
    # All-zero is a valid shape (a reminder that never fires); not our job to forbid.
    assert parse_schedule(b"add|08:00|0000000|a|b|0|0").reminder.days == "0000000"


@pytest.mark.parametrize("bad", [b"111111", b"11111111", b"1111112", b"abcdefg"])
def test_bad_days_rejected(bad):
    with pytest.raises(ProtocolError):
        parse_schedule(b"add|08:00|" + bad + b"|a|b|0|0")


# --- add: text and numbers reuse the message rules ----------------------------


def test_empty_lines_allowed():
    r = parse_schedule(b"add|08:00|1111111|||0|0").reminder
    assert (r.line1, r.line2) == ("", "")


def test_sixteen_char_line_allowed():
    r = parse_schedule(f"add|08:00|1111111|{SIXTEEN}|b|0|0".encode()).reminder
    assert r.line1 == SIXTEEN


def test_line_too_long_rejected():
    with pytest.raises(ProtocolError):
        parse_schedule(f"add|08:00|1111111|{SEVENTEEN}|b|0|0".encode())


@pytest.mark.parametrize("payload", [
    b"add|08:00|1111111|a|b|2|0",  # beep out of range
    b"add|08:00|1111111|a|b|0|3",  # hold out of range
    b"add|08:00|1111111|a|b|x|0",  # beep not a number
])
def test_bad_numbers_rejected(payload):
    with pytest.raises(ProtocolError):
        parse_schedule(payload)


def test_cap_is_twenty():
    # Documents the shared constant the server enforces per draft.
    assert MAX_REMINDERS == 20


# --- reminders_due_at ---------------------------------------------------------

MONDAY_8AM = datetime(2026, 11, 30, 8, 0)  # 2026-11-30 is a Monday


def _only(weekday: int) -> str:
    return "".join("1" if i == weekday else "0" for i in range(7))


def test_due_on_matching_weekday_and_time():
    r = Reminder(8 * 60, _only(MONDAY_8AM.weekday()), "MEDS", "am", 1, 0)
    assert reminders_due_at(State(schedule=(r,)), MONDAY_8AM) == [r]


def test_not_due_on_other_weekday():
    # Fires every day except this one.
    days = "".join("0" if i == MONDAY_8AM.weekday() else "1" for i in range(7))
    r = Reminder(8 * 60, days, "MEDS", "am", 1, 0)
    assert reminders_due_at(State(schedule=(r,)), MONDAY_8AM) == []


def test_not_due_a_minute_off():
    r = Reminder(8 * 60, "1111111", "MEDS", "am", 1, 0)
    assert reminders_due_at(State(schedule=(r,)), datetime(2026, 11, 30, 8, 1)) == []


def test_returns_all_due():
    r1 = Reminder(8 * 60, "1111111", "A", "", 0, 0)
    r2 = Reminder(8 * 60, "1111111", "B", "", 0, 0)
    r3 = Reminder(9 * 60, "1111111", "C", "", 0, 0)  # different time, not due
    assert reminders_due_at(State(schedule=(r1, r2, r3)), MONDAY_8AM) == [r1, r2]


def test_empty_schedule_due_is_empty():
    assert reminders_due_at(State(), MONDAY_8AM) == []


# --- State: schedule + clock_synced -------------------------------------------


def test_with_clock_sets_synced():
    assert State().clock_synced is False
    assert State().with_clock(Clock(5, 0), now=0).clock_synced is True


def test_with_schedule_replaces_whole_list():
    r = Reminder(8 * 60, "1111111", "a", "b", 0, 0)
    assert State().with_schedule([r]).schedule == (r,)


def test_schedule_and_synced_round_trip(tmp_path):
    path = tmp_path / "state.json"
    r1 = Reminder(8 * 60, "1111100", "TAKE MEDS", "With breakfast", 1, 0)
    r2 = Reminder(20 * 60, "1111111", "Lock door", "", 0, 2)
    s = State().with_clock(Clock(1_000_000, -240), now=0).with_schedule([r1, r2])
    save_state(s, path)
    loaded = load_state(path)
    assert loaded.clock_synced is True
    assert loaded.schedule == (r1, r2)


def test_old_file_without_new_fields_gets_defaults(tmp_path):
    path = tmp_path / "state.json"
    path.write_text(json.dumps({"clock_skew": 0.0, "offset_minutes": 0}))
    loaded = load_state(path)
    assert loaded.clock_synced is False
    assert loaded.schedule == ()
