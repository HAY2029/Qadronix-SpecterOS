"""Background-threaded TCP server and screen capture loop for CardboardXR."""

import io
import socket
import threading
import time
from collections import deque

import mss
from PIL import Image

from control import WindowsMouseController, execute_control_command, generate_pairing_code, validate_pairing_line
from protocol import MAX_FRAME_SIZE, encode_frame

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


class DesktopStreamer:
    """Streams a monitor over TCP as length-prefixed JPEG frames.

    One worker thread accepts a single client, captures frames, and sends
    them at the target FPS. All public methods and properties are thread-safe.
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
        if pairing_code is not None and (
            len(pairing_code) != 6 or not pairing_code.isascii() or not pairing_code.isdigit()
        ):
            raise ValueError("pairing_code must contain exactly six digits")
        self._pairing_code_override = pairing_code
        self.pairing_code = None

        self._lock = threading.Lock()
        self._state = "stopped"  # stopped | waiting | connected | error
        self._client_ip = None
        self._fps = 0.0
        self._frame_kb = 0.0
        self._error = None

        self._thread = None
        self._control_thread = None
        self._stop_event = threading.Event()
        self._server_sock = None
        self._client_sock = None
        self._control_server_sock = None
        self._control_client_sock = None
        self._control_state = "stopped"
        self._control_error = None
        self._pairing_attempts = {}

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
        """Start the server thread. Returns immediately. No-op if running."""
        if self.is_running:
            return
        self.pairing_code = self._pairing_code_override or generate_pairing_code()
        print("Remote control pairing code: %s" % self.pairing_code, flush=True)
        self._stop_event.clear()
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
        self._thread.start()
        self._control_thread = threading.Thread(
            target=self._run_control, name="CardboardXR-Mouse-Control", daemon=True
        )
        self._control_thread.start()

    def stop(self, timeout=3.0):
        """Stop the server thread and release all resources."""
        self._stop_event.set()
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
        thread = self._thread
        control_thread = self._control_thread
        if thread is not None and thread is not threading.current_thread():
            thread.join(timeout)
        if control_thread is not None and control_thread is not threading.current_thread():
            control_thread.join(timeout)
        self._thread = None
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
            controller = WindowsMouseController()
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
                        client.settimeout(3.0)
                        remote_ip = address[0]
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
                                    response = execute_control_command(command, controller)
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

    # ------------------------------------------------------------ worker loop

    def _close_client(self, client):
        with self._lock:
            self._client_sock = None
        if client is not None:
            try:
                client.close()
            except OSError:
                pass

    def _run(self):
        server = None
        client = None
        client_ip = None
        sct = None
        try:
            server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            server.bind(("0.0.0.0", self.port))
            server.listen(1)
            server.settimeout(0.05)
            with self._lock:
                self._server_sock = server
            self._set_state("waiting", None)

            sct = mss.mss()
            monitors = sct.monitors
            if not (1 <= self.monitor_index < len(monitors)):
                raise RuntimeError(
                    "monitor %d not found" % self.monitor_index
                )
            monitor = monitors[self.monitor_index]

            period = 1.0 / self.target_fps
            next_frame = time.perf_counter()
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
                    if conn is None:
                        self._stop_event.wait(0.005)
                        next_frame = time.perf_counter()
                        window_start = next_frame
                        window_frames = 0
                        continue
                    client = conn
                    client_ip = addr[0]
                    next_frame = time.perf_counter()
                    window_start = next_frame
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
                            new_conn.settimeout(SEND_TIMEOUT)
                        except OSError:
                            try:
                                new_conn.close()
                            except OSError:
                                pass
                        else:
                            self._close_client(client)
                            client = new_conn
                            client_ip = addr[0]
                            next_frame = time.perf_counter()
                            window_start = next_frame
                            window_frames = 0
                            self._set_state("connected", client_ip)

                # --- wait for the next frame slot (accurate FPS pacing) ---
                now = time.perf_counter()
                if now < next_frame:
                    if self._stop_event.wait(next_frame - now):
                        break
                elif now - next_frame > period:
                    next_frame = now  # too far behind: reset the clock

                # --- capture, encode, send ---
                packet = self._make_packet(sct, monitor)
                if packet is None:
                    next_frame += period
                    continue

                try:
                    client.sendall(packet)
                except (BrokenPipeError, ConnectionResetError,
                        ConnectionAbortedError, socket.timeout, OSError):
                    self._close_client(client)
                    client = None
                    client_ip = None
                    self._set_state("waiting", None)
                    next_frame = time.perf_counter()
                    window_start = next_frame
                    window_frames = 0
                    continue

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

                next_frame += period
                if time.perf_counter() - next_frame > period:
                    next_frame = time.perf_counter()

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
            if sct is not None:
                try:
                    sct.close()
                except Exception:  # noqa: BLE001
                    pass
            with self._lock:
                self._server_sock = None
                self._client_sock = None
                self._client_ip = None
                self._fps = 0.0
                self._frame_kb = 0.0
                if self._state != "error":
                    self._state = "stopped"

    def _make_packet(self, sct, monitor):
        """Capture and encode one frame. Returns None if the frame is dropped."""
        try:
            shot = sct.grab(monitor)
            image = Image.frombytes("RGB", shot.size, shot.rgb)
            if self.scale != 1.0:
                width = max(1, int(shot.size[0] * self.scale))
                height = max(1, int(shot.size[1] * self.scale))
                image = image.resize((width, height), Image.Resampling.BILINEAR)
            buf = io.BytesIO()
            image.save(buf, format="JPEG", quality=self.quality)
            jpeg = buf.getvalue()
            if not jpeg or len(jpeg) > MAX_FRAME_SIZE:
                return None
            return encode_frame(jpeg)
        except Exception:  # noqa: BLE001 - skip frame on any encoding error
            return None
