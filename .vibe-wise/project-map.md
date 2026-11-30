# Project Map

## Purpose
Caregiver Android app that sends two-line messages to checklist devices (Arduino UNO Q, 16x2 LCD) over BLE and sees button presses.

## Requirements
- Follow docs/Protocol.md: at most 16 printable-ASCII characters per line, no `|`.
- Android only for now; Bluetooth stays behind IDeviceService so iOS can be added later.
- Screens come from docs/Design.pdf.

## Components (implemented)
- Models: Atlist.Core/Models/Device.cs, Message.cs (moved in step 5)
- Atlist.Core (net10.0 library), implemented 2026-11-28. Learner chose: shared library; throw on bad input. AI additions (approved): ProtocolRules shared with SendViewModel, static encoder, standard exception types, InvariantCulture numbers.
- Atlist.Tests (xUnit): ProtocolEncoderTests.cs, 25 tests
- Services: Atlist/Services/IDeviceService.cs, FakeDeviceService.cs (in-memory), BleDeviceService.cs (Plugin.BLE; 6a implemented 2026-11-29 but not tested on hardware). Learner chose: stay connected while the app is open, catch up on reconnect, report restarts. DI: fake on the emulator, BLE on a phone.
- ViewModels: Atlist/ViewModels/DevicesViewModel.cs (CommunityToolkit.Mvvm)
- Pair: Atlist/Views/PairPage.xaml(.cs), ViewModels/PairViewModel.cs, PairCandidate.cs, Services/PairingFailedException.cs, implemented 2026-11-30 (6b). Learner chose: "+" opens it; instructions + spinner + Cancel; live list; failure + Try again; naming deferred to 7.3. Scanning tested on a phone; pairing not yet.
- Settings: Atlist/ViewModels/DeviceSettingsViewModel.cs, Views/DeviceSettingsPage.xaml(.cs), route settings?id=, implemented 2026-11-30 (basic: name, location, resting lines, reset, high priority, Save). Not yet run.
- Views: Atlist/Views/DevicesPage.xaml (full); SendPage, SchedulePage, HistoryPage (placeholders)
- Controls: Atlist/Controls/LcdPreview.xaml(.cs), implemented 2026-11-28. Learner chose a ContentView with only Line1/Line2. AI additions (approved): the out-of-range trigger stays on the page; x:Reference binding; "" defaults. Used in the DevicesPage cards.
- Shell tabs: Atlist/AppShell.xaml; DI: Atlist/MauiProgram.cs

- Send: Atlist/ViewModels/SendViewModel.cs, TargetChip.cs, Atlist/Views/SendPage.xaml, implemented 2026-11-28. Learner chose: single target + All devices, validate as typing, red border + message. AI additions (approved): MaxLength 16, TargetChip, first chip default, Send disabled on errors/empty, status line.

## Main Flow
DevicesPage --binds--> DevicesViewModel --IDeviceService--> Fake (emulator) | BleDeviceService (phone) --BLE GATT--> ble_server.py on the UNO Q --Bridge--> sketch
App window Created/Resumed -> permission -> StartAsync; Stopped -> StopAsync

## Data and Trust Boundaries
- Preferences (7.1, 2026-11-30): BleDeviceService saves each device's settings, LastCount and config-pending flag as JSON under device:<Id>. Done state/reset timer live on the device.
- The device re-validates every payload; the app validates input first.

## Build and Deployment
- dotnet build Atlist/Atlist.csproj -f net10.0-android
- dotnet test Atlist.Tests
- Emulator: ~/Android/Sdk/emulator/emulator -avd pixel &, then add -t:Run to the build

## Unknowns
- Real-phone test of 6a + 6b (M2); 6b not yet run on the emulator (none installed on this machine)

## Added 2026-11-30 (Claude's design, at the learner's request for speed)
- HistoryService (singleton; offline queue drains on reconnect; Preferences "history"), HistoryViewModel/HistoryPage.
- QuickMessageStore (Preferences "quickMessages"), QuickMessagesViewModel/Page (route quick).
- Device settings: Test screen, Sync clock, Forget (IDeviceService.SyncClockAsync/ForgetAsync; "forgottenDevices" list).
- Devices card Send message -> //send?target=. None of this has run on a device yet.
- Schedule (7.5, Claude's design at learner's request): ScheduleService, ScheduleViewModel/Page, ReminderEditViewModel/Page (route reminder); BLE schedule characteristic per docs/proposals/schedule-protocol.md, NOT agreed by the team yet.
