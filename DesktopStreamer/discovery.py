"""LAN discovery broadcast for CardboardXR Desktop Streamer.

The broadcaster sends a small UDP packet to port 7892 on the local network so a
future Unity client can find the PC without typing an IP address. The pairing
code is never included in the broadcast.
"""

import json
import socket
import threading

DISCOVERY_PORT = 7892
BROADCAST_INTERVAL = 2.0
SERVICE_NAME = "qadronix-specter"


def discovery_payload(host, port, control_port, name="Qadronix-SpecterOS"):
    """Return the UDP discovery packet as JSON bytes. Never contains the pairing code."""
    return json.dumps(
        {
            "service": SERVICE_NAME,
            "version": 1,
            "name": name,
            "host": str(host),
            "port": int(port),
            "controlPort": int(control_port),
        },
        separators=(",", ":"),
    ).encode("utf-8")


class DiscoveryBroadcaster:
    """Periodically broadcasts the streamer's host and ports on the LAN."""

    def __init__(
        self,
        host,
        port,
        control_port,
        discovery_port=DISCOVERY_PORT,
        interval=BROADCAST_INTERVAL,
        name="Qadronix-SpecterOS",
    ):
        self.host = str(host)
        self.port = int(port)
        self.control_port = int(control_port)
        self.discovery_port = int(discovery_port)
        self.interval = max(0.2, float(interval))
        self.name = name
        self._stop_event = threading.Event()
        self._thread = None

    def start(self):
        if self._thread is not None and self._thread.is_alive():
            return
        self._stop_event.clear()
        self._thread = threading.Thread(
            target=self._run, name="CardboardXR-Discovery", daemon=True
        )
        self._thread.start()

    def stop(self, timeout=2.0):
        self._stop_event.set()
        thread = self._thread
        if thread is not None and thread is not threading.current_thread():
            thread.join(timeout)
        self._thread = None

    def _run(self):
        payload = discovery_payload(self.host, self.port, self.control_port, self.name)
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
            while not self._stop_event.is_set():
                try:
                    sock.sendto(payload, ("255.255.255.255", self.discovery_port))
                except OSError:
                    pass
                if self._stop_event.wait(self.interval):
                    break
        finally:
            try:
                sock.close()
            except OSError:
                pass
