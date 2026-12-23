"""Background-threaded TCP server, capture loop and adaptive sender for CardboardXR."""

import io
import socket
import threading
import time
from collections import deque
from pathlib import Path

import mss
from PIL import Image

from control import (
    WindowsMouseController,
    execute_control_command,
    generate_pairing_code,
    validate_pairing_line,
    validate_trusted_pair_line,
)
from protocol import MAX_FRAME_SIZE, encode_frame
from uploads import (
    default_recordings_dir,
    log_unsafe_reason,
    parse_upload_command,
    read_exact,
    unique_path,
    write_atomic,
)

DEFAULT_PORT = 7890
DEFAULT_CONTROL_PORT = 7891
DEFAULT_FPS = 25
DEFAULT_QUALITY = 65
DEFAULT_SCALE = 0.75

MIN_FPS, MAX_FPS = 10, 60
MIN_QUALITY, MAX_QUALITY = 30, 95
VALID_SCALES = (0.5, 0.75, 1.0)

SEND_TIMEOUT = 5.0  # seconds; a stalled client is treated as disconnected
FPS_WINDOW = 0.5  # seconds between live FPS updates
PAIRING_FAILURE_LIMIT = 5
PAIRING_LOCKOUT_SECONDS = 60
UPLOAD_TIMEOUT_SECONDS = 30.0  # seconds allowed for one upload's bytes to arrive


def build_client_launch_args(host, port, control_port, trusted_lan=True, pairing_code=None):
    """Build explicit Android launch options for direct or paired LAN connections."""
    host = str(host or "").strip()
    if not host or any(character.isspace() for character in host):
        raise ValueError("host must be a non-empty address without whitespace")
    try:
        port = int(port)
        control_port = int(control_port)
    except (TypeError, ValueError):
        raise ValueError("ports must be integers")
    if not (1 <= port <= 65535) or not (1 <= control_port <= 65535) or port == control_port:
        raise ValueError("video and control ports must be valid and different")
    args = "--es host %s --ei port %d --ei controlPort %d --ei trustedLan %d" % (
        host, port, control_port, 1 if trusted_lan else 0
    )
    if not trusted_lan:
        code = str(pairing_code or "")
        if len(code) != 6 or not code.isascii() or not code.isdigit():
            raise ValueError("secure mode requires a six-digit pairing code")
        args += " --es pairingCode %s" % code
    return args


def list_monitors():
    """Return a list of connected monitors: [{index, label, width, height}].

    Index 1 is the primary monitor, matching mss.monitors[1:].
    """
    result = []
    with mss.mss() as sct:
        for index, mon in enumerate(sct.monitors[1:], start=1):
            width, height = mon["width"], mon["height"]
            name = "Primary monitor" if index == 1 else "Monitor %d" % index
            result.append(
                {
                    "index": index,
                    "label": "%s  (%dx%d)" % (name, width, height),
                    "width": width,
                    "height": height,
                }
            )
    return result


class LatestFrameSlot:
    """Holds only the newest captured frame. Older unconsumed frames are dropped."""

    def __init__(self):
        self._condition = threading.Condition()
        self._frame = None
        self._sequence = 0
        self._closed = False

    def put(self, frame):
        """Store a frame, replacing any frame the sender has not taken yet."""
        with self._condition:
            if self._closed:
                return False
            self._sequence += 1
            self._frame = (self._sequence, frame)
            self._condition.notify_all()
            return True

    def take(self, timeout=0.05):
        """Return the newest frame as (sequence, frame), or None on timeout."""
        with self._condition:
            if self._frame is None:
                self._condition.wait(timeout)
            if self._frame is None:
                return None
            item = self._frame
            self._frame = None
            return item

    def clear(self):
        with self._condition:
            self._frame = None

    def close(self):
        with self._condition:
            self._closed = True
            self._frame = None
            self._condition.notify_all()


class AdaptiveQuality:
    """Scales JPEG quality and resolution from 50% to 100% from measured frame time."""

    MIN_FACTOR = 0.5
    MAX_FACTOR = 1.0
    STEP = 0.05
    SLOW_RATIO = 0.6
    FAST_RATIO = 0.25

    def __init__(self, period):
        self._period = max(0.001, float(period))
        self._factor = self.MAX_FACTOR

    @property
    def factor(self):
        return self._factor

    def quality(self, base_quality):
        return max(1, min(100, int(round(base_quality * self._factor))))

    def resolution_scale(self, base_scale):
        return base_scale * self._factor

    def record_frame_time(self, seconds):
        """Adjust the factor from the time to encode and send one frame."""
        ratio = seconds / self._period
        if ratio > self.SLOW_RATIO:
            self._factor = max(self.MIN_FACTOR, self._factor - self.STEP)
        elif ratio < self.FAST_RATIO:
            self._factor = min(self.MAX_FACTOR, self._factor + self.STEP)
        return self._factor


class DesktopStreamer:
    """Streams a monitor over TCP as length-prefixed JPEG frames.

    A capture thread keeps only the newest frame in a single slot, and a send
    thread encodes and sends it, skipping stale frames. JPEG quality and
    resolution scale adapt to the measured frame time. All public methods and
    properties are thread-safe.
    """

    def __init__(
        self,
        port=DEFAULT_PORT,
        control_port=DEFAULT_CONTROL_PORT,
        monitor_index=1,
        target_fps=DEFAULT_FPS,
        quality=DEFAULT_QUALITY,
        scale=DEFAULT_SCALE,
        pairing_code=None,
        recordings_dir=None,
        trusted_lan=True,
    ):
        if not (1 <= int(port) <= 65535):
            raise ValueError("port must be 1-65535")
        if not (1 <= int(control_port) <= 65535):
            raise ValueError("control_port must be 1-65535")
        if int(control_port) == int(port):
            raise ValueError("control_port must differ from the video port")
        if not (MIN_FPS <= target_fps <= MAX_FPS):
            raise ValueError("target_fps must be %d-%d" % (MIN_FPS, MAX_FPS))
        if not (MIN_QUALITY <= quality <= MAX_QUALITY):
            raise ValueError(
                "quality must be %d-%d" % (MIN_QUALITY, MAX_QUALITY)
            )
        if scale not in VALID_SCALES:
            raise ValueError("scale must be one of %s" % (VALID_SCALES,))

        self.port = int(port)
        self.control_port = int(control_port)
        self.monitor_index = int(monitor_index)
        self.target_fps = int(target_fps)
        self.quality = int(quality)
        self.scale = float(scale)
        if not trusted_lan and pairing_code is not None and (
            not isinstance(pairing_code, str) or len(pairing_code) != 6 or
            not pairing_code.isascii() or not pairing_code.isdigit()
        ):
            raise ValueError("pairing_code must contain exactly six digits")
        self._pairing_code_override = pairing_code
        self.pairing_code = None
        # LAN Trusted Mode is enabled by default for the user's private network.
        # Set trusted_lan=False to require the six-digit code on video and control channels.
        self.trusted_lan = bool(trusted_lan)
        # Where phone uploads (screen recordings, session.log) are saved: recordings/ beside
        # this file by default; tests pass a temporary folder.
        self.recordings_dir = str(Path(recordings_dir)) if recordings_dir else str(default_recordings_dir())

        self._lock = threading.Lock()
        self._state = "stopped"  # stopped | waiting | connected | error
        self._client_ip = None
        self._fps = 0.0
        self._frame_kb = 0.0
        self._error = None

        self._thread = None
        self._capture_thread = None
        self._control_thread = None
        self._stop_event = threading.Event()
        self._server_sock = None
        self._client_sock = None
        self._control_server_sock = None
        self._control_client_sock = None
        self._control_state = "stopped"
        self._control_error = None
        self._pairing_attempts = {}
        self._frame_slot = LatestFrameSlot()
        self._adaptive_factor = AdaptiveQuality.MAX_FACTOR

    # ------------------------------------------------------------------ state

    def _set_state(self, state, client_ip=None, error=None):
        with self._lock:
            self._state = state
            self._client_ip = client_ip
            if error is not None or state != "error":
                self._error = error
            if state != "connected":
                self._fps = 0.0
                self._frame_kb = 0.0

    def _set_stats(self, fps, frame_kb):
        with self._lock:
            self._fps = fps
            self._frame_kb = frame_kb

    def _get_adaptive_factor(self):
        with self._lock:
            return self._adaptive_factor

    def _set_adaptive_factor(self, value):
        with self._lock:
            self._adaptive_factor = value

    def set_monitor(self, index):
        """Switch the captured and controlled monitor without closing the connection."""
        index = int(index)
        if index < 1:
            raise ValueError("monitor index must be 1 or higher")
        with self._lock:
            self.monitor_index = index

    def get_status(self):
        """Return a snapshot of the streamer state."""
        with self._lock:
            return {
                "state": self._state,
                "client_ip": self._client_ip,
                "fps": self._fps,
                "frame_kb": self._frame_kb,
                "error": self._error,
                "control_state": self._control_state,
                "control_error": self._control_error,
                "monitor_index": self.monitor_index,
                "adaptive_factor": self._adaptive_factor,
                "trusted_lan": self.trusted_lan,
            }

    @property
    def state(self):
        with self._lock:
            return self._state

    @property
    def client_ip(self):
        with self._lock:
            return self._client_ip

    @property
    def fps(self):
        with self._lock:
            return self._fps

    @property
    def frame_kb(self):
        with self._lock:
            return self._frame_kb

    @property
    def is_running(self):
        thread = self._thread
        return thread is not None and thread.is_alive()

    # ---------------------------------------------------------------- control

    def start(self):
        """Start the server threads. Returns immediately. No-op if running."""
        if self.is_running:
            return
        self.pairing_code = None if self.trusted_lan else (
            self._pairing_code_override or generate_pairing_code()
        )
        if self.pairing_code:
            print("Remote control pairing code generated", flush=True)
        self._stop_event.clear()
        self._frame_slot = LatestFrameSlot()
        self._set_adaptive_factor(AdaptiveQuality.MAX_FACTOR)
        self._set_state("waiting", None, error=None)
        with self._lock:
            self._state = "waiting"
            self._client_ip = None
            self._fps = 0.0
            self._frame_kb = 0.0
            self._error = None
        self._thread = threading.Thread(
            target=self._run, name="CardboardXR-Streamer", daemon=True
        )
        self._capture_thread = threading.Thread(
            target=self._run_capture, name="CardboardXR-Capture", daemon=True
        )
        self._thread.start()
        self._capture_thread.start()
        self._control_thread = threading.Thread(
            target=self._run_control, name="CardboardXR-Mouse-Control", daemon=True
        )
        self._control_thread.start()

    def stop(self, timeout=3.0):
        """Stop the server threads and release all resources."""
        self._stop_event.set()
        self._frame_slot.close()
        with self._lock:
            server = self._server_sock
            client = self._client_sock
            control_server = self._control_server_sock
            control_client = self._control_client_sock
        for sock in (client, server, control_client, control_server):
            if sock is not None:
                try:
                    sock.close()
                except OSError:
                    pass
        current = threading.current_thread()
        for thread in (self._capture_thread, self._thread, self._control_thread):
            if thread is not None and thread is not current:
                thread.join(timeout)
        self._thread = None
        self._capture_thread = None
        self._control_thread = None
        with self._lock:
            self._server_sock = None
            self._client_sock = None
            self._state = "stopped"
            self._client_ip = None
            self._fps = 0.0
            self._frame_kb = 0.0
            self._control_server_sock = None
            self._control_client_sock = None
            self._control_state = "stopped"
            self._control_error = None

    def _run_control(self):
        server = None
        try:
            controller = WindowsMouseController(monitor_index=self.monitor_index)
            server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            server.bind(("0.0.0.0", self.control_port))
            server.listen(1)
            server.settimeout(0.2)
            with self._lock:
                self._control_server_sock = server
                self._control_state = "waiting"
                self._control_error = None

            while not self._stop_event.is_set():
                try:
                    client, address = server.accept()
                except socket.timeout:
                    continue
                except OSError:
                    if self._stop_event.is_set():
                        break
                    raise

                try:
                    with client:
                        remote_ip = address[0]
                        if self.trusted_lan:
                            # LAN Trusted Mode: accept LAN clients at once, without a pairing code.
                            client.settimeout(0.5)
                            with self._lock:
                                self._control_client_sock = client
                                self._control_state = "connected"
                        else:
                            client.settimeout(3.0)
                            if self._pairing_is_locked(remote_ip):
                                client.sendall(b"ERR pairing temporarily locked\n")
                                continue
                            with self._lock:
                                self._control_client_sock = client
                                self._control_state = "pairing"
                            try:
                                pairing_line = self._receive_control_line(client, 64).decode("ascii")
                            except (UnicodeDecodeError, ValueError, socket.timeout):
                                pairing_line = ""
                            if not validate_pairing_line(pairing_line, self.pairing_code):
                                self._record_pairing_failure(remote_ip)
                                try:
                                    client.sendall(b"ERR pairing rejected\n")
                                except OSError:
                                    pass
                                continue
                            with self._lock:
                                self._pairing_attempts.pop(remote_ip, None)
                            client.sendall(b"OK PAIRED\n")
                            client.settimeout(0.5)
                            with self._lock:
                                self._control_state = "connected"
                        pending = b""
                        while not self._stop_event.is_set():
                            try:
                                data = client.recv(1024)
                            except socket.timeout:
                                continue
                            if not data:
                                break
                            pending += data
                            if len(pending) > 4096:
                                client.sendall(b"ERR command too long\n")
                                break
                            while b"\n" in pending:
                                raw, pending = pending.split(b"\n", 1)
                                try:
                                    command = raw.decode("utf-8")
                                    if self.trusted_lan and validate_trusted_pair_line(command):
                                        # Clients that still open with a PAIR line get the same answer.
                                        client.sendall(b"OK PAIRED\n")
                                        continue
                                    if command.startswith("UPLOAD_"):
                                        response, pending = self._handle_upload(client, command, pending)
                                        client.sendall((response + "\n").encode("ascii", "replace"))
                                        continue
                                    response = execute_control_command(command, controller)
                                    if response == "OK MONITOR":
                                        self.set_monitor(controller.monitor_index)
                                    client.sendall((response + "\n").encode("ascii"))
                                except (UnicodeDecodeError, ValueError, OSError) as exc:
                                    client.sendall(("ERR " + str(exc).replace("\n", " ") + "\n").encode("ascii", "replace"))
                except OSError:
                    pass
                finally:
                    controller.release_all()
                    with self._lock:
                        if self._control_client_sock is client:
                            self._control_client_sock = None
                        if not self._stop_event.is_set():
                            self._control_state = "waiting"
        except Exception as exc:  # noqa: BLE001 - report control startup/runtime failures
            if not self._stop_event.is_set():
                with self._lock:
                    self._control_state = "error"
                    self._control_error = str(exc)
        finally:
            if server is not None:
                try:
                    server.close()
                except OSError:
                    pass
            with self._lock:
                if self._control_server_sock is server:
                    self._control_server_sock = None

    def _handle_upload(self, client, command, pending):
        """Receive one paired upload: a screen recording (MP4) or session.log.

        Returns (response_line, leftover_bytes). Never raises: every failure is
        answered with "ERR ..." and saves nothing. Files go to self.recordings_dir;
        a session log is saved only when log_unsafe_reason accepts it.
        """
        try:
            parsed = parse_upload_command(command)
            client.sendall(b"READY\n")
            client.settimeout(UPLOAD_TIMEOUT_SECONDS)
            if parsed[0] == "UPLOAD_RECORDING":
                _, filename, size = parsed
                data, pending = read_exact(client, size, pending)
                target = unique_path(self.recordings_dir, filename)
                write_atomic(target, data)
                print("[Upload] Saved recording %s (%d bytes)" % (target.name, size), flush=True)
                return "OK UPLOAD_RECORDING %s %d" % (target.name, size), pending
            size = parsed[1]
            payload, pending = read_exact(client, size, pending)
            try:
                text = payload.decode("utf-8")
            except UnicodeDecodeError:
                return "ERR log rejected: not UTF-8", pending
            reason = log_unsafe_reason(text, self.pairing_code)
            if reason is not None:
                return "ERR log rejected: " + reason, pending
            target = unique_path(self.recordings_dir, "session.log")
            write_atomic(target, payload)
            print("[Upload] Saved session log %s (%d bytes)" % (target.name, size), flush=True)
            return "OK UPLOAD_LOG %s %d" % (target.name, size), pending
        except (ValueError, OSError, socket.timeout) as exc:
            return "ERR " + str(exc).replace("\n", " "), pending
        finally:
            try:
                client.settimeout(0.5)
            except OSError:
                pass

    @staticmethod
    def _receive_control_line(client, max_length):
        """Read one bounded newline-delimited pairing line."""
        line = bytearray()
        while len(line) <= max_length:
            value = client.recv(1)
            if not value:
                raise ValueError("pairing request ended before newline")
            if value == b"\n":
                return bytes(line).rstrip(b"\r")
            line.extend(value)
        raise ValueError("pairing request too long")

    def _pairing_is_locked(self, remote_ip):
        now = time.monotonic()
        with self._lock:
            attempt = self._pairing_attempts.get(remote_ip)
            if attempt is None:
                return False
            failures, blocked_until = attempt
            if blocked_until > now:
                return True
            if blocked_until:
                self._pairing_attempts.pop(remote_ip, None)
            return False

    def _record_pairing_failure(self, remote_ip):
        with self._lock:
            failures, blocked_until = self._pairing_attempts.get(remote_ip, (0, 0.0))
            failures += 1
            if failures >= PAIRING_FAILURE_LIMIT:
                blocked_until = time.monotonic() + PAIRING_LOCKOUT_SECONDS
                failures = 0
            self._pairing_attempts[remote_ip] = failures, blocked_until

    # -------------------------------------------------------------- capture

    def _run_capture(self):
        """Grabs the selected monitor at target FPS into the latest-frame slot."""
        sct = None
        try:
            sct = mss.mss()
            period = 1.0 / self.target_fps
            next_at = time.perf_counter()
            while not self._stop_event.is_set():
                with self._lock:
                    index = self.monitor_index
                monitors = sct.monitors
                if not (1 <= index < len(monitors)):
                    if not self._stop_event.is_set():
                        self._set_state("error", None, error="monitor %d not found" % index)
                    break
                try:
                    shot = sct.grab(monitors[index])
                    image = Image.frombytes("RGB", shot.size, shot.rgb)
                except Exception:  # noqa: BLE001 - skip a failed grab
                    image = None
                if image is not None:
                    self._frame_slot.put((image, shot.size))
                next_at += period
                delay = next_at - time.perf_counter()
                if delay > 0:
                    if self._stop_event.wait(delay):
                        break
                else:
                    next_at = time.perf_counter()
        except Exception as exc:  # noqa: BLE001 - report capture startup failure
            if not self._stop_event.is_set():
                self._set_state("error", None, error=str(exc))
        finally:
            if sct is not None:
                try:
                    sct.close()
                except Exception:  # noqa: BLE001
                    pass

    @staticmethod
    def _encode_jpeg(image, quality, scale):
        """Encode one captured image as JPEG at the given quality and scale."""
        if scale != 1.0:
            width = max(1, int(image.width * scale))
            height = max(1, int(image.height * scale))
            image = image.resize((width, height), Image.Resampling.BILINEAR)
        buf = io.BytesIO()
        image.save(buf, format="JPEG", quality=int(quality))
        return buf.getvalue()

    # ------------------------------------------------------------ sender loop

    def _close_client(self, client):
        with self._lock:
            if self._client_sock is client:
                self._client_sock = None
        if client is not None:
            try:
                client.close()
            except OSError:
                pass

    def _authenticate_video_client(self, client, remote_ip):
        """Authenticate a video client before exposing captured screen frames."""
        if self.trusted_lan:
            return True
        if self._pairing_is_locked(remote_ip):
            try:
                client.sendall(b"ERR pairing temporarily locked\n")
            except OSError:
                pass
            return False
        try:
            client.settimeout(3.0)
            pairing_line = self._receive_control_line(client, 64).decode("ascii")
        except (UnicodeDecodeError, ValueError, socket.timeout, OSError):
            pairing_line = ""
        if not validate_pairing_line(pairing_line, self.pairing_code):
            self._record_pairing_failure(remote_ip)
            try:
                client.sendall(b"ERR pairing rejected\n")
            except OSError:
                pass
            return False
        with self._lock:
            self._pairing_attempts.pop(remote_ip, None)
        try:
            client.sendall(b"OK PAIRED\n")
            return True
        except OSError:
            return False

    def _run(self):
        server = None
        client = None
        client_ip = None
        try:
            server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            server.bind(("0.0.0.0", self.port))
            server.listen(1)
            server.settimeout(0.05)
            with self._lock:
                self._server_sock = server
            self._set_state("waiting", None)

            adaptive = AdaptiveQuality(1.0 / self.target_fps)
            window_start = time.perf_counter()
            window_frames = 0
            sizes = deque(maxlen=30)

            while not self._stop_event.is_set():
                # --- accept a client (single active client at a time) ---
                if client is None:
                    try:
                        conn, addr = server.accept()
                    except socket.timeout:
                        conn = None
                    if conn is not None:
                        try:
                            conn.setsockopt(
                                socket.IPPROTO_TCP, socket.TCP_NODELAY, 1
                            )
                            conn.settimeout(SEND_TIMEOUT)
                        except OSError:
                            self._close_client(conn)
                            conn = None
                    if conn is not None and not self._authenticate_video_client(conn, addr[0]):
                        self._close_client(conn)
                        conn = None
                    if conn is None:
                        self._frame_slot.clear()
                        self._stop_event.wait(0.005)
                        window_start = time.perf_counter()
                        window_frames = 0
                        continue
                    conn.settimeout(SEND_TIMEOUT)
                    client = conn
                    with self._lock:
                        self._client_sock = client
                    client_ip = addr[0]
                    window_start = time.perf_counter()
                    window_frames = 0
                    self._set_state("connected", client_ip)
                else:
                    # Take over a newer connection that arrived while busy.
                    try:
                        new_conn, addr = server.accept()
                    except (socket.timeout, BlockingIOError):
                        new_conn = None
                    except OSError:
                        if self._stop_event.is_set():
                            break
                        new_conn = None
                    if new_conn is not None:
                        try:
                            new_conn.setsockopt(
                                socket.IPPROTO_TCP, socket.TCP_NODELAY, 1
                            )
                        except OSError:
                            self._close_client(new_conn)
                            new_conn = None
                        if new_conn is not None and not self._authenticate_video_client(new_conn, addr[0]):
                            self._close_client(new_conn)
                            new_conn = None
                        if new_conn is not None:
                            try:
                                new_conn.settimeout(SEND_TIMEOUT)
                            except OSError:
                                self._close_client(new_conn)
                                new_conn = None
                        if new_conn is not None:
                            self._close_client(client)
                            client = new_conn
                            with self._lock:
                                self._client_sock = client
                            client_ip = addr[0]
                            window_start = time.perf_counter()
                            window_frames = 0
                            self._set_state("connected", client_ip)

                # --- take the newest captured frame; stale ones were overwritten ---
                item = self._frame_slot.take(timeout=0.05)
                if item is None:
                    continue
                _, frame = item
                image, _ = frame
                started = time.perf_counter()
                try:
                    jpeg = self._encode_jpeg(
                        image,
                        adaptive.quality(self.quality),
                        adaptive.resolution_scale(self.scale),
                    )
                except Exception:  # noqa: BLE001 - skip frame on any encoding error
                    continue
                if not jpeg or len(jpeg) > MAX_FRAME_SIZE:
                    continue
                packet = encode_frame(jpeg)

                try:
                    client.sendall(packet)
                except (BrokenPipeError, ConnectionResetError,
                        ConnectionAbortedError, socket.timeout, OSError):
                    self._close_client(client)
                    client = None
                    with self._lock:
                        self._client_sock = None
                    client_ip = None
                    self._set_state("waiting", None)
                    window_start = time.perf_counter()
                    window_frames = 0
                    continue

                frame_seconds = time.perf_counter() - started
                adaptive.record_frame_time(frame_seconds)
                self._set_adaptive_factor(adaptive.factor)

                jpeg_len = len(packet) - 4
                window_frames += 1
                sizes.append(jpeg_len / 1024.0)
                now = time.perf_counter()
                elapsed = now - window_start
                if elapsed >= FPS_WINDOW:
                    fps = window_frames / elapsed
                    avg_kb = sum(sizes) / len(sizes)
                    self._set_stats(fps, avg_kb)
                    window_start = now
                    window_frames = 0

        except OSError as exc:
            if not self._stop_event.is_set():
                self._set_state("error", None, error=str(exc))
        except Exception as exc:  # noqa: BLE001 - report any startup failure
            if not self._stop_event.is_set():
                self._set_state("error", None, error=str(exc))
        finally:
            self._close_client(client)
            if server is not None:
                try:
                    server.close()
                except OSError:
                    pass
            with self._lock:
                self._server_sock = None
                self._client_sock = None
                self._client_ip = None
                self._fps = 0.0
                self._frame_kb = 0.0
                if self._state != "error":
                    self._state = "stopped"
