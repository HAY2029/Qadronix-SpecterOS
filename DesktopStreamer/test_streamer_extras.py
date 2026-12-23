"""Tests for the latest-frame slot, adaptive quality, discovery and pairing helpers."""

import json
import time
import unittest

from discovery import discovery_payload
from pairing import pairing_qr_text
from streamer import AdaptiveQuality, DesktopStreamer, LatestFrameSlot, build_client_launch_args


class LatestFrameSlotTests(unittest.TestCase):
    def test_only_newest_frame_is_kept(self):
        slot = LatestFrameSlot()
        slot.put("first")
        slot.put("second")
        slot.put("third")
        sequence, frame = slot.take(timeout=0)
        self.assertEqual(frame, "third")
        self.assertEqual(sequence, 3)
        self.assertIsNone(slot.take(timeout=0))

    def test_take_returns_none_after_close(self):
        slot = LatestFrameSlot()
        slot.put("frame")
        slot.close()
        self.assertIsNone(slot.take(timeout=0))
        self.assertFalse(slot.put("late"))

    def test_take_waits_for_a_frame(self):
        slot = LatestFrameSlot()

        def producer():
            time.sleep(0.05)
            slot.put("late frame")

        import threading
        thread = threading.Thread(target=producer, daemon=True)
        thread.start()
        item = slot.take(timeout=1.0)
        self.assertIsNotNone(item)
        self.assertEqual(item[1], "late frame")
        thread.join(1.0)


class AdaptiveQualityTests(unittest.TestCase):
    def test_slow_frames_lower_quality_and_scale_to_half(self):
        adaptive = AdaptiveQuality(period=0.04)
        for _ in range(40):
            adaptive.record_frame_time(0.5)
        self.assertAlmostEqual(adaptive.factor, 0.5)
        self.assertEqual(adaptive.quality(80), 40)
        self.assertAlmostEqual(adaptive.resolution_scale(1.0), 0.5)

    def test_fast_frames_raise_quality_to_full(self):
        adaptive = AdaptiveQuality(period=0.04)
        for _ in range(40):
            adaptive.record_frame_time(0.5)
        for _ in range(40):
            adaptive.record_frame_time(0.001)
        self.assertAlmostEqual(adaptive.factor, 1.0)
        self.assertEqual(adaptive.quality(80), 80)


class DiscoveryAndPairingTests(unittest.TestCase):
    def test_direct_launch_args_explicitly_disable_pairing(self):
        args = build_client_launch_args("192.168.1.20", 7890, 7891, trusted_lan=True)
        self.assertIn("--ei trustedLan 1", args)
        self.assertNotIn("pairingCode", args)

    def test_secure_launch_args_explicitly_enable_pairing(self):
        args = build_client_launch_args(
            "192.168.1.20", 7890, 7891, trusted_lan=False, pairing_code="482731"
        )
        self.assertIn("--ei trustedLan 0", args)
        self.assertIn("--es pairingCode 482731", args)

    def test_secure_launch_args_reject_missing_or_invalid_pairing_code(self):
        for code in ("", "12345", "12ab56"):
            with self.subTest(code=code):
                with self.assertRaises(ValueError):
                    build_client_launch_args(
                        "192.168.1.20", 7890, 7891, trusted_lan=False, pairing_code=code
                    )

    def test_trusted_lan_is_the_default(self):
        streamer = DesktopStreamer(port=7992, control_port=7993)
        self.assertTrue(streamer.get_status()["trusted_lan"])
        self.assertIsNone(streamer.pairing_code)

    def test_trusted_lan_ignores_pairing_code_overrides(self):
        for invalid_override in ("not-a-code", 123456):
            streamer = DesktopStreamer(
                port=7994, control_port=7995, trusted_lan=True, pairing_code=invalid_override
            )
            self.assertTrue(streamer.get_status()["trusted_lan"])
            self.assertIsNone(streamer.pairing_code)

    def test_secure_mode_rejects_non_string_pairing_code(self):
        with self.assertRaises(ValueError):
            DesktopStreamer(trusted_lan=False, pairing_code=123456)

    def test_discovery_payload_has_host_and_ports_but_no_pairing_code(self):
        payload = json.loads(discovery_payload("192.168.1.20", 7890, 7891).decode("utf-8"))
        self.assertEqual(payload["service"], "qadronix-specter")
        self.assertEqual(payload["host"], "192.168.1.20")
        self.assertEqual(payload["port"], 7890)
        self.assertEqual(payload["controlPort"], 7891)
        self.assertNotIn("pairingCode", payload)
        self.assertNotIn("pairing_code", payload)

    def test_pairing_qr_text_has_all_pairing_fields(self):
        payload = json.loads(pairing_qr_text("192.168.1.20", 7890, 7891, "123456"))
        self.assertEqual(payload["host"], "192.168.1.20")
        self.assertEqual(payload["port"], 7890)
        self.assertEqual(payload["controlPort"], 7891)
        self.assertEqual(payload["pairingCode"], "123456")


class MonitorSwitchTests(unittest.TestCase):
    def test_set_monitor_rejects_and_accepts_indexes(self):
        streamer = DesktopStreamer(port=7990, control_port=7991, monitor_index=1, target_fps=10, quality=30, scale=0.5)
        streamer.set_monitor(2)
        self.assertEqual(streamer.get_status()["monitor_index"], 2)
        with self.assertRaises(ValueError):
            streamer.set_monitor(0)


if __name__ == "__main__":
    unittest.main(verbosity=2)
