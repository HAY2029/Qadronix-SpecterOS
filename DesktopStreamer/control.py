"""Validated mouse-control commands and their Windows input implementation."""

import ctypes
import math
import os
import secrets
import time
import urllib.parse
import webbrowser


_MODIFIERS = {"CTRL": 0x11, "ALT": 0x12, "SHIFT": 0x10, "WIN": 0x5B}
_KEYS = {
    "TAB": 0x09, "ESC": 0x1B, "ENTER": 0x0D, "BACKSPACE": 0x08, "SPACE": 0x20,
    "LEFT": 0x25, "UP": 0x26, "RIGHT": 0x27, "DOWN": 0x28,
    "DELETE": 0x2E, "HOME": 0x24, "END": 0x23, "PGUP": 0x21, "PGDN": 0x22,
    ";": 0xBA, "=": 0xBB, ",": 0xBC, "-": 0xBD, ".": 0xBE, "/": 0xBF,
    "`": 0xC0, "[": 0xDB, "\\": 0xDC, "]": 0xDD, "'": 0xDE,
}
_KEYS.update({"F%d" % number: 0x6F + number for number in range(1, 13)})
_KEYS.update({chr(code): code for code in range(ord("A"), ord("Z") + 1)})
_KEYS.update({str(digit): 0x30 + digit for digit in range(10)})
# Symbols that need Shift held while the base key is pressed.
_SHIFTED_KEYS = {
    "!": "1", "@": "2", "#": "3", "$": "4", "%": "5", "^": "6", "&": "7", "*": "8", "(": "9", ")": "0",
    ":": ";", "+": "=", "<": ",", "_": "-", ">": ".", "?": "/", "~": "`",
    "{": "[", "|": "\\", "}": "]", '"': "'",
}
_KEY_NAMES = set(_KEYS) | set(_SHIFTED_KEYS)


TRUSTED_PAIR_LINE = "PAIR TRUSTED"


def generate_pairing_code():
    """Create a zero-padded, cryptographically random six-digit code."""
    return f"{secrets.randbelow(1_000_000):06d}"


def validate_pairing_line(line, expected_code):
    """Validate the first control-channel line without accepting malformed codes."""
    if not isinstance(line, str) or not isinstance(expected_code, str):
        return False
    line = line.rstrip("\r\n")
    prefix = "PAIR "
    if not line.startswith(prefix):
        return False
    supplied = line[len(prefix):]
    if len(supplied) != 6 or not supplied.isascii() or not supplied.isdigit():
        return False
    return secrets.compare_digest(supplied, expected_code)


def validate_trusted_pair_line(line):
    """LAN Trusted Mode: accept any PAIR line (for example PAIR TRUSTED) without a code."""
    if not isinstance(line, str):
        return False
    line = line.rstrip("\r\n")
    if not line.startswith("PAIR "):
        return False
    payload = line[len("PAIR "):]
    return 0 < len(payload) <= 64 and all(32 <= ord(character) < 127 for character in payload)


class _KeyInput(ctypes.Structure):
    _fields_ = [
        ("wVk", ctypes.c_ushort), ("wScan", ctypes.c_ushort),
        ("dwFlags", ctypes.c_ulong), ("time", ctypes.c_ulong),
        ("dwExtraInfo", ctypes.c_size_t),
    ]


class _MouseInput(ctypes.Structure):
    _fields_ = [
        ("dx", ctypes.c_int32), ("dy", ctypes.c_int32),
        ("mouseData", ctypes.c_uint32), ("dwFlags", ctypes.c_uint32),
        ("time", ctypes.c_uint32), ("dwExtraInfo", ctypes.c_size_t),
    ]


class _HardwareInput(ctypes.Structure):
    _fields_ = [("uMsg", ctypes.c_uint32), ("wParamL", ctypes.c_uint16), ("wParamH", ctypes.c_uint16)]


class _Rect(ctypes.Structure):
    _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long),
                ("right", ctypes.c_long), ("bottom", ctypes.c_long)]


class _MonitorInfo(ctypes.Structure):
    _fields_ = [("cbSize", ctypes.c_uint32), ("rcMonitor", _Rect),
                ("rcWork", _Rect), ("dwFlags", ctypes.c_uint32)]


def list_monitor_bounds():
    """Return connected monitor rectangles (left, top, right, bottom), primary first."""
    if os.name != "nt":
        return []
    user32 = ctypes.windll.user32
    proc_type = getattr(ctypes, "WINFUNCTYPE", ctypes.CFUNCTYPE)
    found = []

    def callback(hmonitor, hdc, lprect, lparam):
        info = _MonitorInfo()
        info.cbSize = ctypes.sizeof(_MonitorInfo)
        if user32.GetMonitorInfoW(hmonitor, ctypes.byref(info)):
            rect = info.rcMonitor
            found.append(((rect.left, rect.top, rect.right, rect.bottom),
                          bool(info.dwFlags & 1)))  # MONITORINFOF_PRIMARY
        return 1

    user32.GetMonitorInfoW.argtypes = (ctypes.c_void_p, ctypes.POINTER(_MonitorInfo))
    user32.GetMonitorInfoW.restype = ctypes.c_int
    user32.EnumDisplayMonitors.argtypes = (ctypes.c_void_p, ctypes.c_void_p, proc_type, ctypes.c_void_p)
    user32.EnumDisplayMonitors.restype = ctypes.c_int
    user32.EnumDisplayMonitors(None, None, proc_type(callback), None)
    return [rect for rect, primary in found if primary] + [rect for rect, primary in found if not primary]


def map_to_monitor(x, y, rect):
    """Map normalized 0..1 cursor coordinates into one monitor rect (left, top, right, bottom)."""
    left, top, right, bottom = rect
    width = max(1, right - left)
    height = max(1, bottom - top)
    return left + round(x * (width - 1)), top + round(y * (height - 1))


class _InputUnion(ctypes.Union):
    _fields_ = [("mi", _MouseInput), ("ki", _KeyInput), ("hi", _HardwareInput)]


class _Input(ctypes.Structure):
    _anonymous_ = ("value",)
    _fields_ = [("type", ctypes.c_ulong), ("value", _InputUnion)]


def parse_control_command(line):
    """Parse one newline-delimited command into a normalized operation tuple."""
    if not isinstance(line, str):
        raise ValueError("command must be text")
    normalized = line.rstrip("\r\n")
    if not normalized.strip():
        raise ValueError("command is empty")
    name, separator, payload = normalized.partition(" ")
    name = name.upper()
    parts = normalized.strip().upper().split()
    if name == "MOUSE_MOVE" and len(parts) == 3:
        try:
            x, y = float(parts[1]), float(parts[2])
        except ValueError as exc:
            raise ValueError("MOUSE_MOVE expects normalized x and y") from exc
        if not (math.isfinite(x) and math.isfinite(y) and 0.0 <= x <= 1.0 and 0.0 <= y <= 1.0):
            raise ValueError("MOUSE_MOVE coordinates must be between 0 and 1")
        return name, x, y

    if name in ("MOUSE_DOWN", "MOUSE_UP") and len(parts) in (1, 2):
        button = parts[1] if len(parts) == 2 else "LEFT"
        if button not in ("LEFT", "RIGHT"):
            raise ValueError("mouse button must be LEFT or RIGHT")
        return name, button

    if name in ("CLICK_LEFT", "CLICK_RIGHT", "DOUBLE_CLICK") and len(parts) == 1:
        return (name,)

    if name == "MONITOR" and len(parts) == 2:
        try:
            index = int(parts[1])
        except ValueError as exc:
            raise ValueError("MONITOR expects a monitor index") from exc
        if index < 1:
            raise ValueError("MONITOR index must be 1 or higher")
        return name, index

    if name == "KEY" and len(parts) == 2 and parts[1] in _KEY_NAMES:
        return name, parts[1]

    if name == "TYPE_TEXT" and separator and payload and len(payload) <= 256:
        if any(ord(character) < 0x20 or ord(character) == 0x7F for character in payload):
            raise ValueError("TYPE_TEXT accepts printable text only")
        return name, payload

    if name == "KEY_COMBO" and len(parts) == 2:
        keys = tuple(parts[1].split("+"))
        if len(keys) < 2 or any(not key for key in keys):
            raise ValueError("KEY_COMBO expects modifiers and one key separated by +")
        modifiers, key = keys[:-1], keys[-1]
        if (len(set(modifiers)) != len(modifiers) or
                any(modifier not in _MODIFIERS for modifier in modifiers) or key not in _KEY_NAMES):
            raise ValueError("unsupported key combination")
        return name, modifiers, key

    if name == "OPEN_URL" and separator and payload:
        url = payload.strip()
        if len(url) > 512 or any(ord(c) < 0x20 or ord(c) == 0x7F or c == " " for c in url):
            raise ValueError("OPEN_URL expects one http or https link")
        parsed = urllib.parse.urlsplit(url)
        if parsed.scheme.lower() not in ("http", "https") or not parsed.netloc:
            raise ValueError("OPEN_URL accepts only http and https links")
        return name, url

    if name == "SCROLL" and len(parts) == 2:
        try:
            amount = int(parts[1])
        except ValueError as exc:
            raise ValueError("SCROLL expects an integer wheel amount") from exc
        if amount == 0 or abs(amount) > 12000:
            raise ValueError("SCROLL amount must be between -12000 and 12000")
        return name, amount

    raise ValueError("unsupported or malformed control command")


class WindowsMouseController:
    """Sends validated input to the Windows virtual desktop."""

    _LEFT_DOWN = 0x0002
    _LEFT_UP = 0x0004
    _RIGHT_DOWN = 0x0008
    _RIGHT_UP = 0x0010
    _WHEEL = 0x0800
    _KEYUP = 0x0002
    _KEYEVENTF_UNICODE = 0x0004

    def __init__(self, monitor_index=1):
        if os.name != "nt":
            raise OSError("mouse control is only available on Windows")
        self._user32 = ctypes.windll.user32
        self._pressed_buttons = set()
        self._monitors = []
        self.monitor_index = 1
        self._user32.SendInput.argtypes = (ctypes.c_uint, ctypes.POINTER(_Input), ctypes.c_int)
        self._user32.SendInput.restype = ctypes.c_uint
        self.set_monitor(monitor_index)

    def set_monitor(self, index):
        """Select the monitor that MOUSE_MOVE maps into (1-based, primary is 1)."""
        index = int(index)
        monitors = list_monitor_bounds()
        if monitors:
            self._monitors = monitors
        if self._monitors and not (1 <= index <= len(self._monitors)):
            raise ValueError("monitor index must be between 1 and %d" % len(self._monitors))
        if index < 1:
            raise ValueError("monitor index must be 1 or higher")
        self.monitor_index = index

    def monitor_rect(self):
        if not self._monitors:
            self._monitors = list_monitor_bounds()
        if 1 <= self.monitor_index <= len(self._monitors):
            return self._monitors[self.monitor_index - 1]
        left = self._user32.GetSystemMetrics(76)  # SM_XVIRTUALSCREEN
        top = self._user32.GetSystemMetrics(77)  # SM_YVIRTUALSCREEN
        width = max(1, self._user32.GetSystemMetrics(78))  # SM_CXVIRTUALSCREEN
        height = max(1, self._user32.GetSystemMetrics(79))  # SM_CYVIRTUALSCREEN
        return left, top, left + width, top + height

    def move(self, x, y):
        px, py = map_to_monitor(x, y, self.monitor_rect())
        if not self._user32.SetCursorPos(px, py):
            raise OSError("Windows rejected the cursor position")

    def button_down(self, button):
        self._user32.mouse_event(self._LEFT_DOWN if button == "LEFT" else self._RIGHT_DOWN, 0, 0, 0, 0)
        self._pressed_buttons.add(button)

    def button_up(self, button):
        self._user32.mouse_event(self._LEFT_UP if button == "LEFT" else self._RIGHT_UP, 0, 0, 0, 0)
        self._pressed_buttons.discard(button)

    def release_all(self):
        for button in tuple(self._pressed_buttons):
            self.button_up(button)

    def click(self, button):
        self.button_down(button)
        self.button_up(button)

    def double_click(self):
        self.click("LEFT")
        time.sleep(0.05)
        self.click("LEFT")

    def scroll(self, amount):
        self._user32.mouse_event(self._WHEEL, 0, 0, ctypes.c_uint32(amount).value, 0)

    def key(self, name):
        if name in _SHIFTED_KEYS:
            self._send_keys((0x10, _KEYS[_SHIFTED_KEYS[name]]))
        else:
            self._send_keys((_KEYS[name],))

    def key_combo(self, modifiers, key):
        keys = tuple(_MODIFIERS[name] for name in modifiers)
        if key in _SHIFTED_KEYS:
            keys = keys + (0x10, _KEYS[_SHIFTED_KEYS[key]])
        else:
            keys = keys + (_KEYS[key],)
        self._send_keys(keys)

    def type_text(self, text):
        # Win32 Unicode packets use UTF-16 code units and preserve letter case.
        units = text.encode("utf-16-le")
        count = len(units) // 2
        inputs = (_Input * (count * 2))()
        index = 0
        for offset in range(0, len(units), 2):
            code_unit = units[offset] | (units[offset + 1] << 8)
            inputs[index].type = 1
            inputs[index].ki = _KeyInput(0, code_unit, self._KEYEVENTF_UNICODE, 0, 0)
            index += 1
        for offset in range(len(units) - 2, -1, -2):
            code_unit = units[offset] | (units[offset + 1] << 8)
            inputs[index].type = 1
            inputs[index].ki = _KeyInput(0, code_unit, self._KEYEVENTF_UNICODE | self._KEYUP, 0, 0)
            index += 1
        sent = self._user32.SendInput(len(inputs), inputs, ctypes.sizeof(_Input))
        if sent != len(inputs):
            raise OSError("Windows rejected Unicode text input")

    def _send_keys(self, keys):
        inputs = (_Input * (len(keys) * 2))()
        index = 0
        for key in keys:
            inputs[index].type = 1  # INPUT_KEYBOARD
            inputs[index].ki = _KeyInput(key, 0, 0, 0, 0)
            index += 1
        # Release the main key first, then modifiers in reverse order.
        for key in reversed(keys):
            inputs[index].type = 1
            inputs[index].ki = _KeyInput(key, 0, self._KEYUP, 0, 0)
            index += 1
        sent = self._user32.SendInput(len(inputs), inputs, ctypes.sizeof(_Input))
        if sent != len(inputs):
            raise OSError("Windows rejected keyboard input")


def _open_url(url):
    """Open a validated http(s) link in Windows' default browser."""
    webbrowser.open(url)


def execute_control_command(line, controller):
    """Apply one parsed command to a mouse controller; return an acknowledgement."""
    command = parse_control_command(line)
    name = command[0]
    if name == "MOUSE_MOVE":
        controller.move(command[1], command[2])
    elif name == "MOUSE_DOWN":
        controller.button_down(command[1])
    elif name == "MOUSE_UP":
        controller.button_up(command[1])
    elif name == "CLICK_LEFT":
        controller.click("LEFT")
    elif name == "CLICK_RIGHT":
        controller.click("RIGHT")
    elif name == "DOUBLE_CLICK":
        controller.double_click()
    elif name == "MONITOR":
        controller.set_monitor(command[1])
    elif name == "SCROLL":
        controller.scroll(command[1])
    elif name == "KEY":
        controller.key(command[1])
    elif name == "KEY_COMBO":
        controller.key_combo(command[1], command[2])
    elif name == "TYPE_TEXT":
        controller.type_text(command[1])
    elif name == "OPEN_URL":
        _open_url(command[1])
    return "OK " + name
