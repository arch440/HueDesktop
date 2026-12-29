# Hue Desktop

Hue Desktop is an unpackaged WinUI 3 application for controlling Philips Hue lights over a Hue Bridge on the local network. It uses the Hue CLIP API v2 and runs on Windows x64.

## Current features

- Connect directly to a Hue Bridge by IPv4 address and Hue application key.
- Automatically try a saved connection at launch.
- Discover and display rooms, room scenes, lamps, dimming support, and lamp reachability.
- Turn each room's grouped lights on or off and adjust its group brightness from the room header.
- Turn a lamp on or off and adjust brightness from 1% to 100%.
- Control all lights in the Hue Bridge's shared **Whole home** grouped-light state.
- Choose RGB color for full-color lamps.
- Choose color temperature for temperature-only lamps, constrained by the lamp's supported mirek range.
- Activate scenes from the scene buttons displayed in each room.
- Refresh rooms, lamps, scenes, grouped-light state, and reachability every 10 seconds.
- Preserve focused controls while a live refresh is in progress.
- Rebuild room cards only when the bridge layout or configuration changes.
- Disable controls for lamps that are disconnected or report a connectivity issue.
- Hide the window in the system tray instead of closing it, with a tray menu for reopening or exiting.
- Remember the bridge IP and application key, as well as the window size.
- Pin and confirm Hue Bridge HTTPS certificates.
- Control a B550I AORUS PRO AX motherboard's Board Accent LEDs as a **PC LED** room-style card.
- Apply the same rainbow-ordered binary RGB swatches to Board Accent LEDs and supported HyperX/Kingston Predator RGB memory.
- Use a single on/off toggle for PC LED power; on restores the last selected color and off applies RGB `0,0,0`.
- Remember the last selected PC LED RGB color in the local settings JSON.

## How it works

1. Enter the bridge IPv4 address and a valid Hue application key.
2. The app opens an HTTPS connection to `https://<bridge-ip>/clip/v2/resource`.
3. It reads room, light, scene, grouped-light, and Zigbee connectivity resources.
4. Room cards are built by matching room children and light owners to the returned resources.
5. Lamp, room-group, and home-power controls send updates directly to the bridge.
6. After changes, the app reads the affected resource again so its displayed state comes from the bridge.
7. While the window is open, the app polls bridge state every 10 seconds. Polling stops while hidden in the system tray and resumes when the window is restored.

Room headers control each room's shared `grouped_light` resource. The room on/off state is aggregated by the bridge (on when any light in the group is on), and the room brightness is the bridge-reported average of lights that are on. Use **Whole home** to control the bridge's shared `bridge_home` grouped light.

The **PC LED** card follows the same room-card layout but does not use Hue Bridge resources. Its swatches use only 0/255 RGB channel values, ordered as red, yellow, green, cyan, blue, magenta, and white. Off applies `0,0,0` to the Board Accent LEDs and memory LEDs.

### Light controls

- **Power:** sends the lamp's `on` state.
- **Brightness:** sends a value from 1 to 100 after a mouse drag finishes or a keyboard adjustment is released.
- **RGB color:** converts the selected RGB value to Hue CIE xy coordinates.
- **Color temperature:** converts Kelvin to mirek and limits the slider to the mirek range reported by the lamp.
- **Scenes:** activates a scene for its associated room and refreshes lamp state afterward.
- **Room controls:** update the room's grouped-light resource directly; the app refreshes lamp and group state from the bridge after each change.
- **Reachability:** lamps with a connectivity status other than `connected` are labeled **Not reachable**, and their controls are disabled.

When the Zigbee connectivity endpoint returns HTTP 503, the app continues running and shows a reachability warning instead of disabling the connection. Other request and JSON errors are reported in the status area.

## Connecting

The connection form uses:

- **Bridge IP address:** an IPv4 address for the Hue Bridge on your local network.
- **Application key:** a Hue CLIP API v2 application key.
- **Remember IP and key on this PC:** enabled by default.

After a successful connection, the form collapses. Select **Change connection** to enter another bridge or application key.

### Saved connections

- The bridge IP, window size, accepted certificate fingerprints, and last PC LED RGB color are stored under `%LOCALAPPDATA%\HueDesktop\connection.json`.
- The application key is stored in Windows Credential Locker using the bridge IP as part of the credential.
- The application key is not written to the settings JSON file.
- A saved IP and key are loaded automatically at the next launch.
- A certificate fingerprint is pinned per bridge IP.
- Unchecking **Remember IP and key on this PC** and connecting removes the saved IP and Credential Locker entries.

Lamp state is not stored locally. Power, brightness, and color values are read from the bridge after connect and during refreshes.

### Certificate trust

Hue Bridges normally use a bridge-specific HTTPS certificate. The app accepts a system-trusted certificate directly. If the certificate is not trusted or the stored fingerprint does not match, the app shows the SHA-256 fingerprint and asks for confirmation.

Trust is saved only for that bridge IP. A changed certificate causes another confirmation before the app connects.

## Window and tray behavior

- The custom Hue icon is used by the window, taskbar, and system tray.
- Minimizing or closing the window hides it in the system tray rather than exiting.
- Select the tray icon or **Open Hue lights** to restore it.
- Select **Close** in the tray menu to exit the app.
- Windows may show the tray icon in the hidden-icons area of the taskbar.
- The current window size is saved after a short resize delay and restored on the next launch.

## Requirements

- Windows 10 or later
- Windows 10 SDK targeting pack 10.0.19041.0 or later
- .NET 10 SDK
- Windows App SDK 2.6.5
- H.NotifyIcon.WinUI 2.4.1
- PawnIO installed for HyperX/Kingston memory RGB control

## Build and run

Restore, build, and run from the workspace root:

```powershell
dotnet run --project .\HueDesktop.csproj -c Release
```

The debug/build output under `bin` includes the WinUI and .NET runtime dependencies and is intended for development rather than distribution.

Publish the clean, self-contained x64 application:

```powershell
dotnet publish .\HueDesktop.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

The publish folder contains `HueDesktop.exe` and may contain a debugging-symbol `.pdb` file. The executable is configured as a publish-single-file app and includes the Hue icon. Distribute the executable and keep its name unchanged.

## API behavior

The app communicates with Hue CLIP API v2 over HTTPS and sends the application key in the `hue-application-key` header.

It reads:

- `/clip/v2/resource/room`
- `/clip/v2/resource/light`
- `/clip/v2/resource/scene`
- `/clip/v2/resource/grouped_light`
- `/clip/v2/resource/zigbee_connectivity`

It sends updates to:

- Lamp power: `PUT /clip/v2/resource/light/{id}` with `{"on":{"on":true}}` or `{"on":{"on":false}}`
- Lamp brightness: `PUT /clip/v2/resource/light/{id}` with `{"dimming":{"brightness":50}}`
- Lamp RGB color: `PUT /clip/v2/resource/light/{id}` with `{"color":{"xy":{"x":...,"y":...}}}`
- Lamp color temperature: `PUT /clip/v2/resource/light/{id}` with `{"color_temperature":{"mirek":250}}`
- Whole-home power: `PUT /clip/v2/resource/grouped_light/{id}` with `{"on":{"on":true}}` or `{"on":{"on":false}}`
- Room-group power: `PUT /clip/v2/resource/grouped_light/{id}` with `{"on":{"on":true}}` or `{"on":{"on":false}}`
- Room-group brightness: `PUT /clip/v2/resource/grouped_light/{id}` with `{"dimming":{"brightness":50}}`
- Scene recall: `PUT /clip/v2/resource/scene/{id}` with `{"recall":{"action":"active"}}`

Request timeouts are 15 seconds. The app disables refreshes during active mutations to avoid overwriting a just-issued control action.

The bridge API description used by this project is in [rest/hue.yaml](./rest/hue.yaml).
