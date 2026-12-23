"""Qadronix SpecterOS Desktop Streamer - dark-themed tkinter GUI."""

import argparse
import queue
import socket
import threading
import tkinter as tk
from tkinter import messagebox, ttk

from discovery import DiscoveryBroadcaster, DISCOVERY_PORT
from pairing import pairing_qr_text
from streamer import (
    DEFAULT_FPS,
    DEFAULT_CONTROL_PORT,
    DEFAULT_PORT,
    DEFAULT_QUALITY,
    DEFAULT_SCALE,
    MAX_FPS,
    MAX_QUALITY,
    MIN_FPS,
    MIN_QUALITY,
    DesktopStreamer,
    build_client_launch_args,
    list_monitors,
)

# Palette
BG = "#121212"
PANEL = "#1e1e1e"
FIELD = "#2a2a2a"
FG = "#e8e8e8"
MUTED = "#9a9a9a"
ACCENT = "#3b82f6"
ACCENT_ACTIVE = "#2563eb"
START_COLOR = "#16a34a"
START_ACTIVE = "#15803d"
STOP_COLOR = "#dc2626"
STOP_ACTIVE = "#b91c1c"
OK_COLOR = "#22c55e"
WARN_COLOR = "#f59e0b"

SCALE_LABELS = {"50%": 0.5, "75%": 0.75, "100%": 1.0}
DEFAULT_SCALE_LABEL = "75%"


def get_local_ip():
    """Return the LAN IPv4 address of this PC, or 127.0.0.1 on failure."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        sock.connect(("8.8.8.8", 80))
        ip = sock.getsockname()[0]
        if ip and not ip.startswith("0."):
            return ip
    except OSError:
        pass
    finally:
        sock.close()
    try:
        return socket.gethostbyname(socket.gethostname())
    except OSError:
        return "127.0.0.1"


class StreamerApp:
    def __init__(self, root, trusted_lan=True):
        self.root = root
        self.trusted_var = tk.BooleanVar(value=bool(trusted_lan))
        self.streamer = None
        self._last_state = "stopped"
        self._error_shown = None
        self._discovery = None
        self._tray_icon = None
        self._tray_actions = queue.Queue()
        self._tray_status = "Connection: disconnected"
        self._tray_server_label = "Start server"
        self._qr_image = None

        self.local_ip = get_local_ip()
        self.monitors = self._load_monitors()

        self._build_style()
        self._build_ui()
        self._tray_ip = "IP: %s" % self.local_ip
        self._update_ip_label()
        self._start_tray()

        self.root.protocol("WM_DELETE_WINDOW", self._on_close)
        self.root.after(100, self._poll_status)

    # ------------------------------------------------------------- setup

    def _load_monitors(self):
        try:
            monitors = list_monitors()
            if monitors:
                return monitors
        except Exception:  # noqa: BLE001
            pass
        return [{"index": 1, "label": "Primary monitor", "width": 0, "height": 0}]

    def _build_style(self):
        style = ttk.Style(self.root)
        try:
            style.theme_use("clam")
        except tk.TclError:
            pass
        self.root.configure(bg=BG)

        style.configure(
            "TFrame", background=BG
        )
        style.configure("Panel.TFrame", background=PANEL)
        style.configure(
            "TLabel", background=BG, foreground=FG, font=("Segoe UI", 10)
        )
        style.configure(
            "Panel.TLabel", background=PANEL, foreground=FG,
            font=("Segoe UI", 10),
        )
        style.configure(
            "Muted.TLabel", background=PANEL, foreground=MUTED,
            font=("Segoe UI", 9),
        )
        style.configure(
            "Title.TLabel", background=BG, foreground=FG,
            font=("Segoe UI", 18, "bold"),
        )
        style.configure(
            "Ip.TLabel", background=BG, foreground=OK_COLOR,
            font=("Consolas", 22, "bold"),
        )
        style.configure(
            "Status.TLabel", background=PANEL, foreground=FG,
            font=("Segoe UI", 10),
        )
        style.configure(
            "Value.TLabel", background=PANEL, foreground=FG,
            font=("Segoe UI", 10, "bold"),
        )
        style.configure(
            "TButton", background=FIELD, foreground=FG,
            borderwidth=0, padding=6, font=("Segoe UI", 10),
        )
        style.map(
            "TButton",
            background=[("active", "#3a3a3a"), ("disabled", "#222222")],
            foreground=[("disabled", MUTED)],
        )
        style.configure(
            "Accent.TButton", background=ACCENT, foreground="#ffffff",
            borderwidth=0, padding=8, font=("Segoe UI", 10, "bold"),
        )
        style.map(
            "Accent.TButton",
            background=[("active", ACCENT_ACTIVE), ("disabled", "#333333")],
            foreground=[("disabled", MUTED)],
        )
        style.configure(
            "Start.TButton", background=START_COLOR, foreground="#ffffff",
            borderwidth=0, padding=12, font=("Segoe UI", 13, "bold"),
        )
        style.map(
            "Start.TButton",
            background=[("active", START_ACTIVE), ("disabled", "#333333")],
            foreground=[("disabled", MUTED)],
        )
        style.configure(
            "Stop.TButton", background=STOP_COLOR, foreground="#ffffff",
            borderwidth=0, padding=12, font=("Segoe UI", 13, "bold"),
        )
        style.map(
            "Stop.TButton",
            background=[("active", STOP_ACTIVE), ("disabled", "#333333")],
            foreground=[("disabled", MUTED)],
        )
        style.configure(
            "TCombobox",
            fieldbackground=FIELD, background=FIELD, foreground=FG,
            arrowcolor=FG, bordercolor=FIELD, lightcolor=FIELD,
            darkcolor=FIELD, selectbackground=FIELD, selectforeground=FG,
            padding=4,
        )
        style.map(
            "TCombobox",
            fieldbackground=[("readonly", FIELD)],
            foreground=[("readonly", FG)],
            selectbackground=[("readonly", FIELD)],
            selectforeground=[("readonly", FG)],
        )
        style.configure(
            "TEntry", fieldbackground=FIELD, foreground=FG,
            insertcolor=FG, bordercolor=FIELD, lightcolor=FIELD,
            darkcolor=FIELD, padding=4,
        )
        style.configure(
            "TCheckbutton", background=PANEL, foreground=FG,
            font=("Segoe UI", 10),
        )
        style.map(
            "TCheckbutton",
            background=[("active", PANEL)],
            foreground=[("disabled", MUTED)],
        )
        style.configure(
            "Horizontal.TScale", background=PANEL, troughcolor=FIELD,
            bordercolor=FIELD, lightcolor=ACCENT, darkcolor=ACCENT,
        )
        self.root.option_add("*TCombobox*Listbox.background", FIELD)
        self.root.option_add("*TCombobox*Listbox.foreground", FG)
        self.root.option_add("*TCombobox*Listbox.selectBackground", ACCENT)
        self.root.option_add("*TCombobox*Listbox.selectForeground", "#ffffff")
        self.root.option_add("*TCombobox*Listbox.font", ("Segoe UI", 10))

    def _build_ui(self):
        self.root.title("Qadronix SpecterOS — Desktop Streamer")
        self.root.geometry("640x900")
        self.root.minsize(600, 800)

        outer = ttk.Frame(self.root, padding=18)
        outer.pack(fill="both", expand=True)

        # Header
        ttk.Label(
            outer, text="Qadronix SpecterOS — Desktop Streamer", style="Title.TLabel"
        ).pack(anchor="w")
        ttk.Label(
            outer,
            text="Streams this PC's screen to the Qadronix SpecterOS client over TCP",
            style="TLabel", foreground=MUTED,
        ).pack(anchor="w", pady=(2, 12))

        # Connection card
        conn = ttk.Frame(outer, style="Panel.TFrame", padding=16)
        conn.pack(fill="x", pady=(0, 12))
        ttk.Label(
            conn, text="CONNECT FROM HEADSET", style="Muted.TLabel"
        ).pack(anchor="w")
        self.ip_label = ttk.Label(conn, text="", style="Ip.TLabel")
        self.ip_label.pack(anchor="w", pady=(4, 10))
        self.copy_btn = ttk.Button(
            conn, text="Copy adb/launch args", style="Accent.TButton",
            command=self._copy_args,
        )
        self.copy_btn.pack(anchor="w")
        self.copy_hint = ttk.Label(conn, text="", style="Muted.TLabel")
        self.copy_hint.pack(anchor="w", pady=(6, 0))
        self.qr_label = ttk.Label(
            conn, text="Start Server to show the pairing QR code", style="Muted.TLabel"
        )
        self.qr_label.pack(anchor="w", pady=(10, 0))

        # Settings card
        settings = ttk.Frame(outer, style="Panel.TFrame", padding=16)
        settings.pack(fill="x", pady=(0, 12))
        settings.columnconfigure(1, weight=1)

        ttk.Label(settings, text="Monitor", style="Panel.TLabel").grid(
            row=0, column=0, sticky="w", pady=6
        )
        self.monitor_var = tk.StringVar(value=self.monitors[0]["label"])
        self.monitor_box = ttk.Combobox(
            settings, textvariable=self.monitor_var, state="readonly",
            values=[m["label"] for m in self.monitors],
        )
        self.monitor_box.grid(row=0, column=1, columnspan=2, sticky="ew",
                             padx=(12, 0), pady=6)

        ttk.Label(settings, text="Port", style="Panel.TLabel").grid(
            row=1, column=0, sticky="w", pady=6
        )
        self.port_var = tk.StringVar(value=str(DEFAULT_PORT))
        self.port_entry = ttk.Entry(
            settings, textvariable=self.port_var, width=10
        )
        self.port_entry.grid(row=1, column=1, sticky="w", padx=(12, 0), pady=6)
        ttk.Label(
            settings, text="TCP port (default 7890)", style="Muted.TLabel"
        ).grid(row=1, column=2, sticky="w", padx=(8, 0), pady=6)

        ttk.Label(settings, text="Control port", style="Panel.TLabel").grid(
            row=2, column=0, sticky="w", pady=6
        )
        self.control_port_var = tk.StringVar(value=str(DEFAULT_CONTROL_PORT))
        self.control_port_entry = ttk.Entry(
            settings, textvariable=self.control_port_var, width=10
        )
        self.control_port_entry.grid(row=2, column=1, sticky="w", padx=(12, 0), pady=6)
        ttk.Label(
            settings, text="TCP control channel (default 7891)", style="Muted.TLabel"
        ).grid(row=2, column=2, sticky="w", padx=(8, 0), pady=6)

        # FPS
        ttk.Label(settings, text="Target FPS", style="Panel.TLabel").grid(
            row=3, column=0, sticky="w", pady=6
        )
        self.fps_var = tk.IntVar(value=DEFAULT_FPS)
        self.fps_scale = ttk.Scale(
            settings, from_=MIN_FPS, to=MAX_FPS, orient="horizontal",
            variable=self.fps_var, command=self._on_fps_change,
        )
        self.fps_scale.grid(row=3, column=1, sticky="ew", padx=(12, 0), pady=6)
        self.fps_value = ttk.Label(
            settings, text=str(DEFAULT_FPS), style="Value.TLabel", width=4,
            anchor="e",
        )
        self.fps_value.grid(row=3, column=2, sticky="e", padx=(8, 0), pady=6)

        # Quality
        ttk.Label(settings, text="JPEG Quality", style="Panel.TLabel").grid(
            row=4, column=0, sticky="w", pady=6
        )
        self.quality_var = tk.IntVar(value=DEFAULT_QUALITY)
        self.quality_scale = ttk.Scale(
            settings, from_=MIN_QUALITY, to=MAX_QUALITY, orient="horizontal",
            variable=self.quality_var, command=self._on_quality_change,
        )
        self.quality_scale.grid(row=4, column=1, sticky="ew", padx=(12, 0),
                                pady=6)
        self.quality_value = ttk.Label(
            settings, text=str(DEFAULT_QUALITY), style="Value.TLabel",
            width=4, anchor="e",
        )
        self.quality_value.grid(row=4, column=2, sticky="e", padx=(8, 0),
                                pady=6)

        # Scale
        ttk.Label(settings, text="Resolution Scale", style="Panel.TLabel").grid(
            row=5, column=0, sticky="w", pady=6
        )
        self.scale_var = tk.StringVar(value=DEFAULT_SCALE_LABEL)
        self.scale_box = ttk.Combobox(
            settings, textvariable=self.scale_var, state="readonly",
            values=list(SCALE_LABELS.keys()), width=8,
        )
        self.scale_box.grid(row=5, column=1, sticky="w", padx=(12, 0), pady=6)
        ttk.Label(
            settings, text="Lower scale = smaller frames, faster stream",
            style="Muted.TLabel",
        ).grid(row=5, column=2, sticky="w", padx=(8, 0), pady=6)
        self.trusted_check = ttk.Checkbutton(
            settings,
            text="اتصال مباشر دون رمز على الشبكة المحلية (مفعّل افتراضياً)",
            variable=self.trusted_var,
        )
        self.trusted_check.grid(row=6, column=0, columnspan=3, sticky="w", pady=(8, 0))

        # Start / Stop button
        self.action_btn = ttk.Button(
            outer, text="Start Server", style="Start.TButton",
            command=self._toggle_server,
        )
        self.action_btn.pack(fill="x", pady=(0, 12))

        # Status bar
        status = ttk.Frame(outer, style="Panel.TFrame", padding=12)
        status.pack(fill="x", side="bottom")
        status.columnconfigure(1, weight=1)
        status.columnconfigure(3, weight=1)
        status.columnconfigure(5, weight=1)

        self.state_dot = tk.Canvas(
            status, width=12, height=12, bg=PANEL, highlightthickness=0
        )
        self.state_dot.grid(row=0, column=0, padx=(0, 8))
        self.dot_id = self.state_dot.create_oval(2, 2, 11, 11,
                                                 fill=MUTED, outline="")
        ttk.Label(status, text="Status", style="Muted.TLabel").grid(
            row=0, column=1, sticky="w"
        )
        self.state_label = ttk.Label(status, text="Stopped",
                                     style="Status.TLabel")
        self.state_label.grid(row=0, column=2, sticky="w", padx=(0, 16))
        ttk.Label(status, text="Live FPS", style="Muted.TLabel").grid(
            row=0, column=3, sticky="w"
        )
        self.fps_label = ttk.Label(status, text="0.0", style="Status.TLabel")
        self.fps_label.grid(row=0, column=4, sticky="w", padx=(0, 16))
        ttk.Label(status, text="Avg Frame (KB)", style="Muted.TLabel").grid(
            row=0, column=5, sticky="w"
        )
        self.kb_label = ttk.Label(status, text="0.0", style="Status.TLabel")
        self.kb_label.grid(row=0, column=6, sticky="w")
        ttk.Label(status, text="Mouse control", style="Muted.TLabel").grid(
            row=1, column=1, sticky="w", pady=(8, 0)
        )
        self.control_state_label = ttk.Label(status, text="Stopped", style="Status.TLabel")
        self.control_state_label.grid(row=1, column=2, columnspan=5, sticky="w", pady=(8, 0))

    # ------------------------------------------------------------- actions

    def _on_fps_change(self, value):
        val = int(round(float(value)))
        if val != self.fps_var.get():
            self.fps_var.set(val)
        self.fps_value.configure(text=str(val))

    def _on_quality_change(self, value):
        val = int(round(float(value)))
        if val != self.quality_var.get():
            self.quality_var.set(val)
        self.quality_value.configure(text=str(val))

    def _selected_monitor_index(self):
        label = self.monitor_var.get()
        for mon in self.monitors:
            if mon["label"] == label:
                return mon["index"]
        return self.monitors[0]["index"]

    def _current_port(self):
        try:
            port = int(self.port_var.get().strip())
        except ValueError:
            return None
        if not (1 <= port <= 65535):
            return None
        return port

    def _current_control_port(self):
        try:
            port = int(self.control_port_var.get().strip())
        except ValueError:
            return None
        if not (1 <= port <= 65535):
            return None
        return port

    def _update_ip_label(self):
        port = self._current_port()
        port_text = str(port) if port is not None else str(DEFAULT_PORT)
        control_port = self._current_control_port() or DEFAULT_CONTROL_PORT
        self.ip_label.configure(text="%s : %s / control %s" % (self.local_ip, port_text, control_port))

    def _trusted_lan(self):
        return bool(self.trusted_var.get())

    def _copy_args(self):
        trusted = self._trusted_lan()
        running = self.streamer is not None and self.streamer.is_running
        if not trusted and (not running or not self.streamer.pairing_code):
            messagebox.showwarning(
                "Start the streamer first",
                "Start Server first to generate the six-digit connection pairing code.",
            )
            return
        port = self._current_port()
        if port is None:
            messagebox.showwarning(
                "Invalid port", "Enter a port number from 1 to 65535."
            )
            return
        control_port = self._current_control_port()
        if control_port is None or control_port == port:
            messagebox.showwarning("Invalid control port", "Use a valid port different from the video port.")
            return
        try:
            args = build_client_launch_args(
                self.local_ip,
                port,
                control_port,
                trusted_lan=trusted,
                pairing_code=self.streamer.pairing_code if not trusted else None,
            )
        except ValueError as error:
            messagebox.showwarning("Invalid connection settings", str(error))
            return
        self.root.clipboard_clear()
        self.root.clipboard_append(args)
        self.root.update_idletasks()
        self.copy_hint.configure(text="Copied:  %s" % args)

    def _set_controls_enabled(self, enabled):
        state = "normal" if enabled else "disabled"
        box_state = "readonly" if enabled else "disabled"
        self.monitor_box.configure(state=box_state)
        self.port_entry.configure(state=state)
        self.control_port_entry.configure(state=state)
        self.fps_scale.configure(state=state)
        self.quality_scale.configure(state=state)
        self.scale_box.configure(state=box_state)
        self.trusted_check.configure(state=state)

    def _toggle_server(self):
        if self.streamer is not None and self.streamer.is_running:
            self._stop_server()
        else:
            self._start_server()

    def _start_server(self):
        port = self._current_port()
        control_port = self._current_control_port()
        if port is None or control_port is None or port == control_port:
            messagebox.showwarning("Invalid ports", "Enter valid, different video and control ports from 1 to 65535.")
            return
        fps = int(self.fps_var.get())
        quality = int(self.quality_var.get())
        scale = SCALE_LABELS.get(self.scale_var.get(), DEFAULT_SCALE)
        try:
            self.streamer = DesktopStreamer(
                port=port,
                control_port=control_port,
                monitor_index=self._selected_monitor_index(),
                target_fps=fps,
                quality=quality,
                scale=scale,
                trusted_lan=self._trusted_lan(),
            )
        except ValueError as exc:
            messagebox.showerror("Invalid settings", str(exc))
            return
        self._error_shown = None
        self._last_state = "waiting"
        self.streamer.start()
        self.action_btn.configure(text="Stop Server", style="Stop.TButton")
        self._set_controls_enabled(False)
        self._set_status("waiting", None, 0.0, 0.0, "starting")
        self._start_discovery(port, control_port)
        self._update_pairing_qr()
        self._refresh_tray_state()

    def _stop_server(self):
        if self.streamer is not None:
            self.streamer.stop()
        self.streamer = None
        self._last_state = "stopped"
        self.action_btn.configure(text="Start Server", style="Start.TButton")
        self._set_controls_enabled(True)
        self._set_status("stopped", None, 0.0, 0.0, "stopped")
        self._stop_discovery()
        self._update_pairing_qr()
        self._refresh_tray_state()

    # ---------------------------------------------------- pairing and tray

    def _start_discovery(self, port, control_port):
        self._stop_discovery()
        try:
            self._discovery = DiscoveryBroadcaster(
                self.local_ip, port, control_port, DISCOVERY_PORT
            )
            self._discovery.start()
        except OSError:
            self._discovery = None

    def _stop_discovery(self):
        if self._discovery is not None:
            self._discovery.stop()
            self._discovery = None

    def _update_pairing_qr(self):
        if self.streamer is None or not self.streamer.is_running:
            self._qr_image = None
            self.qr_label.configure(image="", text="Start Server to show the connection details")
            return
        if self._trusted_lan():
            self._qr_image = None
            self.qr_label.configure(
                image="",
                text="LAN Trusted Mode: direct connection without a pairing code",
            )
            return
        if not self.streamer.pairing_code:
            self._qr_image = None
            self.qr_label.configure(image="", text="Start Server to generate the pairing code")
            return
        port = self._current_port() or DEFAULT_PORT
        control_port = self._current_control_port() or DEFAULT_CONTROL_PORT
        text = pairing_qr_text(self.local_ip, port, control_port, self.streamer.pairing_code)
        try:
            import qrcode
            from PIL import ImageTk
        except ImportError:
            self._qr_image = None
            self.qr_label.configure(
                image="", text="QR needs the qrcode package (pip install qrcode)"
            )
            return
        image = qrcode.make(text).resize((150, 150))
        self._qr_image = ImageTk.PhotoImage(image)
        self.qr_label.configure(image=self._qr_image, text="")

    def _start_tray(self):
        try:
            import pystray
            from PIL import Image, ImageDraw
        except ImportError:
            return
        image = Image.new("RGB", (64, 64), BG)
        draw = ImageDraw.Draw(image)
        draw.ellipse((12, 12, 52, 52), fill=ACCENT)
        draw.ellipse((26, 26, 38, 38), fill="#ffffff")

        def post(action):
            self._tray_actions.put(action)

        def on_show(icon, item):
            post(self._show_window)

        def on_toggle(icon, item):
            post(self._toggle_server)

        def on_copy(icon, item):
            post(self._copy_pairing)

        def on_quit(icon, item):
            post(self._on_close)

        menu = pystray.Menu(
            pystray.MenuItem("Show / Hide window", on_show, default=True),
            pystray.MenuItem(lambda item: self._tray_server_label, on_toggle),
            pystray.MenuItem(lambda item: self._tray_status, None, enabled=False),
            pystray.MenuItem(lambda item: self._tray_ip, None, enabled=False),
            pystray.MenuItem("Copy connection details", on_copy),
            pystray.MenuItem("Quit", on_quit),
        )
        self._tray_icon = pystray.Icon(
            "qadronix-desktop-streamer", image, "Qadronix Desktop Streamer", menu
        )
        threading.Thread(
            target=self._tray_icon.run, name="DesktopStreamer-Tray", daemon=True
        ).start()

    def _show_window(self):
        if not self.root.winfo_exists():
            return
        if self.root.state() in ("withdrawn", "iconic"):
            self.root.deiconify()
        else:
            self.root.withdraw()
        self.root.lift()

    def _copy_pairing(self):
        port = self._current_port()
        if port is None:
            port = DEFAULT_PORT
        control_port = self._current_control_port()
        if control_port is None:
            control_port = DEFAULT_CONTROL_PORT
        streaming = self.streamer is not None and self.streamer.is_running
        code = (self.streamer.pairing_code
                if streaming and self.streamer.pairing_code and not self._trusted_lan() else "")
        parts = ["host %s" % self.local_ip, "port %d" % port, "controlPort %d" % control_port]
        if self._trusted_lan():
            parts.append("trustedLan 1")
        elif code:
            parts.append("pairingCode %s" % code)
        self.root.clipboard_clear()
        self.root.clipboard_append(" ".join(parts))
        self.root.update_idletasks()
        if self._trusted_lan():
            hint = "Copied connection details (LAN Trusted Mode, no code)"
        elif code:
            hint = "Copied pairing details to the clipboard"
        else:
            hint = "Copied host and ports; start the server for the pairing code"
        self.copy_hint.configure(text=hint)

    def _refresh_tray_state(self):
        running = self.streamer is not None and self.streamer.is_running
        state = self.streamer.get_status() if self.streamer is not None else None
        self._tray_server_label = "Stop server" if running else "Start server"
        if state is not None and state["state"] == "connected":
            self._tray_status = "Connection: connected (%s)" % state["client_ip"]
        elif running:
            self._tray_status = "Connection: waiting for client"
        else:
            self._tray_status = "Connection: disconnected"
        self._tray_ip = "IP: %s" % self.local_ip

    def _drain_tray_actions(self):
        while True:
            try:
                action = self._tray_actions.get_nowait()
            except queue.Empty:
                return
            try:
                action()
            except Exception:  # noqa: BLE001 - keep the UI loop alive
                pass

    # ------------------------------------------------------------- status

    def _set_status(self, state, client_ip, fps, frame_kb, control_state="stopped", control_error=None):
        if state == "connected":
            text = "Connected  (%s)" % client_ip
            color = OK_COLOR
        elif state == "waiting":
            text = "Waiting for client..."
            color = WARN_COLOR
        elif state == "error":
            text = "Error"
            color = STOP_COLOR
        else:
            text = "Stopped"
            color = MUTED
        self.state_label.configure(text=text)
        self.state_dot.itemconfigure(self.dot_id, fill=color)
        self.fps_label.configure(text="%.1f" % fps)
        self.kb_label.configure(text="%.1f" % frame_kb)
        control_text = control_state.capitalize()
        if control_state == "connected":
            control_text = "Connected"
        elif control_state == "waiting":
            control_text = "Waiting for controller"
        elif control_state == "error" and control_error:
            control_text = "Error: " + control_error
        self.control_state_label.configure(text=control_text)

    def _poll_status(self):
        try:
            self._drain_tray_actions()
            self._refresh_tray_state()
            if self.streamer is not None:
                status = self.streamer.get_status()
                state = status["state"]
                if state == "error":
                    self._stop_server()
                    err = status.get("error") or "Unknown error"
                    if self._error_shown != err:
                        self._error_shown = err
                        messagebox.showerror(
                            "Server error",
                            "Could not start the server.\n\n%s" % err,
                        )
                    self._last_state = "stopped"
                else:
                    self._set_status(
                        state, status["client_ip"], status["fps"],
                        status["frame_kb"], status.get("control_state", "stopped"),
                        status.get("control_error"),
                    )
                    self._last_state = state
        finally:
            if self.root.winfo_exists():
                self.root.after(100, self._poll_status)

    def _on_close(self):
        try:
            self._stop_discovery()
            if self._tray_icon is not None:
                try:
                    self._tray_icon.stop()
                except Exception:  # noqa: BLE001
                    pass
                self._tray_icon = None
            if self.streamer is not None:
                self.streamer.stop()
        finally:
            self.root.destroy()


def main(argv=None):
    parser = argparse.ArgumentParser(description="Qadronix SpecterOS Desktop Streamer")
    parser.add_argument(
        "--trusted-lan", dest="trusted_lan", action="store_true",
        help="Disable video and control pairing (only on an isolated, trusted LAN)",
    )
    parser.add_argument(
        "--no-trusted-lan", dest="trusted_lan", action="store_false",
        help="Require the six-digit code for video and control",
    )
    parser.set_defaults(trusted_lan=True)
    args = parser.parse_args(argv)
    root = tk.Tk()
    StreamerApp(root, trusted_lan=args.trusted_lan)
    root.mainloop()


if __name__ == "__main__":
    main()
