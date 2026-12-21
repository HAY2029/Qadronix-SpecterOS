"""Pairing QR text for the Desktop Streamer UI.

This text goes only into the QR image shown in the window and copied to the
clipboard on request. It is never written to a log file or printed.
"""

import json


def pairing_qr_text(host, port, control_port, pairing_code):
    """Return the pairing details encoded in the QR code."""
    return json.dumps(
        {
            "service": "qadronix-specter",
            "host": str(host),
            "port": int(port),
            "controlPort": int(control_port),
            "pairingCode": str(pairing_code),
        },
        separators=(",", ":"),
    )
