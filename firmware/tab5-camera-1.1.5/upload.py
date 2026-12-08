"""Install a Tab5 application image through firmware that supports UPDATE."""
import argparse
import hashlib
import json
import time
from pathlib import Path

import serial

# The Tab5 hardware USB CDC uses 64-byte packets and a 256-byte RX queue.
USB_PACKET_SIZE = 64
USB_PACKET_INTERVAL = 0.005


def reply(port, command, timeout):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        try:
            record = json.loads(port.readline())
        except (ValueError, UnicodeError):
            continue
        if isinstance(record, dict) and record.get("command") == command:
            if record.get("status") == "error":
                raise RuntimeError(record)
            return record
    raise TimeoutError(f"No {command} reply on {port.port}")


def connect(name):
    connection = serial.Serial(port=None, baudrate=115200, timeout=1, write_timeout=8)
    connection.port = name
    connection.dtr = False
    connection.rts = False
    connection.open()
    return connection


def info(port):
    port.write(b"GET_INFO\n")
    return reply(port, "GET_INFO", 3)


def install(args):
    image = args.image.read_bytes()
    if len(image) < 24 or image[0] != 0xE9:
        raise ValueError("Expected an ESP application binary")
    if not args.build_id:
        raise ValueError("Supply the build ID compiled into the image")
    with connect(args.port) as port:
        current = info(port)
        if current.get("device") != "M5Stack Tab5" or current.get("build_id") == args.build_id:
            raise ValueError(f"Unexpected device or build already running: {current}")
        sha = hashlib.sha256(image).hexdigest()
        port.write(f"UPDATE {len(image)} {sha}\n".encode())
        ready = reply(port, "UPDATE", 30)
        if ready.get("status") != "ready" or ready.get("chunk") != 1024:
            raise RuntimeError(ready)
        for pos in range(0, len(image), 1024):
            chunk = image[pos:pos + 1024]
            for offset in range(0, len(chunk), USB_PACKET_SIZE):
                packet = chunk[offset:offset + USB_PACKET_SIZE]
                if port.write(packet) != len(packet):
                    raise RuntimeError(f"Short serial write at byte {pos + offset}")
                port.flush()
                time.sleep(USB_PACKET_INTERVAL)
            try:
                acknowledged = reply(port, "UPDATE", 10).get("received")
            except (RuntimeError, TimeoutError) as error:
                raise RuntimeError(f"Update stopped after {pos}/{len(image)} acknowledged bytes: {error}") from error
            if acknowledged != pos + len(chunk):
                raise RuntimeError(f"Expected acknowledgement for {pos + len(chunk)} bytes, got {acknowledged}")
            if acknowledged % (64 * 1024) == 0 or acknowledged == len(image):
                print(f"Uploaded {acknowledged}/{len(image)} bytes", flush=True)
        if reply(port, "UPDATE", 20).get("status") != "rebooting":
            raise RuntimeError("Device did not confirm image activation")
    deadline = time.monotonic() + 45
    while time.monotonic() < deadline:
        time.sleep(1)
        try:
            with connect(args.port) as port:
                result = info(port)
                if result.get("build_id") != args.build_id:
                    continue
                port.write(b"PING\n")
                if reply(port, "PING", 3).get("status") == "ok":
                    print(json.dumps(result))
                    return
        except (serial.SerialException, TimeoutError):
            continue
    raise TimeoutError("New firmware did not pass its build ID and PING checks")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("port")
    parser.add_argument("image", type=Path)
    parser.add_argument("build_id")
    install(parser.parse_args())
