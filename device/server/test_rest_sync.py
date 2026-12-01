"""Tests for keep_rest_synced: retry until the sketch answers, then resync.

Pure asyncio with tiny intervals, no Bridge or Bluetooth. Run with `pytest`
in device/server/.
"""

import asyncio

from rest_sync import keep_rest_synced


class FlakySketch:
    """`rest` fails the first `fail_first` calls (sketch not up), then works."""

    def __init__(self, fail_first=0, result=True):
        self.fail_first = fail_first
        self.result = result
        self.calls = []

    async def rest(self, line1, line2):
        self.calls.append((line1, line2))
        if len(self.calls) <= self.fail_first:
            raise RuntimeError("method rest not available")
        return self.result


async def run_for(seconds, sketch, lines, retry=0.01, every=1.0):
    task = asyncio.create_task(keep_rest_synced(sketch.rest, lines, retry=retry, every=every))
    await asyncio.sleep(seconds)
    task.cancel()


def test_retries_until_sketch_answers():
    # Server started before the sketch: the first calls fail, then it lands.
    sketch = FlakySketch(fail_first=3)
    asyncio.run(run_for(0.1, sketch, lambda: ("Atlist", "No task loaded")))
    # 3 failures + 1 success, then it waits `every` (1 s) before the next.
    assert len(sketch.calls) == 4
    assert sketch.calls[-1] == ("Atlist", "No task loaded")


def test_resends_periodically_after_success():
    # Catches a sketch that restarted (App Lab re-flash) after the first rest.
    sketch = FlakySketch()
    asyncio.run(run_for(0.1, sketch, lambda: ("TAKE MEDS", "With breakfast"), every=0.02))
    assert len(sketch.calls) >= 3


def test_uses_latest_lines():
    # A config write between resyncs changes what gets re-sent.
    sketch = FlakySketch()
    current = ["Atlist", "No task loaded"]

    async def body():
        task = asyncio.create_task(
            keep_rest_synced(sketch.rest, lambda: tuple(current), retry=0.01, every=0.02))
        await asyncio.sleep(0.01)
        current[:] = ["TAKE MEDS", "With breakfast"]
        await asyncio.sleep(0.05)
        task.cancel()

    asyncio.run(body())
    assert sketch.calls[0] == ("Atlist", "No task loaded")
    assert sketch.calls[-1] == ("TAKE MEDS", "With breakfast")


def test_false_result_counts_as_failure():
    # A sketch that answers False didn't take it: keep retrying fast.
    sketch = FlakySketch(result=False)
    asyncio.run(run_for(0.1, sketch, lambda: ("a", "b"), retry=0.01, every=10.0))
    assert len(sketch.calls) >= 3


def test_failure_after_success_goes_back_to_fast_retry():
    class DropsOut(FlakySketch):
        async def rest(self, line1, line2):
            self.calls.append((line1, line2))
            if len(self.calls) == 2:
                raise ConnectionError("router restarted")
            return True

    sketch = DropsOut()
    # every=0.03, retry=0.005: ok, (0.03) fail, (0.005) ok, ...
    asyncio.run(run_for(0.05, sketch, lambda: ("a", "b"), retry=0.005, every=0.03))
    assert len(sketch.calls) >= 3
