"""Phone uploads over the paired control channel: screen recordings and session.log.

Protocol (after the normal PAIR handshake, one command per line):
    UPLOAD_RECORDING <filename> <size>\\n  -> READY\\n, then <size> raw bytes
                                           -> OK UPLOAD_RECORDING <saved> <size>\\n
    UPLOAD_LOG <size>\\n                    -> READY\\n, then <size> raw bytes
                                           -> OK UPLOAD_LOG <saved> <size>\\n
Any failure answers "ERR <reason>\\n" and writes nothing. Uploads land in the
recordings/ folder beside this file (git-ignored). A session log is accepted
only when log_unsafe_reason finds no API key, token, password, private key,
pairing line or the six-digit pairing code; it is checked here again even
though the phone checks it first.
"""

import os
import re
from pathlib import Path

MAX_RECORDING_BYTES = 512 * 1024 * 1024
MAX_LOG_BYTES = 512 * 1024
MAX_FILENAME_LENGTH = 80

_SAFE_FILENAME = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]*$")
_SECRET_WORD = re.compile(r"\b(?:groq_api_key|api[_-]?key|apikey|access[_-]?token|password|secret)\b", re.I)
_AUTH = re.compile(r"\bauthorization\s*:|\bbearer\s+\S+", re.I)
_TOKEN = re.compile(r"\b(?:ghp_|gho_|ghs_|github_pat_|xox[baprs]-)[A-Za-z0-9_\-]{8,}", re.I)
_PRIVATE_KEY = re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----")
_PAIR_LINE = re.compile(r"\bPAIR\s+\d{6}\b", re.I)


def validate_recording_name(filename):
    """Return filename when it is a safe MP4 name, else raise ValueError."""
    if not isinstance(filename, str) or not filename:
        raise ValueError("missing filename")
    if (len(filename) > MAX_FILENAME_LENGTH or ".." in filename
            or not _SAFE_FILENAME.match(filename) or not filename.lower().endswith(".mp4")):
        raise ValueError("unsafe filename")
    return filename


def _parse_size(text, limit):
    if not isinstance(text, str) or not text.isascii() or not text.isdigit():
        raise ValueError("invalid upload size")
    value = int(text)
    if value <= 0 or value > limit:
        raise ValueError("upload size out of range")
    return value


def parse_upload_command(line):
    """Parse one upload command line. Returns (name, filename, size) or (name, size)."""
    parts = line.strip().split()
    if not parts:
        raise ValueError("empty upload command")
    name = parts[0]
    if name == "UPLOAD_RECORDING":
        if len(parts) != 3:
            raise ValueError("UPLOAD_RECORDING needs a filename and a size")
        return (name, validate_recording_name(parts[1]), _parse_size(parts[2], MAX_RECORDING_BYTES))
    if name == "UPLOAD_LOG":
        if len(parts) != 2:
            raise ValueError("UPLOAD_LOG needs a size")
        return (name, _parse_size(parts[1], MAX_LOG_BYTES))
    raise ValueError("unknown upload command")


def log_unsafe_reason(text, pairing_code=None):
    """Return a short reason when the session log must not be sent, else None."""
    if not isinstance(text, str):
        return "log is not text"
    try:
        encoded = text.encode("utf-8")
    except UnicodeEncodeError:
        return "log is not valid UTF-8"
    if len(encoded) > MAX_LOG_BYTES:
        return "log too large"
    for character in text:
        code = ord(character)
        if character in "\n\r\t":
            continue
        if code < 32 or code == 127:
            return "control characters"
    if "gsk_" in text.lower():
        return "api key"
    if _PRIVATE_KEY.search(text):
        return "private key"
    if _SECRET_WORD.search(text):
        return "secret word"
    if _AUTH.search(text):
        return "authorization header"
    if _TOKEN.search(text):
        return "token"
    if _PAIR_LINE.search(text):
        return "pairing line"
    if pairing_code and re.search(r"(?<!\d)" + re.escape(pairing_code) + r"(?!\d)", text):
        return "pairing code"
    return None


def is_log_safe(text, pairing_code=None):
    """True when log_unsafe_reason accepts the session log."""
    return log_unsafe_reason(text, pairing_code) is None


def read_exact(client, size, leftover=b""):
    """Read exactly size bytes from client, taking buffered bytes first.

    Returns (data, remaining_buffered_bytes). Raises ValueError when the
    connection ends before size bytes arrived.
    """
    data = bytearray()
    if leftover:
        take = leftover[:size]
        data.extend(take)
        leftover = leftover[len(take):]
    while len(data) < size:
        block = client.recv(min(65536, size - len(data)))
        if not block:
            raise ValueError("upload ended early")
        data.extend(block)
    return bytes(data), leftover


def default_recordings_dir():
    """The folder beside this file where phone uploads are saved."""
    return Path(__file__).resolve().parent / "recordings"


def unique_path(directory, filename):
    """A free path for filename inside directory (adds -1, -2 ... on a clash)."""
    folder = Path(directory)
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / filename
    if not target.exists():
        return target
    stem, suffix = target.stem, target.suffix
    for number in range(1, 1000):
        candidate = folder / ("%s-%d%s" % (stem, number, suffix))
        if not candidate.exists():
            return candidate
    raise OSError("no free file name")


def write_atomic(path, data):
    """Write data to path through a temporary file so a failed save leaves no half file."""
    path = Path(path)
    temp = path.with_name(path.name + ".part")
    with open(temp, "wb") as handle:
        handle.write(data)
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(temp, path)
