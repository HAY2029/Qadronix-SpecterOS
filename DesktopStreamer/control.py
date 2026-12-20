"""Validated mouse-control commands and their Windows input implementation."""

import ctypes
import math
import os
import time


def parse_control_command(line):
    """Parse one newline-delimited command into a normalized operation tuple."""
    if not isinstance(line, str):
        raise ValueError("command must be text")
    parts = line.strip().upper().split()
    if not parts:
        raise ValueError("command is empty")

    name = parts[0]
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

    def __init__(self):
        if os.name != "nt":
            raise OSError("mouse control is only available on Windows")
        self._user32 = ctypes.windll.user32

    def move(self, x, y):
        left = self._user32.GetSystemMetrics(76)  # SM_XVIRTUALSCREEN
        top = self._user32.GetSystemMetrics(77)  # SM_YVIRTUALSCREEN
        width = max(1, self._user32.GetSystemMetrics(78))  # SM_CXVIRTUALSCREEN
        height = max(1, self._user32.GetSystemMetrics(79))  # SM_CYVIRTUALSCREEN
        px = left + round(x * (width - 1))
        py = top + round(y * (height - 1))
        if not self._user32.SetCursorPos(px, py):
            raise OSError("Windows rejected the cursor position")

    def button_down(self, button):
        self._user32.mouse_event(self._LEFT_DOWN if button == "LEFT" else self._RIGHT_DOWN, 0, 0, 0, 0)

    def button_up(self, button):
        self._user32.mouse_event(self._LEFT_UP if button == "LEFT" else self._RIGHT_UP, 0, 0, 0, 0)

    def click(self, button):
        self.button_down(button)
        self.button_up(button)

    def double_click(self):
        self.click("LEFT")
        time.sleep(0.05)
        self.click("LEFT")

    def scroll(self, amount):
        self._user32.mouse_event(self._WHEEL, 0, 0, ctypes.c_uint32(amount).value, 0)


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
    elif name == "SCROLL":
        controller.scroll(command[1])
    return "OK " + name
