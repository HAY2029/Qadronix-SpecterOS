"""Tests for the CardboardXR framing module and the loopback stream."""

import socket
import struct
import threading
import time
import unittest

from protocol import MAX_FRAME_SIZE, decode_frame_header, encode_frame
from streamer import DesktopStreamer

# Smallest valid JPEG-like payload (starts with SOI, ends with EOI).
FAKE_JPEG = b"\xff\xd8\xff\xe0" + b"\x00" * 16 + b"\xff\xd9"


def recv_exact(sock, count):
    data = bytearray()
    while len(data) < count:
        chunk = sock.recv(count - len(data))
        if not chunk:
            raise ConnectionError("connection closed early")
        data.extend(chunk)
    return bytes(data)


def recv_frame(sock):
    header = recv_exact(sock, 4)
    size = decode_frame_header(header)
    payload = recv_exact(sock, size)
    return header, payload


def free_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class FramingTests(unittest.TestCase):
    def test_encode_layout(self):
        frame = encode_frame(FAKE_JPEG)
        self.assertEqual(len(frame), 4 + len(FAKE_JPEG))
        self.assertEqual(frame[:4], struct.pack(">I", len(FAKE_JPEG)))
        self.assertEqual(frame[4:], FAKE_JPEG)

    def test_big_endian_byte_order(self):
        # Payload length 0x00010203 = 66051 proves Big-Endian byte order.
        length = 0x00010203
        frame = encode_frame(b"\x00" * length)
        self.assertEqual(frame[:4], b"\x00\x01\x02\x03")
        self.assertEqual(struct.unpack(">I", frame[:4])[0], length)
        self.assertEqual(decode_frame_header(frame[:4]), length)

    def test_round_trip(self):
        for size in (1, 255, 4096, 65535):
            payload = bytes(range(256)) * (size // 256) + b"\xaa" * (size % 256)
            frame = encode_frame(payload)
            self.assertEqual(decode_frame_header(frame[:4]), size)
            self.assertEqual(frame[4:], payload)

    def test_zero_length_rejected(self):
        with self.assertRaises(ValueError):
            encode_frame(b"")
        with self.assertRaises(ValueError):
            decode_frame_header(b"\x00\x00\x00\x00")

    def test_oversized_rejected(self):
        with self.assertRaises(ValueError):
            encode_frame(b"\x00" * (MAX_FRAME_SIZE + 1))
        with self.assertRaises(ValueError):
            decode_frame_header(struct.pack(">I", MAX_FRAME_SIZE + 1))
        with self.assertRaises(ValueError):
            decode_frame_header(struct.pack(">I", 0xFFFFFFFF))

    def test_max_size_accepted(self):
        header = struct.pack(">I", MAX_FRAME_SIZE)
        self.assertEqual(decode_frame_header(header), MAX_FRAME_SIZE)
        frame = encode_frame(b"\x00" * MAX_FRAME_SIZE)
        self.assertEqual(len(frame), 4 + MAX_FRAME_SIZE)

    def test_bad_header_length_rejected(self):
        for bad in (b"", b"\x00\x00\x00", b"\x00\x00\x00\x01\x00"):
            with self.assertRaises(ValueError):
                decode_frame_header(bad)


class LoopbackStreamTests(unittest.TestCase):
    def setUp(self):
        self.port = free_port()
        self.control_port = free_port()
        while self.control_port == self.port:
            self.control_port = free_port()
        self.streamer = DesktopStreamer(
            port=self.port, control_port=self.control_port, monitor_index=1,
            target_fps=30, quality=60, scale=0.5,
        )

    def tearDown(self):
        self.streamer.stop()
        self.assertFalse(self.streamer.is_running)

    def test_two_real_frames_and_reconnect(self):
        self.streamer.start()
        # Wait until the server is listening.
        deadline = time.time() + 10
        client = None
        while time.time() < deadline:
            status = self.streamer.get_status()
            if status["state"] == "error":
                self.fail("streamer failed to start: %s" % status["error"])
            try:
                client = socket.create_connection(
                    ("127.0.0.1", self.port), timeout=10
                )
                break
            except OSError:
                time.sleep(0.1)
        self.assertIsNotNone(client, "could not connect to streamer")
        client.settimeout(10)
        try:
            for number in range(2):
                header, payload = recv_frame(client)
                self.assertEqual(header, struct.pack(">I", len(payload)))
                self.assertGreater(len(payload), 0)
                self.assertLessEqual(len(payload), MAX_FRAME_SIZE)
                self.assertEqual(payload[:2], b"\xff\xd8",
                                 "frame %d is not a JPEG" % number)
                self.assertEqual(payload[-2:], b"\xff\xd9",
                                 "frame %d is truncated" % number)
        finally:
            client.close()

        # After disconnect the server must accept a new client.
        deadline = time.time() + 5
        second = None
        while time.time() < deadline:
            try:
                second = socket.create_connection(
                    ("127.0.0.1", self.port), timeout=5
                )
                break
            except OSError:
                time.sleep(0.1)
        self.assertIsNotNone(second, "server did not accept a new client")
        second.settimeout(10)
        try:
            header, payload = recv_frame(second)
            self.assertEqual(header, struct.pack(">I", len(payload)))
            self.assertEqual(payload[:2], b"\xff\xd8")
        finally:
            second.close()

        self.streamer.stop()
        self.assertFalse(self.streamer.is_running)
        self.assertEqual(self.streamer.state, "stopped")
        self.assertIsNone(self.streamer.client_ip)

    def test_start_stop_cycles(self):
        for _ in range(2):
            self.streamer.start()
            time.sleep(0.2)
            self.assertTrue(self.streamer.is_running)
            self.streamer.stop()
            self.assertFalse(self.streamer.is_running)
            self.assertEqual(self.streamer.state, "stopped")

    def test_threads_do_not_leak(self):
        before = threading.active_count()
        self.streamer.start()
        time.sleep(0.2)
        self.streamer.stop()
        time.sleep(0.1)
        self.assertLessEqual(threading.active_count(), before)


if __name__ == "__main__":
    unittest.main(verbosity=2)
