"""Tests for the phone uploads (screen recordings and session.log) and LAN Trusted Mode."""

import socket
import tempfile
import time
import unittest
from unittest.mock import patch

from streamer import DesktopStreamer
from test_protocol import free_port, recv_control_line
from uploads import (
    MAX_LOG_BYTES,
    is_log_safe,
    log_unsafe_reason,
    parse_upload_command,
    read_exact,
    unique_path,
    validate_recording_name,
    write_atomic,
)


class UploadProtocolTests(unittest.TestCase):
    def test_recording_command_parsing(self):
        self.assertEqual(parse_upload_command("UPLOAD_RECORDING qadronix-20261222-101500.mp4 1234"),
                         ("UPLOAD_RECORDING", "qadronix-20261222-101500.mp4", 1234))
        self.assertEqual(parse_upload_command("UPLOAD_LOG 99"), ("UPLOAD_LOG", 99))

    def test_recording_names_must_be_safe_mp4(self):
        for name in ("clip.mp4", "qadronix-20261222-101500.mp4", "A_b-1.mp4"):
            self.assertEqual(validate_recording_name(name), name)
        for name in ("", "../clip.mp4", "a/b.mp4", "a\\b.mp4", ".hidden.mp4", "clip.mov",
                     "clip.mp4.exe", "clip name.mp4", "clip.mp4\n", "x" * 81 + ".mp4", "-clip.mp4"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                validate_recording_name(name)

    def test_bad_upload_commands_are_rejected(self):
        for line in ("", "UPLOAD_RECORDING", "UPLOAD_RECORDING clip.mp4", "UPLOAD_RECORDING clip.mp4 0",
                     "UPLOAD_RECORDING clip.mp4 -5", "UPLOAD_RECORDING clip.mp4 abc",
                     "UPLOAD_RECORDING clip.mp4 999999999999", "UPLOAD_LOG", "UPLOAD_LOG 0",
                     "UPLOAD_LOG " + str(MAX_LOG_BYTES + 1), "UPLOAD_OTHER 1", "UPLOAD_RECORDING clip.mp4 5 6"):
            with self.subTest(line=line), self.assertRaises(ValueError):
                parse_upload_command(line)

    def test_session_log_secret_check_rejects_keys_and_pairing_codes(self):
        safe = "10:15:00.123 Log [Room] Setup step 1: scan the room\n10:15:01.000 Log [AI] Done in 712 ms\n"
        self.assertTrue(is_log_safe(safe, "482731"))
        self.assertIsNone(log_unsafe_reason(safe))
        unsafe = [
            "x gsk_abcdefghijklmnopqrstuvwxyz0123456789",
            "GROQ_API_KEY=abc",
            "Authorization: Bearer abc.def",
            "token ghp_abcdefgh12345678",
            "-----BEGIN RSA PRIVATE KEY-----",
            "password hunter2",
            "PAIR 482731",
            "code 482731 to pair",
            "bad \x00 byte",
        ]
        for text in unsafe:
            with self.subTest(text=text):
                self.assertIsNotNone(log_unsafe_reason(text, "482731"))
        self.assertIsNotNone(log_unsafe_reason("x" * (MAX_LOG_BYTES + 1)))
        self.assertIsNone(log_unsafe_reason("id 14827310 is not the code", "482731"))

    def test_read_exact_uses_buffered_bytes_first(self):
        class FakeSocket:
            def __init__(self, chunks):
                self.chunks = list(chunks)

            def recv(self, count):
                return self.chunks.pop(0)[:count] if self.chunks else b""

        data, rest = read_exact(FakeSocket([b"de"]), 5, leftover=b"abc")
        self.assertEqual(data, b"abcde")
        self.assertEqual(rest, b"")
        data, rest = read_exact(FakeSocket([b"de"]), 4, leftover=b"abcdef")
        self.assertEqual(data, b"abcd")
        self.assertEqual(rest, b"ef")
        with self.assertRaises(ValueError):
            read_exact(FakeSocket([b"ab"]), 5)

    def test_unique_path_and_atomic_write(self):
        with tempfile.TemporaryDirectory() as folder:
            first = unique_path(folder, "clip.mp4")
            write_atomic(first, b"one")
            second = unique_path(folder, "clip.mp4")
            write_atomic(second, b"two")
            self.assertEqual(first.name, "clip.mp4")
            self.assertEqual(second.name, "clip-1.mp4")
            self.assertEqual(first.read_bytes(), b"one")
            self.assertEqual(second.read_bytes(), b"two")


class ControlUploadTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.port = free_port()
        self.control_port = free_port()
        while self.control_port == self.port:
            self.control_port = free_port()
        class FakeController:
            def __init__(self):
                self.clicks = []

            def release_all(self): pass
            def click(self, button): self.clicks.append(button)

        self.fake = FakeController()
        self.streamer = DesktopStreamer(
            port=self.port, control_port=self.control_port, monitor_index=1,
            target_fps=10, quality=30, scale=0.5, pairing_code="482731",
            recordings_dir=self.folder.name, trusted_lan=False,
        )

    def tearDown(self):
        self.streamer.stop()

    def _start_control(self):
        self.streamer.start()
        deadline = time.time() + 5
        while time.time() < deadline:
            state = self.streamer.get_status()["control_state"]
            if state == "waiting":
                return
            if state == "error":
                self.fail("control server failed: " + str(self.streamer.get_status()["control_error"]))
            time.sleep(0.02)
        self.fail("control server did not start")

    def _connect_paired(self):
        client = socket.create_connection(("127.0.0.1", self.control_port), timeout=3)
        client.settimeout(5)
        client.sendall(b"PAIR " + self.streamer.pairing_code.encode("ascii") + b"\n")
        self.assertEqual(recv_control_line(client), b"OK PAIRED")
        return client

    def test_recording_upload_is_saved_and_commands_still_work(self):
        with patch("streamer.WindowsMouseController", return_value=self.fake):
            self._start_control()
            with self._connect_paired() as client:
                payload = b"\x00\x00\x00\x18ftypmp42" + bytes(range(256)) * 8
                client.sendall(b"UPLOAD_RECORDING qadronix-test.mp4 " + str(len(payload)).encode("ascii") + b"\n")
                self.assertEqual(recv_control_line(client), b"READY")
                client.sendall(payload)
                self.assertEqual(recv_control_line(client),
                                 b"OK UPLOAD_RECORDING qadronix-test.mp4 " + str(len(payload)).encode("ascii"))
                with open(self.folder.name + "/qadronix-test.mp4", "rb") as handle:
                    self.assertEqual(handle.read(), payload)
                # The paired connection stays usable after the upload.
                client.sendall(b"UPLOAD_RECORDING qadronix-test.mp4 " + str(len(payload)).encode("ascii") + b"\n")
                self.assertEqual(recv_control_line(client), b"READY")
                client.sendall(payload)
                self.assertEqual(recv_control_line(client),
                                 b"OK UPLOAD_RECORDING qadronix-test-1.mp4 " + str(len(payload)).encode("ascii"))

    def test_trusted_mode_accepts_upload_without_pairing(self):
        self.streamer.trusted_lan = True  # Explicit opt-in for this compatibility test.
        self.assertTrue(self.streamer.get_status()["trusted_lan"])
        with patch("streamer.WindowsMouseController", return_value=self.fake):
            self._start_control()
            with socket.create_connection(("127.0.0.1", self.control_port), timeout=3) as client:
                client.settimeout(5)
                good = b"10:15:00.123 Log [Room] Setup finished\n"
                client.sendall(b"UPLOAD_LOG " + str(len(good)).encode("ascii") + b"\n")
                self.assertEqual(recv_control_line(client), b"READY")
                client.sendall(good)
                self.assertEqual(recv_control_line(client),
                                 b"OK UPLOAD_LOG session.log " + str(len(good)).encode("ascii"))
            self.assertEqual(self.folder_contents(), ["session.log"])

    def test_trusted_mode_accepts_commands_open_url_and_pair_line(self):
        self.streamer.trusted_lan = True  # Explicit opt-in for this compatibility test.
        opened = []
        with patch("streamer.WindowsMouseController", return_value=self.fake), \
                patch("control._open_url", opened.append):
            self._start_control()
            with socket.create_connection(("127.0.0.1", self.control_port), timeout=3) as client:
                client.settimeout(3)
                client.sendall(b"CLICK_LEFT\n")
                self.assertEqual(recv_control_line(client), b"OK CLICK_LEFT")
                client.sendall(b"OPEN_URL https://easyeda.com/editor\n")
                self.assertEqual(recv_control_line(client), b"OK OPEN_URL")
                client.sendall(b"PAIR TRUSTED\n")
                self.assertEqual(recv_control_line(client), b"OK PAIRED")
                client.sendall(b"CLICK_RIGHT\n")
                self.assertEqual(recv_control_line(client), b"OK CLICK_RIGHT")
            self.assertEqual(opened, ["https://easyeda.com/editor"])
            self.assertEqual(self.fake.clicks, ["LEFT", "RIGHT"])

    def test_pairing_is_still_required_when_trusted_lan_is_off(self):
        strict_control_port = free_port()
        while strict_control_port in (self.port, self.control_port):
            strict_control_port = free_port()
        strict = DesktopStreamer(
            port=self.port, control_port=strict_control_port, monitor_index=1,
            target_fps=10, quality=30, scale=0.5, pairing_code="482731",
            recordings_dir=self.folder.name, trusted_lan=False,
        )
        self.addCleanup(strict.stop)
        self.assertFalse(strict.get_status()["trusted_lan"])
        with patch("streamer.WindowsMouseController", return_value=self.fake):
            strict.start()
            deadline = time.time() + 5
            while time.time() < deadline:
                state = strict.get_status()["control_state"]
                if state == "waiting":
                    break
                if state == "error":
                    self.fail("control server failed: " + str(strict.get_status()["control_error"]))
                time.sleep(0.02)
            with socket.create_connection(("127.0.0.1", strict_control_port), timeout=3) as client:
                client.settimeout(3)
                client.sendall(b"UPLOAD_LOG 2\n")
                self.assertEqual(recv_control_line(client), b"ERR pairing rejected")
            self.assertEqual(self.folder_contents(), [])

    def folder_contents(self):
        import os
        return os.listdir(self.folder.name)

    def test_safe_session_log_is_saved_and_secret_log_is_refused(self):
        with patch("streamer.WindowsMouseController", return_value=self.fake):
            self._start_control()
            with self._connect_paired() as client:
                good = b"10:15:00.123 Log [Room] Setup finished\n"
                client.sendall(b"UPLOAD_LOG " + str(len(good)).encode("ascii") + b"\n")
                self.assertEqual(recv_control_line(client), b"READY")
                client.sendall(good)
                self.assertEqual(recv_control_line(client),
                                 b"OK UPLOAD_LOG session.log " + str(len(good)).encode("ascii"))
                with open(self.folder.name + "/session.log", "rb") as handle:
                    self.assertEqual(handle.read(), good)

                bad = b"key gsk_abcdefghijklmnopqrstuvwxyz\n"
                client.sendall(b"UPLOAD_LOG " + str(len(bad)).encode("ascii") + b"\n")
                self.assertEqual(recv_control_line(client), b"READY")
                client.sendall(bad)
                self.assertEqual(recv_control_line(client), b"ERR log rejected: api key")
                self.assertEqual(self.folder_contents(), ["session.log"])

    def test_bad_filename_upload_is_refused(self):
        with patch("streamer.WindowsMouseController", return_value=self.fake):
            self._start_control()
            with self._connect_paired() as client:
                client.sendall(b"UPLOAD_RECORDING ../evil.mp4 4\n")
                self.assertTrue(recv_control_line(client).startswith(b"ERR "))
                self.assertEqual(self.folder_contents(), [])


if __name__ == "__main__":
    unittest.main(verbosity=2)
