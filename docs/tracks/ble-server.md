# Track: BLE server (Python, UNO Q Linux side)

**Owner:** Kevin
**Branch:** `ble-server`
**Code lives in:** `device/server/`, the UNO Q app folder shared with the firmware track (firmware is in `device/sketch/`). Layout agreed with Ethan 2026-11-13; see `docs/tracks/README.md`.
**Builds against:** `docs/Protocol.md`: all of it, because this track sits in the middle
**Tests alone with:** **nRF Connect** (a free phone app that can read and write any BLE characteristic) in place of the C# app, and a `FakeBridge` in place of the sketch

## What this program does

It's the device's Bluetooth side. The UNO Q's Bluetooth is on its Linux side, not the MCU where the sketch runs. So this program:
1. **Advertises** as `Checklist-XXXX`, so phones can find it.
2. **Accepts writes** to `message`, `clock` and `config`, **checks them** against the Protocol.md rules, and passes them to the sketch over Bridge.
3. **Sends notifications** on `press` when the sketch reports a button press.
4. **Runs pairing:** the passkey goes to the LCD.
5. **Owns time:** the clock, reset cycles and, later, the schedule.

## Setup

- **The code runs on the UNO Q**, which is a small Linux computer with BlueZ (Linux's Bluetooth stack). Edit on your own Windows or Linux machine. Run on the board, through App Lab or over SSH.
- `bless` is a Python BLE *server* library built on BlueZ. Install it on the UNO Q in step 0. If it can't do what's needed, `dbus-next` with raw BlueZ D-Bus is the fallback.
- `pytest` for step 2. Those tests are plain Python, so they run on any machine.
- nRF Connect on your phone.
- The UNO Q is shared with the firmware track, so agree on times.

---

## Steps

### [x] 0. Get Python and BLE running on the UNO Q (do this first)
- **Why first:** the whole design assumes the UNO Q's Linux side can run a BLE server. If it can't, the team needs to know this week.
- **Do:**
  - Find out how Python runs on the UNO Q: through App Lab (possibly in a container) or directly over SSH. Check that it can reach BlueZ: `bluetoothctl show`.
  - Run the smallest `bless` example on the board: one service, one readable characteristic.
  - Read the **Arduino UNO Q Bridge docs and examples** for Python: the import, how to call a function the sketch provides, and how to receive a notification from the sketch. Write the exact calls into the progress log, and share them with the firmware track.
  - With the firmware owner, agree the `device/` folder layout App Lab needs for the Python and the sketch. Write it in the README's track table.
- **Checkpoint:** nRF Connect sees the UNO Q advertising and reads a value. If not, write down what blocked it and tell the team.

### [x] 1. Advertise and expose the service
- **Concepts:**
  - GATT: a **service** is a group of **characteristics**, the "mailboxes" from Protocol.md.
  - Each characteristic has properties: read, write, notify.
  - Advertising is how a device announces "I exist" before anyone connects.
- **Build:** `ble_server.py`:
  - Advertise as `Checklist-XXXX` (last 4 hex digits of the Bluetooth address, uppercase).
  - Add the service and the four characteristics with the UUIDs from Protocol.md: `message`, `clock` and `config` as write, and `press` as read + notify, starting at `b"0"`.
  - `print()` every write.
- **Checkpoint:** nRF Connect lists `Checklist-XXXX`, shows the four characteristics, and a write shows up in your terminal.

### [x] 2. Parse and validate payloads (no Bluetooth needed)
- **Concepts:** keep the rules apart from the Bluetooth code so you can test them with pytest on any machine. Raise an exception for bad input, then turn it into a BLE write error.
- **Build:** `protocol.py`:
  - `parse_message(data: bytes) -> Message` (`line1`, `line2`, `beep`, `hold`)
  - `parse_clock(data: bytes) -> Clock` (`epoch`, `offset_minutes`)
  - `parse_config(data: bytes) -> Config` (`name`, `rest1`, `rest2`, `reset_hours`, `high_priority`)
  - `encode_press(count: int) -> bytes`
  - Each parser raises `ProtocolError` for any of these:
    - the wrong field count
    - a text field over 16 characters
    - a non-ASCII character or `|`
    - a number out of range

    Use dataclasses for the results.
- **Build:** `test_protocol.py`: the Protocol.md examples, plus one test per rejection rule.
- **Checkpoint:** `pytest` passes. A bad write from nRF Connect is rejected (nRF Connect shows an error), and a good one prints the parsed object.

### [x] 3. The Bridge interface and a fake
- **Concepts:** program against an interface, so you can swap the real thing for a fake and test without the sketch.
- **Build:** `bridge.py`:
  - A class with the Protocol.md Bridge calls: `show(line1, line2, beep, hold)`, `rest(line1, line2)`, `pair_show(passkey)`, `pair_end()`, `clear_done()`, plus a way to register handlers for `pressed(count)` and `pair_hold()`.
  - `FakeBridge`: prints each call. Typing `p` + Enter pretends to be a button press, and `h` a 3-second hold.
- **Checkpoint:** writing a message in nRF Connect prints `show('Drink water', 'Glass by sink', 1, 0)`.

### [x] 4. Press notifications
- **Concepts:** notify: the server pushes a new value to subscribed phones, so they don't have to keep asking.
- **Build:** when the Bridge reports `pressed(count)`, set `press` to `encode_press(count)` and notify.
- **Checkpoint:** in nRF Connect, subscribe to `press`, type `p`, and see `1`, `2`, `3`…

### [x] 5. Clock and config
- **Build:**
  - `clock` writes set an offset between the phone's time and the system time, used for "local now". Don't change the system clock.
  - `config` writes call `bridge.rest(rest1, rest2)` and save the config to `state.json`. Write a temporary file, then rename it over the old one, so a power cut can't leave a half-written file.
  - Load `state.json` at startup and send the resting screen.
- **Checkpoint:** restart the server and the resting screen comes back from `state.json`.

### [x] 6. Real Bridge (M1, with the firmware track)
- **Build:** `RealBridge`, using the Bridge calls you found in step 0. Choose `FakeBridge` or `RealBridge` with a command-line flag.
- **Checkpoint (M1):** writing `Drink water|Glass by sink|1|0` from nRF Connect shows it on the LCD with a beep. Pressing the real button sends a `press` notification.

### [ ] 7. Passkey pairing
- **Concepts:** BLE pairing and encryption. A BlueZ **agent** is the D-Bus object BlueZ asks for passkeys. With a "display only" agent, BlueZ generates the passkey and tells your code.
- **Build:**
  - Make the characteristics require an encrypted connection (Protocol.md Pairing rules).
  - On `pair_hold()`, become pairable for 2 minutes.
  - When BlueZ hands the agent a passkey, call `bridge.pair_show(passkey)`.
  - When pairing succeeds or the 2 minutes run out, call `bridge.pair_end()`.
  - `bless` may not do agents. If so, use `dbus-next` for the agent alone.
- **Checkpoint:** the phone shows its pairing dialog. The passkey from the LCD works and a wrong one fails. An unpaired phone can't write `message`.

### [ ] 8. Reset cycles
- **Build:** every `reset_hours` from the last reset, call `bridge.clear_done()`. Save the last reset time in `state.json` so a reboot doesn't lose it.
- **Checkpoint:** with `reset_hours` set to 1, `clear_done()` fires on time, and again after a restart.

### [ ] 9. Run on boot
- **Build:** start the server on power-up and restart it if it crashes, using App Lab's own mechanism or a systemd service.
  - **Chosen: a systemd *system* service**, not an App Lab app. The server runs on the host venv (`~/atlist-venv`) because `bless`/`dbus-next` aren't in App Lab's container Python, and it needs BlueZ + the world-writable `arduino-router.sock` on the host. A system service also satisfies "without anyone logging in" (a `--user` service would need lingering).
  - Files: `device/server/atlist-ble-server.service` (unit template, `@USER@`/`@WORKDIR@`/`@PYTHON@` placeholders) and `device/server/install-service.sh` (fills them from the current checkout + venv, installs to `/etc/systemd/system`, `enable --now`). Ordered `After=bluetooth.service arduino-router.service`; `Restart=always`, `RestartSec=3`.
  - Run on the board: `sudo ./install-service.sh` (needs a real terminal for `sudo`). Logs: `journalctl -u atlist-ble-server -f`.
- **Checkpoint:** unplug the UNO Q and plug it back in. It advertises without anyone logging in.

### [ ] 10. Schedule
- **Unblocked 2026-12-01:** the team agreed the Schedule contract; it's now the `schedule` characteristic in `docs/Protocol.md` (see `docs/proposals/schedule-protocol.md` for the rationale).
- **Build:** parse `clear` / `add` / `commit`, stage the draft in memory and swap it in atomically on `commit`, persist the committed schedule in `state.json`, and fire each reminder on local time via `bridge.show(...)`. Cap 20 reminders; no catch-up for a time that passed while off; don't fire until a `clock` has arrived.
- **Checkpoint:** from nRF Connect, write `clear`, an `add|HH:MM|…` for a minute a minute or two ahead, then `commit`. Send a `clock`. At that local minute the LCD shows the reminder (with a beep if set). Restart the server and confirm the schedule reloads from `state.json`.

---

## Progress log

Newest entry first. At the end of each session, write what you finished, what's half-done, and the next action.

- **2026-11-30 (Andrew + Claude, later): resting screen re-sent until the sketch answers.**
  - Seen after setting up run-on-boot: the LCD stayed on `Atlist Ready` / `No task loaded` and the button did nothing. The server sent `rest` once at startup; if the sketch wasn't running yet (or App Lab re-flashed it afterwards), that call failed and was never retried.
  - New `rest_sync.py`: `keep_rest_synced()` retries `rest` every 3 s until it succeeds, then re-sends it every 60 s to catch a sketch restart. It reads the current config each time. `ble_server.main` runs it as a task instead of the one-shot `_run(bridge.rest(...))`. Config writes still send `rest` right away.
  - New `test_rest_sync.py` (5 tests). All 134 server tests pass. **Not run on the board yet.**
  - Still unexplained: the 3 s hold did nothing either. That points at the server not running or not connected to arduino-router at the time; check `journalctl -u atlist-ble-server`.
  - **Next:** pull onto the board, `sudo systemctl restart atlist-ble-server`, power-cycle, and check the LCD shows the resting screen within a few seconds of the sketch starting, and that a hold logs `Pair mode: pairable`.

- **2026-11-30 (Andrew + Claude): fix for the LCD staying on PAIR MODE after pairing.**
  - Seen on Andrew's Pixel 10: pairing worked and writes were accepted, but the LCD kept showing `PAIR MODE` and the passkey until the sketch restarted (the sketch holds messages until `pair_end`). `pairing.py` only called `pair_end` when `Paired` went true *during* the 2-minute window, so a phone the board already knew (`Paired` doesn't change) or a pairing after the window timed out never cleared the LCD.
  - Fix in `pairing.py`: pair mode also ends on `Bonded` going true, and on the first accepted write after a passkey was shown (`PairMode.on_write()`, called from `ble_server.on_write`). A passkey shown outside the window starts its own 60 s timer that calls `pair_end`. `_exit` now runs if either pairable or the passkey screen is still on, and only touches the adapter if it was pairable.
  - New `test_pairing.py` (9 tests, fake adapter + bridge; 6 fail on the old code). All 129 server tests pass. **Not run on the board yet.**
  - **Next (Kevin):** review, pull onto the board, restart the service, and pair a phone, both a new one and one the board already knows. Check that the LCD leaves PAIR MODE right after pairing. Known edge: an already-paired phone writing while a *second* phone has a passkey up would end pair mode early (fine with one caregiver).

- **2026-12-01 (later): Step 10 (schedule) agreed + coded + unit-tested; NOT checkpointed on hardware.**
  - **Agreed:** all three owners signed off the schedule contract (Andrew's draft + the server-track `commit` refinement). Moved it from Protocol.md's "Future contract changes" into a real **`schedule` characteristic** (`…0005`), and marked `docs/proposals/schedule-protocol.md` AGREED (kept as the rationale/decision record).
  - **What:** `schedule` is write-only + encrypted like the other three. `protocol.py` gains `Reminder`, `ScheduleOp` and `parse_schedule` (verb `clear`/`add`/`commit`; validates `HH:MM`, 7-char Mon-first `days`, text/number rules). `state.py` gains `State.schedule` (committed reminders, persisted in `state.json`), a `clock_synced` flag (reminders need local time), `with_schedule`, and the pure `reminders_due_at(state, local_dt)`. `ble_server.py` holds the **draft** in memory (`_draft`): `clear` opens it, `add` appends (rejects >20 or no open draft), `commit` swaps it into the live schedule atomically — so a dropped sync never leaves a partial schedule live. A per-second `_maybe_fire_schedule()` fires due reminders via `bridge.show(...)`, baselines the current minute on start/first clock (no catch-up), and does nothing until a `clock` arrives.
  - **Tests:** new `test_schedule.py` (parse verbs/validation, `reminders_due_at`, schedule + `clock_synced` persistence incl. old-file defaults). **120 pass** from `device/server/`. The draft state machine + firing baseline live in `ble_server.py` (needs bless), so they're checked on hardware, not unit-tested.
  - **NOT done:** the on-device checkpoint (write `clear`/`add`/`commit`, send `clock`, see the reminder fire on the LCD at its minute, and survive a restart). **Step 10 checkbox left unticked** until that passes.
  - **App side:** the agreed change is that the app now ends each sync with `commit` (one line); confirm the `app` branch does that.
  - **Next:** run the step 10 checkpoint on the board (alongside the still-pending step 7/8/9 checkpoints). Then the only Protocol item left open is the **Status** future change.

- **2026-12-01: Step 9 (run on boot) coded as a systemd service; NOT installed/checkpointed.**
  - **What:** `device/server/atlist-ble-server.service` (a system unit template) + `device/server/install-service.sh`. The script reads the checkout's owner and `~/atlist-venv` (override `ATLIST_VENV`), substitutes the `@USER@`/`@WORKDIR@`/`@PYTHON@` placeholders, installs to `/etc/systemd/system/`, `daemon-reload`, `enable --now`. Unit: `Type=simple`, runs as the checkout owner (not root, so BlueZ/Bridge see the same user + `netdev` group as a hand-run), `ExecStart=<venv>/python ble_server.py --bridge real`, `After=bluetooth.service arduino-router.service`, `Wants=bluetooth.service`, `Restart=always`/`RestartSec=3`, `WantedBy=multi-user.target`.
  - **Why systemd, not App Lab:** the server runs on the *host* venv — `bless`/`dbus-next` aren't in App Lab's container Python — and needs host BlueZ + `arduino-router.sock`. A *system* service also covers "without anyone logging in" (a `--user` service would need `enable-linger`).
  - **Verified:** the filled-in unit passes `systemd-analyze verify` (no errors). Confirmed on this board that `arduino-router.service` + `bluetooth.service` exist and are active, the router socket is live, and the venv imports `bless`/`dbus-next`/`msgpack`.
  - **NOT done:** not installed/enabled here — `install-service.sh` needs `sudo` (can't go through Claude Code's `!` mode). The **checkpoint** (power-cycle → advertises with no login) needs the board in a real terminal. **Step 9 checkbox left unticked** until that passes. Committed and pushed to `origin/ble-server` 2026-12-01.
  - **Next:** on the board, `sudo device/server/install-service.sh`, then power-cycle for the step 9 checkpoint. Still outstanding from before: the step 7 **and** step 8 on-board checkpoints, and the push/PR decision for step 8 vs M1 PR #10.

- **2026-11-30 (later still): Step 8 (reset cycles) coded + unit-tested; pushed to `origin/ble-server` 2026-12-01.**
  - **What:** every `config.reset_hours` from the last reset, the server fires `bridge.clear_done()` and re-anchors. `State` gains a persisted `last_reset` (system-time epoch) so a reboot resumes the cycle instead of repeating or losing it. New pure helper `reset_is_due(state, now)` and `State.with_reset(now)` in `state.py`; `ble_server.py` anchors on the first `config` write (and on startup for a `state.json` written before step 8), and calls `_maybe_reset()` once a second from the main loop. The anchor is saved **before** `clear_done` runs; if the save fails it skips that tick and retries.
  - **Tests:** `test_state.py` +6 (due only at/after the hour, no-config/no-anchor guards, `last_reset` round-trips, and a restart-resume case that mirrors the checkpoint). **81 pass** from `device/server/`.
  - **NOT done:** the on-device checkpoint ("`reset_hours`=1 → `clear_done` fires on time, and again after a restart") — the logic is unit-verified with an injected clock, but it hasn't run end-to-end through the loop + real Bridge on the board. **Step 8 checkbox left unticked** until that passes (or an integration test with `FakeBridge` drives it).
  - **Scope note:** this is **post-M1** work. Pushed to `origin/ble-server` on 2026-12-01 (owner's call), so it now lands in the open **M1 PR #10**.
  - **Done-state persistence** (the bigger reboot-safety item from the M1 entry) is still separate: needs the **app owner** + two new Bridge calls (`done_changed`/`set_done`). Not part of this step-8 code.
  - **Next:** run the step 7 **and** step 8 checkpoints on the board, decide where step 8 lands relative to PR #10, then step 9 (run on boot).

- **2026-11-30 (later): Merged `main`, moved to `device/server/`, step 7 code written (not yet tested on hardware).**
  - **Merged `origin/main` into `ble-server`** (merge commit `591d5da`). Clean, **zero conflicts** — `ble-server` had only ever edited its own track doc, so the predicted Protocol.md/README.md conflicts never happened. The branch now carries the firmware code and **both** Protocol.md changes (the **Done state** and **Before the first `rest`** bullets). The old `device/Atlist.ino` is gone (deleted on main); `device/` now has firmware's `sketch/`, `ping/`, `lcd_test/` next to our `server/`.
  - **Moved the server into `device/server/`** (commit `40f8487`, `git mv` so history is kept): `ble_server.py`, `bridge.py`, `protocol.py`, `state.py`, `ble_smoke.py`, the three `test_*.py`, `requirements.txt`, plus `pairing.py` and the runtime `state.json`. Flat sibling imports and `state.py`'s `Path(__file__).with_name("state.json")` still resolve because everything moved together — **run and test from `device/server/`**. `.gitignore` now ignores `device/server/state.json` (+ its `.tmp`). README already showed `device/server/` from main; updated this doc's "Code lives in" line to match.
  - **Default `rest` on unconfigured startup** (`device/server/ble_server.py`, `main()` else branch): sends `rest("Atlist", "No task loaded")` so the button isn't dead before the app writes config — this is Protocol.md's new "Before the first `rest`" rule. (Wording is "No task loaded", the team's final choice, not the "Not set up" from the earlier log.)
  - **Step 7 passkey pairing — code committed, NOT checkpoint-verified.** `device/server/pairing.py`: a `dbus-next` BlueZ **DisplayOnly** `Agent` (BlueZ generates the 6-digit passkey → `bridge.pair_show`) and a `PairMode` that goes pairable+discoverable for 2 min on `pair_hold`, watches `Device1.Paired`, and calls `pair_end` on pair/timeout/cancel. `ble_server.py` now requires an encrypted link on all four characteristics (`read/write_encryption_required`) and wires `PairMode` in behind a try/except. No unit tests — it's all BlueZ/D-Bus + hardware. **Step 7 checkbox stays unticked until the board checkpoint passes.**
  - **Tests:** `pytest` from `device/server/` — **75 pass**. **Not pushed, no PR yet.** Branch is `ahead 34` of `origin/ble-server` (merge pulled main's history in).
  - **Half-done / next (in order):**
    1. **Run the step 7 checkpoint on the board** (needs UNO Q + nRF Connect in a **real terminal** — pairing/`sudo` can't go through Claude Code's `!` mode): phone shows its pairing dialog, the LCD passkey works, a **wrong** passkey fails, and an **unpaired** phone can't write `message`. Gotchas: clear the **stale bond** first (`bluetoothctl remove <phone>` on the board **and** Forget This Device on the phone) or the encrypted GATT won't line up; and make sure **no `bluetoothctl` session is open**, or it holds the default agent and grabs the passkey prompt instead of ours. Tick step 7 only once this passes.
    2. **Push `ble-server` and open the M1 PR into `main`** (layout + both Protocol changes are now settled/merged).
    3. Post-M1, **step 8** picks up the **done-state reboot persistence** issue from the 11-30 M1 entry — still needs the **app owner** and two new Bridge calls (`done_changed`/`set_done`); overlaps the future "Status" contract.

- **2026-11-30: Step 6 DONE — M1 checkpoint passed on the board.** Full Protocol loop verified across both tracks on real hardware, against `ble_server.py --bridge real`.
  - **Setup:** flashed the current firmware sketch (`origin/firmware` `f9990a9`, step 7) into App Lab app `test1` — `cp device/sketch/sketch.{ino,yaml}` into `~/ArduinoApps/test1/sketch/`, then `arduino-app-cli app restart ~/ArduinoApps/test1`. nRF Connect on an iPhone, device `Checklist-F279`.
  - **Gotcha that gates M1:** before the sketch was flashed, the router socket existed (another app) but the server's startup `rest` returned `BridgeError('rest: method rest not available (code 2)')`. The `pressed`/`pair_hold` **registrations succeeding does not prove the sketch is providing** — only a `rest`/`show` without a code-2 does. After flashing, startup `rest('TAKE MEDS', 'Due 8:00 AM')` from `state.json` was accepted (error gone).
  - **Checkpoint passed:**
    - Write `Drink water|Glass by sink|1|0` to `message` (UUID `...0001`) → parsed `Message(line1='Drink water', line2='Glass by sink', beep=1, hold=0)`, `show(...)` accepted (no Bridge error), LCD showed it with a beep. `hold 0` worked: the next press dismissed it back to the resting screen.
    - Pressed the real button → `pressed` notifications `1`→`5`, and `press` (UUID `...0002`) climbed on the phone.
  - **Ticked this session by decision, not literal checkpoint:** step 0 (still open: the `device/` layout agreement with Ethan) and step 2 (still open: the ATT-0x80 `btmon` confirmation). Both are notes, not blockers.
  - **Still open / needs the team:**
    - **`device/` layout** still unagreed — firmware lives in `device/sketch/`, server in `device/` directly. Settle with Ethan **before the M1 PR into `main`**.
    - **Two Protocol.md changes from Ethan (2026-11-30), both need all three owners:**
      1. *"Before the first `rest`"*: the sketch ignores presses until the first `rest`, so Python must **always** send `rest` on startup. Our `main()` `else` branch currently sends nothing on an unconfigured device → dead button. **Decision (Kevin): accept** — `else` sends a default `rest("Atlist", "Not set up")`. **Not yet coded** (2 lines); do it once the team OKs the doc wording.
      2. *"Done state" reboot persistence*: `done` lives only in MCU memory, so a reboot can re-show a completed task (double-dose risk). Persisting on the Python side is the right split but needs **two new Bridge calls** — a sketch→Python `done_changed(is_done)` notification and a sketch-provided `set_done()` to re-assert on boot — and overlaps the planned **"Status"** future contract, so pull in the **app owner**. Post-M1, belongs with step 8.
  - **Next:** (a) get the team's OK on the two Protocol changes + the layout, then open the **M1 PR into `main`**; (b) code item-1's default `rest`; (c) start **step 7 (passkey pairing)**: BlueZ `DisplayOnly` agent (likely via `dbus-next`), require encryption on the four characteristics, go pairable for 2 min on `pair_hold`. The Bridge side (`pair_show`/`pair_end`/`on_pair_hold`) is already built.

- **2026-11-20 (night): Step 6 code done, checkpoint waits on the sketch.** `RealBridge` is in `device/bridge.py`. Choose a bridge with `ble_server.py --bridge fake|real`. `fake` is the default.
  - **How it works:** an asyncio client for arduino-router's Unix socket (`$APP_SOCKET` or `/var/run/arduino-router.sock`), so it needs no thread.
    - It speaks the same MessagePack-RPC as App Lab's `arduino.app_utils.Bridge` 0.10.1, which was read from the `python-apps-base:0.10.1` image on the board:
      - request `[0, id, method, args]`
      - response `[1, id, error, result]`, where `error` is `[code, msg]`
      - notification `[2, method, args]`
    - On every connect it calls `$/register` for `pressed` and `pair_hold`. Code `0x05` (route already exists) counts as OK.
    - It reconnects every 3 s. A call waits for the connection and then the reply within 10 s, and raises `TimeoutError`, `BridgeError` or `ConnectionError`.
    - If the sketch uses `Bridge.call("pressed", n)` instead of `notify`, it's handled the same way and answered `True`.
  - **Tests:** `device/test_bridge.py` runs a fake router on a temporary socket: 12 tests, **75 pass** in all. `device/requirements.txt` pins bless, dbus-next, msgpack and pytest.
  - **Against the real router:** it connected and both registrations succeeded. `show` returned `method show not available (code 2)`, because the sketch doesn't provide it yet. Note that the router's own "not found" code is **2**, not App Lab's `0xFE`.
  - **Firmware status (`origin/firmware`, `device/sketch/sketch.ino`):** it calls `Bridge.begin()` but has **no `Bridge.provide` and no `Bridge.notify("pressed", ...)` yet**. The press count and `onPress()` already exist.
  - **Next:**
    - Ethan adds `Bridge.provide_safe("show" | "rest" | "pair_show" | "pair_end" | "clear_done", ...)`, each returning `bool`, and `Bridge.notify("pressed", pressCount)` in `onPress()`.
    - Then run `ble_server.py --bridge real` for the M1 checkpoint: a write shows on the LCD with a beep, and the button sends a `press` notification. Tick step 6 only then.
    - The `device/` layout still needs agreeing. Firmware already uses `device/sketch/`, while the server is in `device/` directly.

- **2026-11-20 (evening): Step 5 done.** The new `device/state.py` holds a frozen `State`: the clock skew, the phone's UTC offset and the last `Config`. `ble_server.py` saves `clock` and `config` writes into it, and loads it at startup. `device/test_state.py` adds 14 tests, so **63 pass** in all.
  - **Checkpoint passed:**
    - From nRF Connect, a `config` write printed `rest('TAKE MEDS', 'Due 8;00 AM')`. A `clock` write of `1795700000|-300` logged `Local now: 2026-11-26 08:33:20 -0500`.
    - After a restart, the server logged `Loaded state.json: Config(...)` and sent `rest(...)` again before it started advertising.
  - **Clock:** the server stores `clock_skew = phone epoch - time.time()` and the offset. The system clock is never changed. `state.local_now()` gives the phone's local time, which step 8 and the schedule will need.
  - **Saving:** `save_state()` writes a temporary file in `device/`, then `fsync`s it and `os.replace`s it over `state.json`. A test checks that a failed save leaves the old file as it was. `on_write` saves **before** swapping in the new state, through `_commit()`. If the save fails, it raises `org.bluez.Error.Failed`, so the phone's write fails and nothing changes.
  - **Loading:** a missing, corrupt or wrong-shaped `state.json` is logged and replaced with an empty `State`, so the server still starts. `device/state.json` is gitignored.
  - **Still open from step 2:** the ATT 0x80 check with `sudo btmon`.
  - **Next:** step 6, `RealBridge` (M1, with Ethan). It talks MessagePack-RPC to `/var/run/arduino-router.sock`, or uses `arduino_app_bricks` if it installs into `~/atlist-venv`. It needs the sketch to provide `show` / `rest` / `pair_show` / `pair_end` / `clear_done` and to notify `pressed` / `pair_hold`. Add a command-line flag to choose `FakeBridge` or `RealBridge`.

- **2026-11-20 (later): Step 4 done.** `notify_press(server, count)` in `ble_server.py` is registered with `bridge.on_pressed(...)` after `server.start()`.
  - **Checkpoint passed:** subscribed to `press` in nRF Connect (iPhone), sent `p` three times, and the phone showed `1`, `2`, `3` without tapping read.
  - **bless 0.3.0 notify, checked against the installed source:** set `server.get_characteristic(PRESS_UUID).value` first, then call `server.update_value(SERVICE_UUID, PRESS_UUID)`. It returns `False` only if the service isn't found. It pushes the stored value, so setting the value alone doesn't notify.
  - **nRF Connect on iOS:** the subscribe button is the **down arrow with a line under it**. The plain down arrow is a single read. Subscribing only gives a short vibration, and bless logs nothing for it.
  - **Testing presses without a terminal:** the server can read stdin from a named pipe (`mkfifo keys; python -u ble_server.py < keys`, with a `sleep infinity > keys` holding it open), then `echo p > keys` sends a press.
  - **Still open from step 2:** the ATT 0x80 check with `sudo btmon`.
  - **Next:** step 5, clock and config. `clock` writes store an offset (phone time minus system time) and never change the system clock. `config` writes call `bridge.rest(rest1, rest2)` and save `state.json` atomically (write a temp file, then `os.replace`). On startup, load `state.json` and send the resting screen. Keep the state logic in its own module so pytest can cover it without Bluetooth.

- **2026-11-20: Step 3 done.** `device/bridge.py` holds the `Bridge` interface and `FakeBridge`. `ble_server.py` now calls `bridge.show(...)` after every valid `message` write.
  - **Checkpoint passed:** writing `Drink water|Glass by sink|1|0` from nRF Connect (iPhone) printed `show('Drink water', 'Glass by sink', 1, 0)`.
  - **Design:**
    - The five Python -> sketch calls are `async`, so `RealBridge` can wrap the blocking `Bridge.call` in `asyncio.to_thread` in step 6 without the server changing.
    - Handlers are registered with `on_pressed(handler)` / `on_pair_hold(handler)`, and the bridge always calls them **on the asyncio loop's thread**. `FakeBridge` reads stdin on a background thread and hands each line over with `loop.call_soon_threadsafe`. `RealBridge` must do the same, because its events arrive on `Bridge.read_loop`'s thread.
    - bless calls `on_write` synchronously, so it starts the bridge call as a task through `_run()`. That keeps a reference in `_tasks` and logs an exception or a non-`True` result. The BLE write succeeds once the payload is valid and doesn't wait for the sketch.
  - **FakeBridge keys:** `p` + Enter is a press, which prints `pressed(N)` and calls the handler. `h` + Enter is a 3-second hold. Nothing listens for presses yet.
  - **Still open from step 2:** confirming the phone gets ATT error 0x80 for a rejected write. Use `sudo btmon` in a real terminal.
  - **Next:** step 4. In `main()`, register `bridge.on_pressed(...)` to set `press` to `encode_press(count)` and notify subscribers. Check bless 0.3.0's notify call (likely `server.update_value(SERVICE_UUID, PRESS_UUID)`) against the installed source before using it.

- **2026-11-17: Step 2 almost done.** `device/protocol.py` + `device/test_protocol.py` are committed, and **49 tests pass**. `on_write` in `ble_server.py` now parses every write before storing it.
  - **On the board with nRF Connect (iPhone):**
    - `Drink water|Glass by sink|1|0` printed `Message(line1='Drink water', line2='Glass by sink', beep=1, hold=0)`.
    - `a|b|9|0` was rejected (`beep out of range: 9`), and nothing was stored.
  - **How a rejection reaches BlueZ:** a plain exception from `on_write` doesn't work. bless doesn't catch it, so dbus-next replies to BlueZ with a generic `org.freedesktop.DBus.Python...` error name, and BlueZ seems to report that to the phone as a *successful* write. So `on_write` raises `dbus_next.errors.DBusError("org.bluez.Error.Failed", reason)`. A debug run confirmed that BlueZ receives that error reply for a write it expects a reply to (`no_reply_expected=False`).
  - **Not verified:** that the phone actually gets an ATT error. It should be 0x80. nRF Connect on iOS showed no alert, and its write result wasn't found in its logs. Check with `sudo btmon` in a terminal on the board (not Claude Code's `!` mode), or from the C# app later. Only tick step 2 once that's confirmed.
  - **Harmless noise:** each rejection also logs "got unexpected error processing a message" with a traceback. That's dbus-next 0.2.3 re-raising the exception after it has sent the error reply.
  - **Gotchas found:**
    - **Stale bond.** The iPhone was bonded to the board from an earlier session and cached an old GATT table, so its writes never reached `on_write`. Fix: `bluetoothctl remove <phone address>` on the board, plus **Forget This Device** on the iPhone.
    - **iOS pairing popup.** When the iPhone connects, BlueZ reads the iPhone's protected services (Battery, Current Time), so iOS asks to pair. Tap **Pair**: Cancel drops the connection.
    - **nRF Connect on iOS:** set the format to UTF8. Its write type is chosen automatically.
  - **Next:** confirm the ATT error with btmon (optional), tick step 2, then start step 3 (`bridge.py` with `FakeBridge`).

- **2026-11-13 (later): Step 1 done.** `device/ble_server.py` advertises as `Checklist-F279` with the service and all four characteristics.
  - **Checkpoint passed:** from nRF Connect, a read of `press` returned `0`, and writing `Drink water|Glass by sink|1|0` to `message` printed in the terminal.
  - **How the name works:** it comes from `bluetoothctl show` (the `Controller` line). bless sets the adapter alias to it.
  - **bless 0.3.0 signatures, checked against the installed source:** `write_request_func(characteristic, value)` and `read_request_func(characteristic)`, with no kwargs.
  - **Gotcha:** Bluetooth was soft-blocked (rfkill) after the smoke test, so `bluetoothctl power on` failed and advertising was rejected.
    - Check with `cat /sys/class/rfkill/rfkill0/soft`; `1` means blocked.
    - The `arduino` user is in `netdev`, so it can unblock through `/dev/rfkill` without sudo. Or turn Bluetooth on from the blueman tray icon, which also remembers it.
    - `sudo` doesn't work in Claude Code's `!` mode, because it can't prompt for a password.
  - **Still open from step 0:** the `device/` layout with Ethan, and sharing the Bridge notes.
  - **Next:** step 2, `device/protocol.py` + `device/test_protocol.py`: parsers, `ProtocolError` and pytest. No Bluetooth needed.

- **2026-11-13: Bridge Python API checked (step 0, third bullet).**
  - **Source:** the `arduino_app_bricks` **0.10.1** package inside App Lab's Python image, `ghcr.io/arduino/app-bricks/python-apps-base:0.10.1`, which is already on the board. The file is `/usr/local/lib/python3.13/site-packages/arduino/app_utils/bridge.py`, plus its `examples/1_bridge_call_notify.py` and `2_bridge_provide.py`. Re-check if App Lab updates the package.
  - **Import:** `from arduino.app_utils import App, Bridge`. The examples use `from arduino.app_utils import *`, which also gives the `call`, `notify` and `provide` decorators.
  - **Call a function the sketch provides:** `Bridge.call("show", line1, line2, beep, hold, timeout=10)`.
    - Returns the sketch's return value.
    - Raises `ValueError` if the sketch has no such function or returns an error, `TimeoutError` after `timeout` seconds (default 10), and `RuntimeError` if the send fails.
    - It **blocks** the calling thread. In bless's asyncio code, use `await asyncio.to_thread(Bridge.call, "show", ...)`.
  - **Fire-and-forget to the sketch:** `Bridge.notify("name", *args)`. We don't need it, since every Protocol.md call returns `bool`.
  - **Receive a notification from the sketch:** `Bridge.provide("pressed", on_pressed)`, with `def on_pressed(count): ...`.
    - The same `provide` handles both: the sketch's notifications (`pressed`, `pair_hold`) and its calls that expect a reply. For a notification, the return value is ignored.
    - Register before the sketch sends anything. `provide` registers the name with the router, using `$/register`.
    - Handlers run on the **`Bridge.read_loop` thread, not the asyncio loop**. To touch bless from one, use `loop.call_soon_threadsafe(...)`. A handler that raises is only logged.
    - Arguments are positional only: msgpack arrays, so ints stay ints.
  - **Decorator style (equivalent):** `@call("show")`, `@notify("x")` and `@provide("pressed")` on a function. `@call` and `@notify` functions have a body of `...`.
  - **Keep-alive:** `App.run(user_loop=None)` blocks until Ctrl+C or SIGTERM. We'll run our own `asyncio.run(main())` instead. Bridge needs no start call: it connects on first use.
  - **Transport:** MessagePack-RPC over the Unix socket `/var/run/arduino-router.sock`. That socket exists on the host and is world-writable, so code outside the container can reach it too. Override it with the env var `APP_SOCKET` (`unix:///path` or `tcp://host:port`). If the router isn't up, the first Bridge use blocks and retries every 3 seconds.
  - **Found along the way:**
    - `bless` is **not** installed in the App Lab Python image.
    - `arduino.app_utils` is **not** installed on the host Python.
    - So whichever place runs `ble_server.py` needs one of them added. Decide this together with the "how Python runs" bullet.
  - **Not checked:** the sketch side (C++ `Bridge.provide` / `Bridge.notify` names and includes). That belongs to the firmware track.
  - **BLE confirmed:** `device/ble_smoke.py` runs on the **host** Python, with `bless` 0.3.0 pip-installed and not in App Lab's container.
    - nRF Connect saw the device and read `0` from `press`. **Step 0 checkpoint passes.**
    - The controller is `14:B5:CD:F0:F2:79`, so step 1's name is **`Checklist-F279`**. The adapter alias is currently `AtlistGoon`.
    - If `server.start()` fails, check `bluetoothctl show` for `Powered: no` and run `bluetoothctl power on`.
  - **Half-done in step 0:**
    - The `device/` layout agreed with Ethan. Running on the host means App Lab only needs to run the sketch.
    - Sharing these Bridge notes with Ethan.
    - Installing `arduino.app_utils` on the host so the BLE server can use Bridge. How to install it there isn't checked yet. The package is `arduino_app_bricks` 0.10.1.
  - **Next:** share the Bridge notes with Ethan and agree the layout, then tick step 0 and start step 1 (`ble_server.py`).

- **2026-10-30:** Track reset. The code now runs on the UNO Q, so no laptop setup is needed. **Next:** step 0 on the UNO Q.
