"""Keep the sketch's resting screen in sync, even across sketch restarts.

The sketch ignores short presses until it gets its first `rest` (Protocol.md,
"Before the first `rest`"), and it forgets the resting text whenever the MCU
restarts. Sending `rest` once at startup isn't enough:

  - At boot the server can start before the sketch is running, so that one
    call fails ("method not available") and is never retried.
  - App Lab can (re)flash the MCU after the server already sent `rest`, which
    resets the sketch to `Atlist Ready` / `No task loaded`.

Either way the button stayed dead until someone restarted the server. So this
loop retries quickly until a `rest` succeeds, then re-sends it every
RESYNC_SECONDS to catch a sketch that restarted. Re-sending the same text is
harmless: `rest` only redraws when the resting screen is already showing, and
keeps the done mark and any message.
"""

import asyncio
import logging
from typing import Awaitable, Callable

logger = logging.getLogger(__name__)

RETRY_SECONDS = 3.0     # until the sketch first answers
RESYNC_SECONDS = 60.0   # afterwards, to catch a sketch restart


async def keep_rest_synced(
    rest: Callable[[str, str], Awaitable[bool]],
    lines: Callable[[], tuple[str, str]],
    retry: float = RETRY_SECONDS,
    every: float = RESYNC_SECONDS,
) -> None:
    """Call `rest(*lines())` forever: every `retry` s until it works, then every `every` s.

    `lines` is read on each try, so a newer `config` is what gets re-sent.
    Runs until cancelled.
    """
    synced = False
    while True:
        try:
            ok = await rest(*lines()) is True
        except Exception as e:  # sketch not up yet, router down, timeout...
            ok = False
            if synced:
                logger.warning(f"Resting screen resync failed: {e!r}")
            else:
                logger.info(f"Sketch not answering rest yet ({e!r}); retrying in {retry:.0f} s")
        if ok and not synced:
            logger.info("Resting screen sent to the sketch")
        synced = ok
        await asyncio.sleep(every if ok else retry)
