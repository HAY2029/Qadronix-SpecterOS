# CardboardXR Desktop Streamer

Runs a small Windows server that captures one monitor and streams it to the
CardboardXR Remote Desktop demo over the local network.

## Run from source

1. Install Python 3 for Windows.
2. Run `run.bat`.
3. Confirm the viewer and Windows PC are on the same network.
4. Use the shown IP address and port in the CardboardXR app.

The default TCP port is `7890`.

## Build a standalone Windows executable

Run `build_windows.bat`. The executable will be created at:

```text
dist\CardboardXR-Desktop-Streamer.exe
```

GitHub Actions can also build it automatically. Open **Actions** >
**Build Windows Desktop Streamer** > **Run workflow**, then download
`CardboardXR-Desktop-Streamer-Windows` from the completed run.

## Tests

From this directory:

```bat
py -m unittest -v test_protocol.py
```
