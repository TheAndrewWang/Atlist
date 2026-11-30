# Learning Progress

## Send screen design
- Learner reasoning: the view model needs the device list and the two lines; the preview is driven by the lines; check while typing to save the caregiver time; bad text stays with a red border (chosen after learning an Entry can't color one character); single target plus "All devices".
- Missed at first: chip/hold/beep state, and that the preview and counter are derived (computed) rather than stored. Explained by AI.

## Reusable controls
- Introduced: factory method vs ContentView control (factory = snapshot, can't be bound; control = live updates).
- Demonstrated: chose a control and limited it to Line1/Line2 (no stated reason).

## Data binding
- Introduced (2026-11-28): BindingContext, inheritance down the tree, CollectionView sets it per item, [ObservableProperty] change notification, BindableProperty as a binding target, x:Reference Source.
- Needs reinforcement: learner said "I don't even know what this binding stuff is" when quizzed; all three quiz answers were missing.

## Earlier history
- Steps 0–3 were done in tutor mode; see the Progress log in docs/tracks/app.md for the concepts covered.

## Protocol encoding (step 5)
- Introduced: unit tests / xUnit; a net10.0 test project can't reference the net10.0-android app; three project-layout options; throw vs. sanitize vs. result type.
- Learner first said "make an API" (mixed up web APIs with project structure) and "fail the unit test" (mixed up the test with runtime behavior); both were clarified.
- Learner decided: shared library Atlist.Core; throw exceptions so bugs are loud.

## BLE connection design (step 6a)
- Introduced: GATT service/characteristics, write vs notify; notifications need a live connection; Android background limits (foreground service); press count resets on reboot.
- Learner reasoning: first said connect only to send (the caregiver is often out of range). Revised to: stay connected while nearby so presses arrive, and catch up on reconnect. Scoped it to app-open only. Wants the UI to say when a device restarted and its count was lost. Noted Wi-Fi as a possible later transport.
- Learner confused Kevin's Python BLE server with the app's BleDeviceService client; clarified with the track diagram.
- Implemented 2026-11-29 (6a): BleDeviceService per the learner's design. Approved AI additions: fake on the emulator; pair via Android settings until 6b; Checklist-XXXX names; first count is a baseline; disconnect when backgrounded. Not yet tested on hardware.

## Pair screen design (step 6b)
- Learner decided (2026-11-30): "+" on Devices opens a Pair screen; while scanning it shows the instructions, a loading animation and a Cancel button that cancels the token; devices appear as soon as found; tapping Pair pairs and adds the device to the Devices list; a failed pairing is shown with a way to try again.
- First version had a blank screen until the scan ended and no failure path; revised after the Design.pdf instructions and failure cases (wrong passkey, cancelled dialog, 2-min pair mode) were pointed out.
- Naming: learner delegated ("wherever you think is best"); AI recommended deferring to Device settings (7.3) because naming sends config, which needs the other settings, and nothing is saved until 7.1.
- Approved AI additions: 30 s scan + "Scan again"; leaving the page cancels the scan; per-row Pair / Pairing… / Paired / failed + Try again; one pairing at a time; instructions say 6-digit code. Fake service: ~2 s pair, one fake device always fails.
- Status: implemented 2026-11-30. Scan/Cancel/Scan again/leave-page tested on the learner's phone without a board; pairing untested. Scan failure: learner wants the screen to say it didn't work; deferred past the MVP (2026-11-30).

## Saving data (step 7.1, with a basic 7.3)
- Learner decided (2026-11-30): Preferences key/value for now (maybe SQLite later); save the task so it survives a restart; done state and reset timer left out of 7.1 (they live on the device; reading them needs the Status characteristic); Preferences code inside BleDeviceService; fake service doesn't need to save.
- Learner first wanted to save done state and time-until-reset; AI pointed out Protocol.md gives reset cycles to Python, so a phone copy would drift.
- Learner delegated the rest ("do whatever you think is best"). Approved AI proposals: combine with a basic Device settings screen (name, location, resting lines + LCD preview, reset stepper, high priority, Save); one Preferences JSON per device; IDeviceService.UpdateDeviceAsync saves + writes config if connected, else config on next connect; save LastCount; defaults Name = Id, ResetHours = 24; CheckText validation; Shell route settings?id=; quick messages/history not saved.
- Status: implemented 2026-11-30; builds, tests pass; not run on a device yet.

## Team protocol rules + new-device prompt (2026-11-30)
- Learner agreed to Ethan's two Protocol.md rules (Done state; Before the first rest).
- Learner decided: a newly paired device should prompt the caregiver to set up its task (a message wouldn't help: only config makes the server send rest).
- Approved AI additions: Device.HasTask saved in Preferences; Pair row shows "Set up task" after pairing; Devices cards show "No task yet" + button; devices configured only via Kevin's state.json show "No task yet" until saved once.
- Status: implemented 2026-11-30; builds, tests pass; not run on a device yet.

## Speed request (2026-11-30)
- Learner asked to skip the design loop and have Claude finish the remaining buildable steps quickly (7.2 Quick messages, rest of 7.3, 7.4 History + offline queue, Send message button). Design choices in these steps are Claude's, not the learner's; reported afterwards.
- Status: implemented 2026-11-30 (7.2, 7.3 rest, 7.4, Send message button); builds, tests pass; not run on a device. Claude's product choices listed in the app.md log for the learner to check.
