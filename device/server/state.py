"""What the BLE server remembers across restarts (step 5).

Pure Python with no Bluetooth, so pytest covers it on any machine.

- Clock: the phone's time is stored as a skew from the system clock. The
  system clock itself is never changed (Protocol.md: Python owns time, and
  other things on the board rely on the system clock).
- Config: the last valid `config` write, so the resting screen comes back
  after a restart.

`State` is frozen. Callers build a new one with `with_clock` / `with_config`,
save it, and only then swap it in, so a failed save changes nothing.
"""

import json
import logging
import os
import tempfile
import time
from dataclasses import asdict, dataclass, replace
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Optional

from protocol import Clock, Config, Reminder

logger = logging.getLogger(__name__)

STATE_FILE = Path(__file__).with_name("state.json")


@dataclass(frozen=True)
class State:
    # Phone time minus system time, in seconds. 0 until the phone syncs.
    clock_skew: float = 0.0
    # Phone's time zone offset from UTC, in minutes, e.g. -240 for EDT.
    offset_minutes: int = 0
    config: Optional[Config] = None
    # System-time epoch (seconds) when the reset cycle last fired clear_done.
    # None until a config (with reset_hours) anchors it, so a reboot doesn't
    # forget where the cycle was (step 8).
    last_reset: Optional[float] = None
    # True once the phone has sent a `clock`. Schedule reminders need local
    # time, so they don't fire until this is set (step 10). A 0.0 clock_skew
    # is a valid synced state, so a separate flag is needed, not skew != 0.
    clock_synced: bool = False
    # The committed schedule (step 10). The in-progress draft is memory-only,
    # in ble_server; only a `commit` lands here and gets persisted.
    schedule: tuple[Reminder, ...] = ()

    def with_clock(self, clock: Clock, now: Optional[float] = None) -> "State":
        """Return a copy synced to a `clock` write received at system time `now`."""
        now = time.time() if now is None else now
        return replace(self, clock_skew=clock.epoch - now,
                       offset_minutes=clock.offset_minutes, clock_synced=True)

    def with_config(self, config: Config) -> "State":
        return replace(self, config=config)

    def with_schedule(self, reminders) -> "State":
        """Return a copy whose committed schedule is `reminders`."""
        return replace(self, schedule=tuple(reminders))

    def with_reset(self, now: Optional[float] = None) -> "State":
        """Anchor the reset cycle at system time `now` (default: real now)."""
        now = time.time() if now is None else now
        return replace(self, last_reset=now)

    def utc_now(self, now: Optional[float] = None) -> datetime:
        """The phone's idea of the current time, in UTC."""
        now = time.time() if now is None else now
        return datetime.fromtimestamp(now + self.clock_skew, tz=timezone.utc)

    def local_now(self, now: Optional[float] = None) -> datetime:
        """'Local now': the phone's time in the phone's time zone."""
        tz = timezone(timedelta(minutes=self.offset_minutes))
        return self.utc_now(now).astimezone(tz)


def _to_json(state: State) -> dict:
    return asdict(state)  # Config becomes a nested dict, or None.


def _from_json(data: dict) -> State:
    if not isinstance(data, dict):
        raise TypeError(f"expected a JSON object, got {type(data).__name__}")
    config = data.get("config")
    last_reset = data.get("last_reset")
    schedule = data.get("schedule") or ()
    return State(
        clock_skew=float(data.get("clock_skew", 0.0)),
        offset_minutes=int(data.get("offset_minutes", 0)),
        config=Config(**config) if config is not None else None,
        last_reset=float(last_reset) if last_reset is not None else None,
        clock_synced=bool(data.get("clock_synced", False)),
        schedule=tuple(Reminder(**r) for r in schedule),
    )


def load_state(path: Path = STATE_FILE) -> State:
    """Load `path`. A missing or unreadable file gives a fresh `State`.

    A bad file is logged, not raised: the device should still start and wait
    for the phone to send config again.
    """
    try:
        with open(path, encoding="utf-8") as f:
            return _from_json(json.load(f))
    except FileNotFoundError:
        return State()
    except (OSError, ValueError, TypeError) as e:
        logger.error(f"Ignoring unreadable {path}: {e!r}")
        return State()


def save_state(state: State, path: Path = STATE_FILE) -> None:
    """Write `state` to `path` atomically.

    The JSON goes to a temporary file in the same folder, which is flushed to
    disk and then renamed over `path`. A rename within one filesystem is
    atomic, so after a power cut `path` holds either the old or the new
    state, never half of one. Raises OSError if the save fails, and leaves
    the old file as it was.
    """
    path = Path(path)
    fd, tmp = tempfile.mkstemp(dir=path.parent, prefix=f".{path.name}.", suffix=".tmp")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            json.dump(_to_json(state), f, indent=2)
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp, path)
    except BaseException:
        try:
            os.unlink(tmp)
        except FileNotFoundError:
            pass
        raise


def reset_is_due(state: State, now: Optional[float] = None) -> bool:
    """True when a reset cycle should fire `clear_done` (step 8).

    Fires every `config.reset_hours` from `last_reset`. Returns False until a
    config is set and the cycle has been anchored with `with_reset`.
    """
    if state.config is None or state.last_reset is None:
        return False
    now = time.time() if now is None else now
    return now >= state.last_reset + state.config.reset_hours * 3600


def reminders_due_at(state: State, local_dt: datetime) -> list[Reminder]:
    """Committed reminders that fire at `local_dt` (step 10).

    A reminder fires when `days` has a `1` for `local_dt`'s weekday (Monday
    first, so datetime.weekday() indexes it directly) and its `time` equals
    `local_dt`'s HH:MM. Pure: ble_server decides *when* to call this and how
    often each minute, so there's no double-fire here.
    """
    weekday = local_dt.weekday()  # Monday = 0 .. Sunday = 6
    minute_of_day = local_dt.hour * 60 + local_dt.minute
    return [
        r for r in state.schedule
        if r.days[weekday] == "1" and r.time_min == minute_of_day
    ]
