"""Tests for the newline-delimited remote mouse-control protocol."""

import unittest

from control import (
    TRUSTED_PAIR_LINE,
    execute_control_command,
    generate_pairing_code,
    map_to_monitor,
    parse_control_command,
    validate_pairing_line,
    validate_trusted_pair_line,
)


class ControlProtocolTests(unittest.TestCase):
    def test_pairing_code_is_six_digits_and_pair_line_is_exact(self):
        code = generate_pairing_code()
        self.assertEqual(len(code), 6)
        self.assertTrue(code.isascii() and code.isdigit())
        self.assertTrue(validate_pairing_line("PAIR " + code + "\n", code))
        self.assertFalse(validate_pairing_line("PAIR 000000\n", code))
        self.assertFalse(validate_pairing_line("CLICK_LEFT\n", code))
        self.assertFalse(validate_pairing_line("PAIR １２３４５６\n", code))

    def test_trusted_mode_pair_lines_need_no_code(self):
        self.assertEqual(TRUSTED_PAIR_LINE, "PAIR TRUSTED")
        self.assertTrue(validate_trusted_pair_line(TRUSTED_PAIR_LINE + "\n"))
        self.assertTrue(validate_trusted_pair_line("PAIR 123456"))
        self.assertFalse(validate_trusted_pair_line("CLICK_LEFT"))
        self.assertFalse(validate_trusted_pair_line("PAIR " + "x" * 80))
        self.assertFalse(validate_trusted_pair_line(""))
        self.assertFalse(validate_trusted_pair_line(None))

    def test_normalized_move(self):
        self.assertEqual(parse_control_command("MOUSE_MOVE 0.25 0.75\n"), ("MOUSE_MOVE", 0.25, 0.75))

    def test_default_and_explicit_mouse_buttons(self):
        self.assertEqual(parse_control_command("MOUSE_DOWN"), ("MOUSE_DOWN", "LEFT"))
        self.assertEqual(parse_control_command("MOUSE_UP right"), ("MOUSE_UP", "RIGHT"))

    def test_click_and_scroll_commands(self):
        self.assertEqual(parse_control_command("CLICK_LEFT"), ("CLICK_LEFT",))
        self.assertEqual(parse_control_command("CLICK_RIGHT"), ("CLICK_RIGHT",))
        self.assertEqual(parse_control_command("DOUBLE_CLICK"), ("DOUBLE_CLICK",))
        self.assertEqual(parse_control_command("SCROLL -120"), ("SCROLL", -120))

    def test_key_and_combo_commands(self):
        self.assertEqual(parse_control_command("KEY esc"), ("KEY", "ESC"))
        self.assertEqual(parse_control_command("KEY backspace"), ("KEY", "BACKSPACE"))
        self.assertEqual(parse_control_command("KEY enter"), ("KEY", "ENTER"))
        self.assertEqual(parse_control_command("KEY 7"), ("KEY", "7"))
        self.assertEqual(parse_control_command("TYPE_TEXT Hello World"), ("TYPE_TEXT", "Hello World"))
        self.assertEqual(parse_control_command("TYPE_TEXT Café 123"), ("TYPE_TEXT", "Café 123"))
        self.assertEqual(parse_control_command("TYPE_TEXT  "), ("TYPE_TEXT", " "))
        self.assertEqual(parse_control_command("KEY_COMBO alt+tab"), ("KEY_COMBO", ("ALT",), "TAB"))
        self.assertEqual(parse_control_command("KEY_COMBO ctrl+shift+c"),
                         ("KEY_COMBO", ("CTRL", "SHIFT"), "C"))
        for key in ("F1", "F5", "F12", "DELETE", "HOME", "END", "PGUP", "PGDN",
                    ":", ";", ",", ".", "/", "!", "?", "-", "_", "=", "+"):
            with self.subTest(key=key):
                self.assertEqual(parse_control_command("KEY " + key), ("KEY", key))

    def test_unsupported_key_commands_are_rejected(self):
        for command in ("KEY aaaa", "KEY_COMBO alt+unknown", "KEY_COMBO ctrl+ctrl+c", "KEY_COMBO tab",
                        "TYPE_TEXT bad\ninput"):
            with self.subTest(command=command), self.assertRaises(ValueError):
                parse_control_command(command)

    def test_invalid_coordinates_and_commands_are_rejected(self):
        for command in ("MOUSE_MOVE -0.1 0.5", "MOUSE_MOVE 0.5 1.1", "MOUSE_MOVE nan 0", "CLICK_MIDDLE", "SCROLL 0",
                        "MONITOR 0", "MONITOR abc", "MONITOR"):
            with self.subTest(command=command), self.assertRaises(ValueError):
                parse_control_command(command)

    def test_monitor_command_and_switching(self):
        self.assertEqual(parse_control_command("MONITOR 2"), ("MONITOR", 2))

        class FakeMouse:
            def __init__(self):
                self.monitor = 1

            def set_monitor(self, index): self.monitor = index

        mouse = FakeMouse()
        self.assertEqual(execute_control_command("MONITOR 3", mouse), "OK MONITOR")
        self.assertEqual(mouse.monitor, 3)

    def test_move_maps_into_selected_monitor_only(self):
        rect = (100, 50, 2020, 1130)  # 1920x1080 monitor offset on the virtual desktop
        self.assertEqual(map_to_monitor(0.0, 0.0, rect), (100, 50))
        self.assertEqual(map_to_monitor(1.0, 1.0, rect), (2019, 1129))
        self.assertEqual(map_to_monitor(0.5, 0.5, rect), (1060, 590))

    def test_open_url_accepts_only_http_links(self):
        self.assertEqual(parse_control_command("OPEN_URL https://easyeda.com/editor"),
                         ("OPEN_URL", "https://easyeda.com/editor"))
        self.assertEqual(parse_control_command("OPEN_URL http://192.168.1.18:8080/Page?q=A"),
                         ("OPEN_URL", "http://192.168.1.18:8080/Page?q=A"))
        for bad in ("OPEN_URL", "OPEN_URL file:///C:/Windows", "OPEN_URL javascript:alert(1)",
                    "OPEN_URL https://a b", "OPEN_URL ftp://host/x",
                    "OPEN_URL https://a.com/" + "x" * 600):
            with self.assertRaises(ValueError, msg=bad):
                parse_control_command(bad)

    def test_open_url_dispatches_to_browser(self):
        import control
        opened = []
        original = control._open_url
        control._open_url = opened.append
        try:
            self.assertEqual(execute_control_command("OPEN_URL https://easyeda.com/editor", None), "OK OPEN_URL")
        finally:
            control._open_url = original
        self.assertEqual(opened, ["https://easyeda.com/editor"])

    def test_commands_dispatch_to_controller(self):
        class FakeMouse:
            def __init__(self):
                self.calls = []

            def move(self, x, y): self.calls.append(("move", x, y))
            def button_down(self, button): self.calls.append(("down", button))
            def button_up(self, button): self.calls.append(("up", button))
            def click(self, button): self.calls.append(("click", button))
            def double_click(self): self.calls.append(("double",))
            def scroll(self, amount): self.calls.append(("scroll", amount))
            def key(self, name): self.calls.append(("key", name))
            def key_combo(self, modifiers, key): self.calls.append(("combo", modifiers, key))
            def type_text(self, text): self.calls.append(("text", text))

        mouse = FakeMouse()
        self.assertEqual(execute_control_command("MOUSE_MOVE 0.2 0.3", mouse), "OK MOUSE_MOVE")
        execute_control_command("MOUSE_DOWN RIGHT", mouse)
        execute_control_command("MOUSE_UP RIGHT", mouse)
        execute_control_command("CLICK_LEFT", mouse)
        execute_control_command("CLICK_RIGHT", mouse)
        execute_control_command("DOUBLE_CLICK", mouse)
        execute_control_command("SCROLL 120", mouse)
        execute_control_command("KEY esc", mouse)
        execute_control_command("KEY 7", mouse)
        execute_control_command("KEY_COMBO win+d", mouse)
        execute_control_command("TYPE_TEXT Hello", mouse)
        self.assertEqual(mouse.calls, [
            ("move", 0.2, 0.3), ("down", "RIGHT"), ("up", "RIGHT"),
            ("click", "LEFT"), ("click", "RIGHT"), ("double",), ("scroll", 120),
            ("key", "ESC"), ("key", "7"), ("combo", ("WIN",), "D"), ("text", "Hello"),
        ])


if __name__ == "__main__":
    unittest.main(verbosity=2)
