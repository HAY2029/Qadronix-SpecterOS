"""Wire framing for CardboardXR Desktop Streamer.

Frame layout (Big-Endian):
    4-byte unsigned integer length prefix  -> struct.pack(">I", len(jpeg_bytes))
    raw JPEG bytes

This module has no GUI or socket dependencies.
"""

import struct

MAX_FRAME_SIZE = 16 * 1024 * 1024  # 16 MB
HEADER_SIZE = 4
_HEADER_FORMAT = ">I"  # Big-Endian unsigned 32-bit integer


def encode_frame(jpeg_bytes: bytes) -> bytes:
    """Return header + payload for one frame.

    Raises ValueError for an empty frame or a frame larger than MAX_FRAME_SIZE.
    """
    if not isinstance(jpeg_bytes, (bytes, bytearray, memoryview)):
        raise TypeError("jpeg_bytes must be bytes-like")
    size = len(jpeg_bytes)
    if size == 0:
        raise ValueError("frame is empty")
    if size > MAX_FRAME_SIZE:
        raise ValueError(
            "frame too large: %d bytes (max %d)" % (size, MAX_FRAME_SIZE)
        )
    return struct.pack(_HEADER_FORMAT, size) + bytes(jpeg_bytes)


def decode_frame_header(header: bytes) -> int:
    """Return the payload length from a 4-byte Big-Endian header.

    Raises ValueError for a wrong header size, a zero length, or a length
    larger than MAX_FRAME_SIZE.
    """
    if not isinstance(header, (bytes, bytearray, memoryview)):
        raise TypeError("header must be bytes-like")
    if len(header) != HEADER_SIZE:
        raise ValueError("header must be exactly %d bytes" % HEADER_SIZE)
    (size,) = struct.unpack(_HEADER_FORMAT, bytes(header))
    if size == 0:
        raise ValueError("frame length is zero")
    if size > MAX_FRAME_SIZE:
        raise ValueError(
            "frame too large: %d bytes (max %d)" % (size, MAX_FRAME_SIZE)
        )
    return size
