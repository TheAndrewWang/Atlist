# Proposal: schedule characteristic

**Status: proposed by the app track (Andrew), 2026-11-30. Not agreed yet.**
All three owners (app, BLE server, firmware) must agree before this moves into `docs/Protocol.md`. Until then the app's Schedule screen is built against this draft, and the app copes with devices that don't have the characteristic yet.

## Why

Design.pdf's Schedule screen says the schedule is "Saved on each device". The app is only connected while it's open, so it can't fire reminders itself. Protocol.md already gives "time, schedule and reset cycles" to Python, which has the real clock and storage.

## Characteristic

| Name     | UUID                                 | Direction      | Payload |
|----------|--------------------------------------|----------------|---------|
| schedule | 101ef69f-fe23-4d35-8a19-caa905720005 | phone → device | `clear`, or `add\|time\|days\|line1\|line2\|beep\|hold` |

Requires an encrypted (paired) connection, like the other four.

## Payloads

The app replaces a device's whole schedule. It writes `clear`, then one `add` per reminder. A device's schedule is never edited in place.

### clear

Deletes every reminder on the device.

Example: `clear`

### add

Adds one reminder.

| Field | Meaning | Values |
|-------|---------|--------|
| `time` | Local time it fires, 24-hour | `HH:MM`, `00:00`–`23:59` |
| `days` | Days it fires, Monday first | 7 characters of `0`/`1`. `1111111` = every day, `1111100` = weekdays |
| `line1` | Top LCD row | 0–16 characters (same rules as `message`) |
| `line2` | Bottom LCD row | 0–16 characters |
| `beep` | Beep when it fires | `0` or `1` |
| `hold` | Keep on screen | `0`, `1`, `2`, same as `message` |

Example: `add|08:00|1111111|TAKE MEDS|With breakfast|1|0`

Rules:
- At most **20** reminders per device. The device rejects an `add` past that.
- The device validates every write, as for the other characteristics. A bad `add` is rejected, and the write fails.

## Device side (Python)

- Save the schedule in `state.json` with the config, so it survives a reboot.
- `time` is local time. Use the `offset` from the last `clock` write to know when it's 08:00 locally.
- When a reminder fires, call the Bridge `show(line1, line2, beep, hold)`, exactly as if the phone had sent a `message`. `hold = 2` ("until next reminder") now has a meaning: the next scheduled reminder replaces it.
- No sketch changes needed.

## App side (already built on the `app` branch)

- The Schedule tab lists reminders by day pattern ("Every day", "Weekdays"...), with Add, edit and delete.
- After any change, the app sends that device's full schedule (`clear` + `add`s). If the device is out of range, or doesn't have the characteristic yet, the schedule is marked "Not synced" and sent again on its next connect.

## Open questions

- Is 20 reminders per device enough?
- Should the device also send a reminder's "done" back? That overlaps the "Status" future change in Protocol.md.
