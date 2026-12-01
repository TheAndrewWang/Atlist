# Proposal: schedule characteristic

**Status:** proposed by the app track (Andrew), 2026-11-30; refined by the BLE-server
track (Kevin), 2026-12-01. **Not agreed yet.** All three owners (app, BLE server,
firmware) must agree before this moves into `docs/Protocol.md`. Until then the app's
Schedule screen is built against this draft, and the app copes with devices that don't
have the characteristic yet.

## Why

Design.pdf's Schedule screen says the schedule is "Saved on each device". The app is
only connected while it's open, so it can't fire reminders itself. Protocol.md already
gives "time, schedule and reset cycles" to Python, which has the real clock and storage.

## What changed from the first draft (server-track review)

- **Atomic replace via `commit`.** The first draft wrote `clear`, then one `add` per
  reminder, applied immediately. If the phone drops mid-sync the device is left with a
  *partial* schedule and could fire the wrong reminders until the app re-syncs. This
  draft stages the writes and swaps them in only on a final `commit`, so the live
  schedule changes as a whole and a dropped connection leaves the old one intact.
- Pinned down firing semantics, the clock dependency, persistence, and the exact
  validation rules (what makes a write fail).
- Resolved the open questions (20-reminder cap kept; per-reminder "done" deferred to the
  future **Status** contract).

## Characteristic

| Name     | UUID                                 | Direction      | Payload                          |
|----------|--------------------------------------|----------------|----------------------------------|
| schedule | 101ef69f-fe23-4d35-8a19-caa905720005 | phone → device | `clear`, `add\|…`, or `commit`   |

Requires an encrypted (paired) connection, like the other four characteristics.

## Replacing a schedule

The app always replaces a device's whole schedule; reminders are never edited in place.
To sync, the app writes, in order:

1. `clear` — start a new draft (empties the staging list; the live schedule keeps running).
2. one `add|…` per reminder (up to 20).
3. `commit` — atomically replace the live schedule with the draft, and save it.

The device holds the draft in memory between `clear` and `commit`. If `commit` never
arrives (the phone drops), the draft is discarded on disconnect and the old schedule
stays live. `clear` then `commit` with no `add`s is valid and means "no reminders".

### clear

Starts a new, empty draft. Payload is the literal word `clear`.

### add

Appends one reminder to the draft.

| Field   | Meaning                       | Values |
|---------|-------------------------------|--------|
| `time`  | Local time it fires, 24-hour  | `HH:MM`, `00:00`–`23:59` |
| `days`  | Days it fires, Monday first   | exactly 7 chars of `0`/`1` (`1111111` = every day, `1111100` = weekdays) |
| `line1` | Top LCD row                   | 0–16 characters (same rules as `message`) |
| `line2` | Bottom LCD row                | 0–16 characters |
| `beep`  | Beep when it fires            | `0` or `1` |
| `hold`  | Keep on screen                | `0`, `1`, `2`, same as `message` |

Example: `add|08:00|1111111|TAKE MEDS|With breakfast|1|0`

### commit

Replaces the live schedule with the draft and persists it. Payload is the literal word
`commit`. Must follow a `clear` (see Validation).

## Validation

As for the other characteristics, the device re-checks every write and **rejects the
whole write** (the BLE write returns an error, nothing changes) when:

- the verb isn't `clear`, `add` or `commit`;
- the field count is wrong (`clear` and `commit` take no extra fields; `add` takes
  exactly 6);
- an `add` arrives with no open draft (no preceding `clear`);
- `time` isn't `HH:MM` in `00:00`–`23:59`;
- `days` isn't exactly 7 characters, each `0` or `1`;
- `line1`/`line2` breaks the text rules (over 16 characters, a non-printable-ASCII
  character, or a `|`);
- `beep` isn't `0`/`1`, or `hold` isn't `0`/`1`/`2`;
- the draft already holds **20** reminders and another `add` arrives;
- `commit` arrives with no open draft.

The app also validates before sending, so the caregiver sees what's wrong.

## Device side (Python — this track)

- **Storage:** save the committed schedule in `state.json` next to the config, so it
  survives a reboot. The in-progress draft is memory-only.
- **Local time:** a reminder's `time` is local. The server uses the `offset` from the
  last `clock` write to map local `HH:MM` to a real moment. **If no `clock` has arrived
  yet, reminders don't fire** — the device can't know local time; they start once the app
  sends `clock`, which it does on every connect.
- **Firing:** each minute, for every committed reminder whose `days` has a `1` for today
  and whose `time` equals the current local `HH:MM`, call Bridge
  `show(line1, line2, beep, hold)` — exactly as if the phone had sent a `message`. A
  reminder fires at most once per minute-match.
- **No catch-up:** a reminder is **not** replayed for a time that already passed while
  the server was down, so a boot doesn't flood the LCD with stale reminders.
  *(Open: the team may prefer "show the most recent past reminder on boot" — say so.)*
- **Interaction:** firing uses `show`, so `hold` behaves as in the Bridge contract.
  `hold = 2` ("until next reminder") is now meaningful — the next scheduled or manual
  `show` replaces it. A reminder `show` does not clear the done state (same as a manual
  message).
- **No sketch changes needed** — the firmware only ever sees `show`.

## App side (built on the `app` branch, against the first draft)

- The Schedule tab lists reminders by day pattern ("Every day", "Weekdays"…), with add,
  edit and delete.
- After any change, the app re-sends the device's full schedule. **Change from the first
  draft:** wrap the sync in `clear` … `add`s … `commit` (add the final `commit`). If the
  device is out of range or lacks the characteristic, mark the schedule "Not synced" and
  send it again on the next connect.

## Decisions / open questions

- **Sync model — DECIDED (server track, 2026-12-01): staged `clear` / `add` / `commit`.**
  The device stages writes and swaps them in atomically on `commit`, so a dropped sync
  can't leave a partial schedule live (see "What changed" and "Replacing a schedule").
  **Cross-track dependency:** the app must add the final `commit` to its sync (one line);
  needs the **app owner's** sign-off since it changes the app side.
- **20 reminders per device:** kept. A single-task checklist device with daily reminders
  won't need more, and it bounds `state.json`. Revisit if a real caregiver hits it.
- **Per-reminder "done" back to the app:** deferred to the **Status** future-contract
  change in Protocol.md, not scoped here.
- **Boot catch-up:** default is no replay (above); flag if you want the most recent past
  reminder shown on boot.
