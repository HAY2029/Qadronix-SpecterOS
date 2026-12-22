# CardboardXR Desktop Streamer

Runs a small Windows server that captures one monitor and streams it to the
CardboardXR Remote Desktop demo over the local network. It also offers an
optional mouse-control channel. The headset starts in **view only** mode; a
user must switch to **Full control** in the Remote Desktop panel to send input.

## Run from source

1. Install Python 3 for Windows.
2. Run `run.bat`.
3. Confirm the viewer and Windows PC are on the same network.
4. Use the shown IP address and port in the CardboardXR app.

The default TCP ports are:

- `7890/TCP` — length-prefixed JPEG screen frames.
- `7891/TCP` — newline-delimited mouse commands and acknowledgements.
- `7892/UDP` — LAN discovery announcements while the server runs.

Allow inbound TCP ports 7890 and 7891 through Windows Defender Firewall on the
private network profile. The PC and headset must be on the same LAN. The
streamer binds to all network interfaces; only enable Full control on a LAN you
trust, because any reachable client that connects to port 7891 can move and
click the Windows desktop.

An administrator can add the private-profile firewall rule from PowerShell:

```powershell
New-NetFirewallRule -DisplayName "CardboardXR Desktop Streamer" -Direction Inbound -Protocol TCP -LocalPort 7890,7891 -Action Allow -Profile Private
```

Control commands include `MOUSE_MOVE x y` (normalized coordinates from 0 to 1),
`MOUSE_DOWN`, `MOUSE_UP`, `CLICK_LEFT`, `CLICK_RIGHT`, `DOUBLE_CLICK`,
`SCROLL amount`, and `MONITOR n` to switch the controlled and captured monitor
mid-session (monitor 1 is the primary monitor). Keyboard input is allowlisted:
`KEY esc` and `KEY_COMBO` supports combinations such as `alt+tab`, `win+d`,
`ctrl+c`, `ctrl+v`, and `alt+f4`. Coordinates map into the selected monitor
only, not the whole virtual desktop. The capture and network threads are
separate with a latest-frame slot, JPEG quality and resolution adapt between
50% and 100% from the measured frame time, and `TCP_NODELAY` stays on.

The window has the option "السماح بالاتصال المباشر بدون رمز (LAN Trusted Mode)",
on by default. In this mode the control port accepts LAN clients without a
pairing code and no code popup is shown at startup. Turn the option off to
require the code; the QR code with the host, video port, control port and code
is then shown while the server runs (the code is never printed to logs). A system tray icon
shows the connection state and IP, toggles the window and server, and copies
the pairing details to the clipboard. While the server runs, a UDP discovery
broadcast is sent every 2 seconds to port `7892/UDP` (without the pairing
code).

In Remote Desktop, turn on **Enable control**, then use **Drag lock** to hold
the Windows left button while gaze moves over the streamed screen. Turn Drag
lock off to release. Shortcut buttons are in the same panel.

## Build a standalone Windows executable

Run `build_windows.bat` from a Windows machine with Python 3. The script installs
the pinned requirements and PyInstaller, then creates the executable at:

```text
dist\CardboardXR-Desktop-Streamer.exe
```

GitHub Actions can also build it automatically. Open **Actions** >
**Build Windows Desktop Streamer** > **Run workflow**, then download
`CardboardXR-Desktop-Streamer-Windows` from the completed run.

## Tests

From this directory:

```bat
py -m unittest -v
```

## Install, launch and pair the control channel

Run `install.bat` on Windows. It creates `.venv`, installs `requirements.txt`,
and launches the app. If startup reports that a port is in use, close the
other application or choose different ports in the DesktopStreamer window.

**LAN Trusted Mode is on by default.** The control server on `7891` accepts
mouse commands, shortcuts, `OPEN_URL` and uploads from the local network
without a pairing code and without a code popup at startup. Clients that still
open with a `PAIR` line (for example `PAIR TRUSTED` or a six-digit code) get
`OK PAIRED` and keep working.

To require the six-digit code again, clear the LAN Trusted Mode checkbox in the
window or start the app with `--no-trusted-lan`. Each **Start Server** then
creates a fresh code. The first line on every connection must be `PAIR 123456`
followed by a newline. A missing or incorrect code is rejected and the
connection is closed; five invalid codes from one IP trigger a 60-second
lockout. The video stream on `7890` remains unchanged and is not authenticated;
use the code flow only on a trusted private LAN.

In the app, start the server and press **Copy adb/launch args**. In LAN Trusted
Mode the copied arguments contain only `host`, `port` and `controlPort` (no
`pairingCode`). `RemoteDesktopDemo` connects its control channel to the PC found
on UDP `7892` (or the copied host) without a code, and retries a dropped
control connection up to five times with increasing delays. When the code mode
is on, pass `--es pairingCode 123456` when launching the Android app.

## Phone recordings and session.log uploads

The same control connection (paired, or direct in LAN Trusted Mode) accepts two upload commands:

- `UPLOAD_RECORDING <filename>.mp4 <size>` - a screen recording from the phone
  (max 512 MB, plain `.mp4` file name, no folders). The server answers `READY`,
  reads `<size>` bytes and answers `OK UPLOAD_RECORDING <saved-name> <size>`.
- `UPLOAD_LOG <size>` - the phone's `session.log` (max 512 KB). It is saved only
  when it holds no API key, token, password, private key, `PAIR` line or the
  pairing code; otherwise the server answers `ERR log rejected: <reason>` and
  saves nothing.

Files are saved in `recordings/` next to the streamer (git-ignored; a name that
already exists gets a `-1`, `-2` ... suffix). In the app, the settings Recording
card (Android) records the screen (video only, no microphone, at most two minutes,
MP4 saved on the phone first) and its Send button sends the recording and, when
it passes the same strict check, `session.log`. The Send button finds the PC on
UDP `7892` when no `host` launch option is set, and connects without a
`pairingCode` in LAN Trusted Mode.
