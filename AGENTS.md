# Development instructions

## Project

- This repository is a Windows-only, unpackaged WinUI 3 desktop app targeting .NET 10 and `win-x64`.
- The project is rooted at `HueDesktop.csproj`. Main UI and Hue bridge behavior live in `MainPage.xaml` and `MainPage.xaml.cs`; window lifecycle behavior lives in `MainWindow.cs`; app resources live in `App.xaml`.
- Keep user-facing instructions and feature descriptions in sync with behavior in `README.md`.
- Use Windows paths and PowerShell commands from the repository root.

## WinUI 3 conventions

- Put static page structure and visual resources in XAML; use code-behind for dynamic room, lamp, and scene controls and their event handling.
- Use WinUI types (`Microsoft.UI.Xaml`, `Microsoft.UI.Windowing`, `Microsoft.UI.Dispatching`) and existing project patterns. Do not introduce WPF or UWP APIs.
- Create UI timers with the window's `DispatcherQueue`; timer callbacks and control updates run on the UI thread. Keep `async void` for framework event handlers only; use `Task` for other asynchronous methods.
- Surface recoverable failures in the existing status UI. Avoid swallowing exceptions or silently substituting success-shaped state.
- Preserve accessibility names and control enabled states when changing UI.

## Window, tray, and refresh lifecycle

- The app is intentionally resident in the system tray. The window X button and minimize action hide it; the tray's **Close** command is the explicit application exit.
- Keep tray restoration, `AppWindow.IsVisible`, minimized-state checks, and refresh suspension consistent. Refreshing must pause while minimized or hidden and resume when the window returns, including the immediate bridge refresh on restore.
- The 10-second timer is the single periodic full bridge refresh. Do not add a separate reachability or resource polling timer.
- Preserve window-size persistence and clamp restored dimensions to the available display work area.
- The app uses `AppWindow` and a Win32 window handle for title-bar/taskbar icon and window state integration. Keep event subscriptions paired with unsubscriptions.

## Hue state and UI updates

- The Hue Bridge is authoritative for lamp, room-group, and home-group state. Do not add local lamp-state persistence or use stale local snapshots as state.
- Room power and brightness controls must use the room-owned `grouped_light` resource; match its `owner` room ID rather than sending individual lamp writes. Refresh lamp and grouped-light state after room-group mutations.
- Treat grouped-light power as aggregated and grouped brightness as the bridge-reported average of lights that are on; do not present either as per-lamp state.
- Update controls from bridge responses after mutations. Preserve the mutation/version guards so an in-flight periodic refresh cannot overwrite a newer user action.
- Keep lamp reachability in the full refresh flow. Unreachable lamp controls should remain disabled and visibly labeled.
- Rebuild room cards only when the layout signature changes; otherwise update existing controls to preserve focus and interaction state.
- Use the bridge-reported mirek range for color-temperature controls; present Kelvin in ascending order and convert back to mirek for API writes.
- Keep bridge keys in Windows Credential Locker. Do not write application keys or other secrets to source, logs, or settings JSON.

## Assets and project configuration

- Keep the Hue icon in the lowercase `assets` directory. It is embedded as the executable icon and copied to output because the running app loads it from `AppContext.BaseDirectory`.
- The project removes WinUI's automatically included `Assets\HueTrayIcon.ico` content item before explicitly including `assets\HueTrayIcon.ico`. Preserve this exclusion to avoid duplicate bundle paths on Windows, where paths differing only by case resolve to the same location.
- Do not commit generated `bin`, `obj`, `publish`, or Visual Studio files; `.gitignore` excludes them.
- The app is self-contained and single-file for publishing. Keep publish output outside the project source tree under `publish\win-x64`.

## Validation

Run a Release build after code or project-file changes:

```powershell
dotnet build .\HueDesktop.csproj -c Release
```

For a distributable production executable, publish:

```powershell
dotnet publish .\HueDesktop.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

When testing a published build, run `publish\win-x64\HueDesktop.exe`, not the intermediate executable under `bin`. For documentation-only changes, build validation is not needed.
