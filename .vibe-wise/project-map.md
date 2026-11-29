# Project Map

## Purpose
Caregiver Android app that sends two-line messages to checklist devices (Arduino UNO Q, 16x2 LCD) over BLE and sees button presses.

## Requirements
- Follow docs/Protocol.md: at most 16 printable-ASCII characters per line, no `|`.
- Android only for now; Bluetooth stays behind IDeviceService so iOS can be added later.
- Screens come from docs/Design.pdf.

## Components (implemented)
- Models: Atlist/Models/Device.cs, Message.cs
- Services: Atlist/Services/IDeviceService.cs, FakeDeviceService.cs (in-memory)
- ViewModels: Atlist/ViewModels/DevicesViewModel.cs (CommunityToolkit.Mvvm)
- Views: Atlist/Views/DevicesPage.xaml (full); SendPage, SchedulePage, HistoryPage (placeholders)
- Controls: Atlist/Controls/LcdPreview.xaml(.cs), implemented 2026-11-28. Learner chose a ContentView with only Line1/Line2. AI additions (approved): the out-of-range trigger stays on the page; x:Reference binding; "" defaults. Used in the DevicesPage cards.
- Shell tabs: Atlist/AppShell.xaml; DI: Atlist/MauiProgram.cs

- Send: Atlist/ViewModels/SendViewModel.cs, TargetChip.cs, Atlist/Views/SendPage.xaml, implemented 2026-11-28. Learner chose: single target + All devices, validate as typing, red border + message. AI additions (approved): MaxLength 16, TargetChip, first chip default, Send disabled on errors/empty, status line.

## Main Flow
DevicesPage --binds--> DevicesViewModel --IDeviceService--> FakeDeviceService (later BleDeviceService)

## Data and Trust Boundaries
- No persistence yet (step 7).
- The device re-validates every payload; the app validates input first.

## Build and Deployment
- dotnet build Atlist/Atlist.csproj -f net10.0-android
- Emulator: ~/Android/Sdk/emulator/emulator -avd pixel &, then add -t:Run to the build

## Unknowns
- ProtocolEncoder and test project (step 5)
