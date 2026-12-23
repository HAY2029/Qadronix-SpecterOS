# Qadronix SpecterOS Desktop Streamer

Runs a small Windows server that captures one monitor and streams it to the
Qadronix SpecterOS Remote Desktop companion over the local network. It also offers an
optional mouse-control channel. The headset starts in **view only** mode; a
user must switch to **Full control** in the Remote Desktop panel to send input.

## Run from source

1. Install Python 3 for Windows.
2. Run `run.bat`.
3. Confirm the viewer and Windows PC are on the same network.
4. Use the shown IP address and port in the Qadronix SpecterOS app.

The default TCP ports are:

- `7890/TCP` — length-prefixed JPEG screen frames.
- `7891/TCP` — newline-delimited mouse commands and acknowledgements.
- `7892/UDP` — LAN discovery announcements while the server runs.

Allow inbound TCP ports 7890 and 7891 through Windows Defender Firewall on the
private network profile. The PC and headset must be on the same LAN. The streamer binds to all network interfaces. In the default LAN Trusted Mode, both the video stream (7890) and control channel (7891) accept connections from devices on the local network without a pairing code. Traffic is not encrypted, so use a trusted private LAN and never expose the ports to the public internet.

An administrator can add the private-profile firewall rule from PowerShell:

```powershell
New-NetFirewallRule -DisplayName "Qadronix SpecterOS Desktop Streamer" -Direction Inbound -Protocol TCP -LocalPort 7890,7891 -Action Allow -Profile Private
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

The window has the option "اتصال مباشر دون رمز على الشبكة المحلية", on by default. In this mode the panel shows the host and ports directly and no pairing code is generated. Turn the option off to require a fresh six-digit pairing code on both TCP channels; the panel then displays a QR code for pairing. A system tray icon
shows the connection state and IP, toggles the window and server, and copies
the connection details to the clipboard. While the server runs, a UDP discovery
broadcast is sent every 2 seconds to port `7892/UDP` (without a pairing code).

In Remote Desktop, turn on **Enable control**, then use **Drag lock** to hold
the Windows left button while gaze moves over the streamed screen. Turn Drag
lock off to release. Shortcut buttons are in the same panel.

## Build a standalone Windows executable

Run `build_windows.bat` from a Windows machine with Python 3. The script installs
the pinned requirements and PyInstaller, then creates the executable at:

```text
dist\Qadronix-SpecterOS-Desktop-Streamer.exe
```

GitHub Actions can also build it automatically. Open **Actions** >
**Build Windows Desktop Streamer** > **Run workflow**, then download
`Qadronix-SpecterOS-Desktop-Streamer-Windows` from the completed run.

## Tests

From this directory:

```bat
py -m unittest -v
```

## Install, launch and pair the control channel

Run `install.bat` on Windows. It creates `.venv`, installs `requirements.txt`,
and launches the app. If startup reports that a port is in use, close the
other application or choose different ports in the DesktopStreamer window.

**LAN Trusted Mode is on by default.** Both TCP servers accept connections from devices on the local network without a pairing code. Disable the checkbox or start with `--no-trusted-lan` to require a six-digit code on both video and control connections.

To enable pairing, clear the checkbox in the window or start the app with `--no-trusted-lan`. The streams are not encrypted; keep the ports on a private network and do not expose them to the public internet.

In the app, start the server and press **Copy adb/launch args**. In the default mode the copied arguments include `host`, `port`, `controlPort` and `trustedLan 1`; pass these to the Android app for direct video and control connections. `RemoteDesktopDemo` also discovers the PC on UDP `7892` and retries dropped control connections. If you disable LAN Trusted Mode, the copied arguments include `trustedLan 0` and the current `pairingCode`; the Android client then requires that code on both video and control connections.

## Phone recordings and session.log uploads

The same control connection (paired, or direct in explicitly enabled LAN Trusted Mode) accepts two upload commands:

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
