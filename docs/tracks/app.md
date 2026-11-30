# Track: Caregiver app (C# / .NET MAUI)

**Owner:** Andrew
**Branch:** `app`
**Code lives in:** `Atlist/`
**Builds against:** `docs/Protocol.md` (BLE sections) and `docs/Design.pdf` (7 screens)
**Tests alone with:** `FakeDeviceService`, an in-memory pretend device, until M2

## Setup (done once)

- **Windows:** Visual Studio 2026 with the **.NET MAUI** workload. It installs the Android SDK and emulator for you.
- **Linux:** the .NET 10 SDK, then `dotnet workload install maui-android`. Then install the Android SDK with:
  ```
  dotnet build Atlist/Atlist.csproj -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=$HOME/Android/Sdk -p:JavaSdkDirectory=/usr/lib/jvm/java-21-openjdk-amd64 -p:AcceptAndroidSDKLicenses=True
  ```
  Then add `export ANDROID_HOME=$HOME/Android/Sdk` to `~/.bashrc`.
- Build check, on either OS: `dotnet build Atlist/Atlist.csproj -f net10.0-android`
- Tests, on either OS: `dotnet test Atlist.Tests`
- For step 6 you need a **real Android phone**. The emulator has no Bluetooth.
- **Android only for now.** Follow the "iOS later" rules in [README.md](README.md) so iOS stays cheap to add.

## Design palette (from Design.pdf)

| Key | Hex | Used for |
|-----|-----|----------|
| `Primary` | `#1E6F69` | teal buttons, the selected tab |
| `PageBackground` | `#F3F0E9` | cream page background |
| `CardBackground` | `#FFFFFF` | device cards |
| `CardBorder` | `#EAE5DC` | card outlines |
| `Ink` | `#0E191F` | headings, the dark LCD panel |

---

## Steps

### [x] 0. Toolchain and repo cleanup
Done during the repo reset:
- `bin/`, `obj/` and the `.user` files are untracked and listed in `.gitignore`.
- The project targets Android only. The Windows and MacCatalyst platform folders are gone; `Platforms/iOS` stays for later.

### [x] 1. Protocol contract
`docs/Protocol.md`, written with the team.

### [x] 2. App skeleton: tabs and colors
- **Concepts:**
  - XAML + code-behind: two files, one `partial` class.
  - Shell `<TabBar>` navigation. `ContentTemplate="{DataTemplate ...}"` creates a page the first time its tab is tapped.
  - `ResourceDictionary`: named colors used with `{StaticResource Key}`.
- **Build:**
  - `Views/DevicesPage`, `SendPage`, `SchedulePage` and `HistoryPage` (`.xaml` + `.xaml.cs`, namespace `Atlist.Views`). Each is a `ContentPage` with a `Title` and one placeholder `Label`.
  - `AppShell.xaml`: a `<TabBar>` with the four pages. Add `xmlns:views="clr-namespace:Atlist.Views"`.
  - `Resources/Styles/Colors.xaml`: change `Primary` and add the new palette keys. **Don't delete the template's keys**: `Styles.xaml` uses them, and the app crashes at startup if one is missing.
  - `Styles.xaml`: in the `ContentPage` style, set `BackgroundColor` to `{StaticResource PageBackground}`.
  - Delete `MainPage.xaml(.cs)` and `Resources/Images/dotnet_bot.png`.
- **Checkpoint:** the build has no errors. On an emulator, there are four tabs, they switch, and the background is cream.

### [x] 3. MVVM and a fake device service
- **Concepts:**
  - MVVM with CommunityToolkit.Mvvm: `[ObservableProperty]`, `[RelayCommand]`, `ObservableCollection<T>`.
  - Dependency injection: register services and pages in `MauiProgram.cs`.
  - `BindingContext` and compiled bindings (`x:DataType`).
- **Build:**
  - `Models/Device.cs`: `Id`, `Name`, `Location`, `Status` (Connected / OutOfRange), `RestLine1`, `RestLine2`, `ResetHours`, `HighPriority`.
  - `Models/Message.cs`: `Line1`, `Line2`, `Beep`, `Hold` (enum: UntilPressed=0, OneHour=1, NextReminder=2; same numbers as Protocol.md), `TargetIds`, `SentAt`, `DeliveryStatus`.
  - `Services/IDeviceService.cs`:
    - `Task<IReadOnlyList<Device>> GetDevicesAsync()`
    - `Task SendAsync(Message message, Device device)`
    - `event Action<string, int> Pressed` (device id, press count)
    - `IAsyncEnumerable<Device> ScanAsync(CancellationToken ct)`
    - `Task PairAsync(Device device)` (the phone's system dialog asks for the passkey; see Protocol.md Pairing)
  - `Services/FakeDeviceService.cs`: an in-memory version with three devices (one out of range).
  - `ViewModels/DevicesViewModel.cs`, and the Devices cards in `Views/DevicesPage.xaml`: name, location, status chip, a dark LCD preview `Border`, and Send / Settings buttons.
- **Checkpoint:** Devices shows the three fake devices, matching Design.pdf page 2.

### [x] 4. Send screen
- **Concepts:** two-way binding, computed properties (the `11 / 16` counter), `Entry.MaxLength`, and a reusable `ContentView`.
- **Build:**
  - `Controls/LcdPreview.xaml`: bindable `Line1` and `Line2` in a monospace font. It's reused on Devices, Quick messages and Settings.
  - `ViewModels/SendViewModel.cs`, and `Views/SendPage.xaml`: target chips, live preview, keep-on-screen options, beep checkbox and Send button.
  - Input rules from Protocol.md: at most 16 characters per line, printable ASCII only, **no `|`**. Show the caregiver why input is blocked.
- **Checkpoint:** typing updates the preview live. Send adds a record to the fake service.

### [x] 5. Payload encoding (testable without hardware)
- **Concepts:** one place that turns models into Protocol.md strings, and unit tests with xUnit.
- **Build:**
  - `Atlist.Core/Protocol/ProtocolEncoder.cs` (a plain `net10.0` library, so tests can reference it; the models moved there too): `string EncodeMessage(Message m)`, `string EncodeClock(DateTimeOffset now)`, `string EncodeConfig(Device d)`, `int ParsePress(string payload)`.
  - A small test project, `Atlist.Tests`, that checks each one against the examples in Protocol.md.
- **Checkpoint:** `dotnet test` passes. `EncodeMessage` gives exactly `Take meds|With breakfast|1|0` for the Protocol.md example.

### [ ] 6. Real BLE (needs M1, so the device side must work first)
- **Concepts:**
  - Android runtime permissions: `BLUETOOTH_SCAN` and `BLUETOOTH_CONNECT` in `Platforms/Android/AndroidManifest.xml`, requested at runtime.
  - Plugin.BLE, which also covers iOS later (check first that it supports net10.0-android).
  - Swapping the DI registration from the fake service to the real one.
- **Build:**
  - `Services/BleDeviceService.cs`: implements `IDeviceService` with the UUIDs from Protocol.md and uses `ProtocolEncoder`.
  - `Views/PairPage.xaml` and `ViewModels/PairViewModel.cs`: the "Connect your checklist devices" screen. It scans for `Checklist-XXXX`, pairs, then names the device. Show **6** passkey digits, not 4.
- **Checkpoint (M2):** on a real phone, the app pairs, sends a message that shows on the LCD, and sees the button press.

### [ ] 7. Remaining screens and saving data (7.1–7.5 code done 2026-11-30; 7.5 built on an unagreed proposal; board tests pending)
Do these one at a time, in this order:
1. **Saving data:** `sqlite-net-pcl` or `Preferences` for devices, quick messages and history.
2. **Quick messages:** a list with use counts. Tapping one loads it into Send, which teaches Shell navigation with parameters.
3. **Device settings:** name and location, resting screen, reset-cycle stepper, high priority, Test screen, Sync clock, Forget device. Sends `config` and `clock`.
4. **History:** All / Delivered / Waiting filters, and an offline queue with Retry and Cancel. Messages for out-of-range devices are sent automatically when the device reconnects.
5. **Schedule:** waits until the team adds the schedule section to Protocol.md.
- **Stretch:** backlight color.

---

## Progress log

Newest entry first. At the end of each session, write what you finished, what's half-done, and the next action.

- **2026-11-30 (Schedule):**
  - Andrew asked Claude to finish the Schedule page quickly (Claude's design). The phone test of 7.2–7.4 with the fake (before this) passed: Send message picks the device; Quick messages fill Send; History shows Delivered and Waiting, and the filters, Retry and Cancel work; Settings checks input, and Test screen, Sync clock and Forget work; pairing failure and success, and "Set up task", show.
  - **7.5 Schedule, built against a PROPOSAL, not the agreed protocol:** `docs/proposals/schedule-protocol.md` (new characteristic `…0005`; `clear`, then one `add|HH:MM|days|line1|line2|beep|hold` per reminder; days are 7 characters starting Monday; max 20 per device; Python fires them with `show`). **Kevin, Ethan and Andrew must all agree before it goes into Protocol.md**, and Kevin has to add the characteristic to the server. Protocol.md itself is unchanged.
    - `Atlist.Core`: `Models/Reminder.cs`, `ProtocolEncoder.EncodeReminder` + `ScheduleClear`, `ProtocolRules.MaxReminders`; 8 new tests (33/33 pass).
    - `BleDeviceService.SyncScheduleAsync` writes `clear` + adds. The characteristic is optional: if the server doesn't have it, the result is Failed and the device shows "Not synced". A per-device write lock now keeps History, Schedule and Settings writes from overlapping.
    - `Services/ScheduleService.cs` (singleton, created in `App`): reminders and unsynced devices are saved in Preferences, a device is resent whenever it connects while unsynced, and Forget deletes its reminders.
    - `ViewModels/ScheduleViewModel.cs` + `Views/SchedulePage.xaml` (grouped Every day / Weekdays / Weekends / custom, tap to edit, swipe to delete, "+"), `ViewModels/ReminderEditViewModel.cs` + `Views/ReminderEditPage.xaml` (device, time, days, lines with preview and checks, hold, beep, Save, Delete), route `reminder`.
  - **Not run on a device yet** (builds with 0 warnings). `App`'s constructor changed, so check that the app still starts.
  - **Next:** send the proposal to Kevin and Ethan. A quick launch + Schedule check on the phone with the fake. Commit (it's a big set: consider one commit per step). Board test once `pair_show` and the schedule characteristic exist. PR into `main`.

- **2026-11-30 (end of day):**
  - Andrew asked Claude to finish the remaining buildable steps quickly, so **the design choices below are Claude's**. Everything is uncommitted. It **builds with 0 warnings and 25/25 tests pass, but none of it has run on a device yet** (the phone wasn't connected).
  - **7.2 Quick messages:** `Services/QuickMessageStore.cs` (Preferences `quickMessages`, starts with Design.pdf's six examples at 0 uses), `ViewModels/QuickMessagesViewModel.cs`, `Views/QuickMessagesPage.xaml(.cs)`, route `quick`. Send's "Quick messages" link opens it. Tapping a message counts the use and goes back to Send with both lines filled (`..` with `line1`/`line2`; `SendViewModel` is now `IQueryAttributable`). Swipe left deletes. "+ New quick message" opens a small form, and new ones go under "My messages".
  - **7.3 rest:** Test screen (sends `TEST SCREEN / Atlist works!`, beep, hold 1 hour, not saved in History; a press would check off the task, per Ethan's done rule), Sync clock (`IDeviceService.SyncClockAsync`, writes `clock`), Forget this device (`IDeviceService.ForgetAsync` with a confirm dialog: stops the connection loop, deletes the saved settings, and adds the id to a Preferences `forgottenDevices` list that `StartAsync` skips, because Android keeps the pairing; pairing again from the Pair screen un-forgets it; its waiting messages are cancelled). Backlight color (stretch) not done.
  - **7.4 History + offline queue:** `Services/HistoryService.cs` (singleton, created in `App`'s constructor): every Send goes through it, it's saved in Preferences `history` (keeps 200, never drops undelivered), and on `StatusChanged` → Connected it sends that device's Waiting messages, oldest first. Failed ones wait for Retry. `ViewModels/HistoryViewModel.cs` + `Views/HistoryPage.xaml`: All / Delivered / Waiting (Waiting includes Failed), grouped TODAY / YESTERDAY / date, with Retry now and Cancel. One entry per device (Design.pdf's "2 of 3 delivered" grouping isn't done).
  - Devices card **Send message** opens the Send tab with that device picked (`//send?target=`).
  - **7.5 Schedule** is still blocked on a Protocol.md schedule section.
  - Choices Claude made that Andrew should check (each is quick to change):
    - Sending the queue on reconnect fires the messages back to back. The LCD ends up showing only the last one, old messages still go out, and History marks them all Delivered.
    - A delivered message's time becomes the delivery time, so yesterday's message delivered today moves under TODAY.
    - The Waiting filter includes Failed messages.
    - Swipe-to-delete on Quick messages doesn't ask for confirmation.
    - Test screen sends a real `show`, so a press during it checks off the task.
  - **Next:** test with the phone using the fake (temporarily set the DI line in `MauiProgram.cs` to `true`, then put it back): Quick messages (tap fills Send, count goes up, add, swipe-delete); Send to the out-of-range fake device → History shows Waiting, Retry and Cancel work; Settings → Test screen, Sync clock, Forget (device disappears); Devices card Send message picks the device. Use `sed` for the DI swap, not an old backup of `MauiProgram.cs`, and before committing check that it has both `DeviceType.Virtual` and `AddSingleton<HistoryService>`. The fake never reports a reconnect, so **sending the queue on reconnect can only be tested with a board**. Then commit (possibly one commit per step for small PRs), then the board test (blocked on Kevin's `pair_show`): pairing; send to an out-of-range board, bring it back, and check History turns Delivered and the LCD shows the message; Test screen; Sync clock; Forget, then pair again from the Pair screen. Then a PR into `main`.

- **2026-11-30 (later):**
  - Step 7.1 (saving) plus a basic Device settings screen (part of 7.3) written, uncommitted. **Builds with 0 warnings and 25/25 tests pass, but not run yet**: the phone disconnected, and without a paired board its Devices list is empty, so Settings can't be opened.
    - Andrew's decisions: Preferences key/value for now (maybe SQLite later); save the task's settings; leave done state and the reset timer out (the device owns them, and reading them needs the Status characteristic from Protocol.md's future changes); the saving code lives in `BleDeviceService`; the fake doesn't need to save.
    - Approved additions: one Preferences JSON per device (`device:Checklist-3F2A`) with the settings, `LastCount` and a config-pending flag; `IDeviceService.UpdateDeviceAsync(Device)` returns Delivered / Waiting / Failed; a pending `config` is sent on the next connect, right after `clock`; defaults Name = Id, ResetHours = 24; Name and resting lines checked with `ProtocolRules.CheckText` (Name can't be empty).
    - New: `ViewModels/DeviceSettingsViewModel.cs` (reads `?id=` via `IQueryAttributable`), `Views/DeviceSettingsPage.xaml(.cs)`, route `settings`. The Devices card's Settings button opens it.
    - Not built yet from Design.pdf page 6: Test screen, Sync clock, Forget this device, Backlight color.
    - Quick messages and history aren't saved (their screens come in 7.2 and 7.4).
  - Team rules: Andrew agreed to Ethan's two new Protocol.md rules ("Done state" and "Before the first `rest`", on `origin/firmware`). Because a device ignores presses until it gets a config, a newly paired device now asks the caregiver to set up its task. A new `Device.HasTask` flag is saved in Preferences. The paired row on the Pair screen and a "No task yet" note on Devices cards both open Settings. A device set up only through Kevin's `state.json` shows "No task yet" until it's saved once in the app.
  - Blocked on Kevin: real pairing needs the server to call `pair_show`.
  - Known limit: saving `LastCount` can't spot a reboot if the device's new count has passed the saved one.
  - **Next:** with the phone connected, test the screen using the fake. Temporarily change the DI line in `MauiProgram.cs` to `true`, then put it back. Check: Settings opens with the right device; typing updates the LCD preview; `|`, emoji and an empty name show red errors and disable Save; − and + stop at 1 and 168; Save shows its status line. Then, with a board: rename a device, restart the app and check the name stays; check that config reaches the device (in range, and out of range then reconnect).

- **2026-11-30:**
  - Step 6b code done (uncommitted). It builds with 0 warnings and the 25 tests pass. **Tested on Andrew's Pixel 10, with no board nearby:** "+" opens the Pair screen; the instructions, spinner and Cancel show; the scan runs the full 30 s, then shows "No devices found" and Scan again; Scan again and Cancel work; going back stops the scan. Not tested yet: a device appearing in the list, pairing, and failure / Try again. Those need a board in pair mode (the phone uses the real service, not the fake). This Linux machine has no emulator installed, so the fake's "Buy Food" failure hasn't been seen either.
    - Fixed during testing: Plugin.BLE stops every scan after its own `ScanTimeout` (10 s by default). It's now 5 minutes, so the Pair screen's 30 s token decides. Andrew saw a scan end right away once; it didn't happen again after this.
    - Added for debugging: `BleDeviceService` sends Plugin.BLE's trace (very chatty, one line per advertisement) and a `[BLE] scan starting/ended` line to logcat. A failed scan still shows as "No devices found" on screen. Andrew: it should say the scan didn't work, but that's **deferred until after the MVP**.
    - Andrew's decisions: "+" on Devices opens the Pair screen. While scanning, it shows the instructions, a spinner and Cancel. Devices appear as soon as they're found. Pair adds the device to the Devices list. A failure shows with Try again. Naming waits for Device settings (7.3), because naming sends `config`.
    - Approved additions: 30 s scan, then "Scan again"; leaving the page cancels the scan; each row goes Pair → Pairing… → Paired, or shows a red error with Try again; one pairing at a time; the instructions say a 6-digit code.
    - New: `Views/PairPage.xaml(.cs)` (Shell route `pair`, registered in `AppShell.xaml.cs`), `ViewModels/PairViewModel.cs`, `ViewModels/PairCandidate.cs` (row state), `Services/PairingFailedException.cs`. Pair page and view model are transient in DI.
    - `BleDeviceService`: `ScanAsync` remembers each found `IDevice`. `PairAsync` calls `IAdapter.BondAsync`, waits for `DeviceBondStateChanged` (Bonded, or NotBonded = failed) with a 2-minute limit, then adds the link and starts `KeepConnectedAsync`. Not tested on hardware.
    - `FakeDeviceService.PairAsync`: waits 2 s, and "Buy Food" (`Checklist-8B9E`) always fails, to test the failure path.
    - The temporary scan/pair harness is removed from the Devices page and `DevicesViewModel`.
  - **Next:** commit. Then, with Kevin and Ethan and a board: hold the button for pair mode, check that `Checklist-XXXX` appears in the list, pair it (type the passkey from the LCD), try a wrong passkey to see the failure and Try again, then check that it appears on Devices and connects. Then the rest of the 2026-11-29 test list (send, presses, out of range, restart). If pairing is flaky, try stopping the scan before `BondAsync`.

- **2026-11-29:**
  - Step 6a code done; it **builds and runs on the emulator** (fake service), but it **has not been tested on a real phone yet**.
    - Andrew's decisions: stay connected to paired devices that are nearby, only while the app is open (no background); on every reconnect, catch up on missed presses; if the press count goes down, show that the device restarted and the earlier count is lost. Wi-Fi could later be another `IDeviceService`.
    - `Services/BleDeviceService.cs` (Plugin.BLE 3.2.1): finds paired `Checklist-` devices, runs one `KeepConnectedAsync` loop per device (15 s connect timeout, 10 s retry), and on connect sends `clock`, subscribes to `press`, then reads `press` to catch up. `SendAsync` writes the encoded `message` (`Waiting` if not connected, `Failed` if the write fails). `ScanAsync` filters by the `Checklist-` name. `PairAsync` throws until 6b.
    - `IDeviceService`: `Pressed(id, newPresses, whileAway)`, plus new `StatusChanged`, `Restarted`, `StartAsync` and `StopAsync`.
    - `App.xaml.cs` asks for the Nearby devices permission (`Platforms/Android/BluetoothPermissions.cs`, manifest updated), then starts on window Created/Resumed and stops on Stopped. Deny shows an alert (tested).
    - DI: the emulator gets `FakeDeviceService`, a phone gets `BleDeviceService`. `DevicesViewModel`/`DevicesPage` are now singletons; the view model listens to the events and fills a new "Recent activity" box.
    - The Send status line now also reports failed writes.
  - Limits until step 7.1: names show as `Checklist-XXXX`, and the first count after launch is only a starting point.
  - **Next:** test on a real phone with Kevin and Ethan. Pair the phone with the board in Android Bluetooth settings (passkey from the LCD), run `ble_server.py --bridge real`, then check: the chip turns Connected; Send shows the message on the LCD; a button press shows in Recent activity; walk out of range and back, pressing while away, and check that "while away" shows; restart the board and check the restart line. Then 6b (Pair screen).

- **2026-11-28 (later):**
  - Step 5 done. Andrew's decisions: a shared `Atlist.Core` library (plain `net10.0`); the encoder throws on bad input so bugs are loud.
    - `Atlist.Core/`: `Models/Device.cs` and `Message.cs` (moved from `Atlist/Models`, same `Atlist.Models` namespace), `Protocol/ProtocolRules.cs` (16 characters, ASCII 32–126, no `|`, resetHours 1–168), `Protocol/ProtocolEncoder.cs` (static: `EncodeMessage`, `EncodeClock`, `EncodeConfig`, `ParsePress`).
    - `SendViewModel.Validate` now calls `ProtocolRules.CheckText`, so the screen and the encoder share one rule.
    - `Atlist.Tests/ProtocolEncoderTests.cs`: 25 xUnit tests, covering every Protocol.md example plus bad input. `dotnet test Atlist.Tests` passes 25/25, and the Android build passes.
    - Both projects are in `Atlist.slnx`; the app references `Atlist.Core`.
  - **Next:** step 6 (real BLE). It needs M1 from the device tracks first. Check whether Plugin.BLE supports net10.0-android before starting.

- **2026-11-28:**
  - Switched working style: Andrew makes the design decisions, Claude writes the code and explains it (VibeWise learn mode, notes in `.vibe-wise/`).
  - 4a done: `Controls/LcdPreview.xaml(.cs)`, a `ContentView` with bindable `Line1`/`Line2` (Andrew chose: control, these two only). The Devices cards use it; the out-of-range trigger stays on the page.
  - 4b done, tested on the emulator: `ViewModels/SendViewModel.cs`, `ViewModels/TargetChip.cs`, `Views/SendPage.xaml(.cs)`, registered in `MauiProgram.cs`, new `Error` color.
    - Andrew's decisions: one target at a time, plus "All devices"; check lines as the caregiver types; bad text stays in the box with a red border and a message.
    - Claude's additions (approved): `MaxLength="16"` blocks length; `TargetChip` holds chip state; first chip selected by default; Send disabled on errors or when both lines are empty; "Sent to ..." status line.
  - Not wired yet: the "Quick messages" link and the Devices card's "Send message" button (step 7).
  - Covered: binding basics (BindingContext, inheritance, `BindableProperty`, `x:Reference`). Needs reinforcement.
  - **Next:** commit, then step 5: `Services/ProtocolEncoder.cs` and the `Atlist.Tests` xUnit project.

- **2026-11-27:**
  - 3c done (`eb61e4a`): `DevicesViewModel` gets `IDeviceService` by constructor injection; it and `DevicesPage` are registered in `MauiProgram.cs`; `OnAppearing` runs `LoadDevicesCommand`.
  - 3d mostly done (`90842db`), tested on the emulator:
    - `DevicesPage.xaml`: header with "+", device cards (`CollectionView`, compiled bindings), status chip, LCD panel, buttons and offline note, all switched by `DataTrigger`s on `Status`. Claude wrote the XAML at Andrew's request.
    - Colors: `ChipConnected` (typo fixed to `#DCEFE9`), `ChipOutOfRange`, `LcdText`.
    - Temporary scan/pair test harness on the Devices page: "+" runs `ScanDevicesCommand` (`await foreach`, a fresh `CancellationTokenSource` with a 10 s timeout per scan, catches `OperationCanceledException`), and a Nearby box (`MultiTrigger`, `BindableLayout`) with Pair buttons that run `PairDevicesCommand` (`RelativeSource` binding) and then reload. It moves to `PairPage` in step 6.
  - Emulator set up on Linux: AVD `pixel` (Android 36). Run it with `~/Android/Sdk/emulator/emulator -avd pixel &`, then `dotnet build Atlist/Atlist.csproj -f net10.0-android -t:Run`.
  - Covered: binding context per template, DataTrigger vs MultiTrigger, `IAsyncEnumerable` + `await foreach`, `CancellationTokenSource` vs token, `RelativeSource` for commands inside templates.
  - Later the same day: the "X out of Y connected" subtitle and bold text (`FontFamily="OpenSansSemibold"`) were added, and step 3 was ticked.

- **2026-11-20:**
  - 3b done and committed. Builds with 0 errors. Only warning: CS0067 (`Pressed` never raised yet), expected until the fake can simulate a press.
    - `FakeDeviceService.cs`: `SendAsync` (`ThrowIfNull` on both args, `Waiting` by default, `Delivered` if connected, sets `SentAt`, adds to `_sent`), `Pressed` event declared, `_nearby` field (4 unpaired devices, one duplicate Id `6C5B` to test skipping), `ScanAsync` (`foreach`, `await Task.Delay(1000, ct)`, skips already-paired Ids, `yield return`, `[EnumeratorCancellation]` on `ct`).
  - Covered: no truthy/falsy in C#; enum values need the type prefix; enum fields default to their first value; event = declaration with no body, raise with `?.Invoke`, subscribe with `+=`; `yield return`; cancellation is noticed at each `await` that takes `ct`; `[EnumeratorCancellation]` makes `.WithCancellation(ct)` work too.
  - Still shaky: event (who listens), `IAsyncEnumerable` + `CancellationToken`.
  - Open question for the teammate: if the ViewModel did `new FakeDeviceService()` itself, what breaks when switching to real BLE?
  - **Next:** 3c: answer the open question, then `DevicesViewModel` (`ObservableObject`, gets `IDeviceService` through its constructor, loads devices) and register both in `MauiProgram.cs`.

- **2026-11-19:**
  - 3a done and committed (`f054c77`). Builds with 0 errors; the only warning, XA0033 (Java version string), is harmless.
  - 3b half-done, uncommitted in `Atlist/Services/`:
    - `IDeviceService.cs` has all 5 members but is **missing `using Atlist.Models;`**.
    - `FakeDeviceService.cs` has the 3-device list field (hex IDs, one `OutOfRange`, locations set) and `using Atlist.Models;`. It doesn't implement any interface members yet, so the build fails for now.
  - **Next:** add the `using` to `IDeviceService.cs`, then in the fake write `GetDevicesAsync` (`Task.FromResult`), `PairAsync` (add to list), `SendAsync` (save to a second `List<Message>`, `Delivered` if connected, else `Waiting`), and `public event Action<string, int>? Pressed;`. Then plan `ScanAsync` (where found devices come from, when it ends, how `ct` stops it) before writing it. Build, commit, then 3c.

- **2026-11-15:**
  - Step 2 done and committed (`210219a`). Builds with 0 errors. Box ticked.
  - Step 3 is split into 3a (package + models), 3b (`IDeviceService` + `FakeDeviceService`), 3c (`DevicesViewModel` + DI in `MauiProgram.cs`), 3d (Devices cards in XAML).
  - 3a half-done: `Models/Device.cs` and `Models/Message.cs` are written but not committed and **won't build yet**:
    - `namespace Atlist.Models` needs a `;` (file-scoped namespace).
    - The properties are `private`. Make them `public`, or bindings and other classes can't see them.
    - The enums need `public` too (`public enum ...`). Otherwise you get CS0053, because a public property can't have a less visible type.
    - Initialize the strings (`= "";`) and `TargetIds = new();` to clear the CS8618 warnings. `List<String>` works, but `List<string>` is the usual spelling.
    - CommunityToolkit.Mvvm isn't installed yet: `dotnet add Atlist/Atlist.csproj package CommunityToolkit.Mvvm`.
  - **Next:** fix the models, install the package, build (`dotnet build Atlist/Atlist.csproj -f net10.0-android`), commit, then 3b.

- **2026-10-30 (repo reset):**
  - The tracks now live on `main`, and this track's branch is `app`.
  - The `Views/*.xaml` files from the previous entry were never committed. If you still have them locally, copy them onto `app`.
  - **Next:** step 2.
- **2026-10-30:** Steps 0–1 done. Protocol.md finished (passkey pairing, Bridge section added). Step 2 started: `Atlist/Views/` has four **empty** `.xaml` files and no `.xaml.cs` files yet. One is named `DevicePages.xaml`; rename it to `DevicesPage.xaml`. **Next:** fill in `DevicesPage.xaml(.cs)` and add the `TabBar`, build it, then do the other three pages.
