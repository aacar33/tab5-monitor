"""Copy an SD-card JPEG from the Tab5 over USB."""
import argparse
import hashlib
from pathlib import Path
import re
import time

from upload import connect, reply

PHOTO_NAME = re.compile(r"[0-9a-f]{8}\.jpg")
MAX_PHOTO_BYTES = 1280 * 720 * 2
DOWNLOAD_ATTEMPTS = 3


class TransferError(RuntimeError):
    """A photo response arrived, but its contents could not be verified."""


def read_photo(port, name):
    if not PHOTO_NAME.fullmatch(name):
        raise ValueError("Use the filename shown on the Tab5, for example a1b2c3d4.jpg")

    port.write(f"GET_PICTURE {name}\n".encode("ascii"))
    header = reply(port, "GET_PICTURE", 10)
    size = header.get("bytes")
    if header.get("status") != "ready" or type(size) is not int or not 0 < size <= MAX_PHOTO_BYTES:
        raise ValueError(f"Invalid photo transfer header: {header}")
    image = bytearray()
    deadline = time.monotonic() + 90
    idle_deadline = time.monotonic() + 4
    while len(image) < size:
        block = port.read(min(4096, size - len(image)))
        image.extend(block)
        now = time.monotonic()
        if block:
            idle_deadline = now + 4
        if len(image) < size and (now >= deadline or now >= idle_deadline):
            raise TimeoutError(f"Received {len(image)}/{size} photo bytes")
    trailer = reply(port, "GET_PICTURE", 5)
    if trailer.get("status") != "ok" or trailer.get("sha256") != hashlib.sha256(image).hexdigest():
        raise TransferError("Photo transfer checksum mismatch")
    if not image.startswith(b"\xff\xd8") or not image.endswith(b"\xff\xd9"):
        raise TransferError("The downloaded file is missing JPEG markers")
    return name, image


def download(port, name):
    if name is None:
        port.write(b"TAKE_PICTURE\n")
        capture = reply(port, "TAKE_PICTURE", 25)
        name = capture["path"].rsplit("/", 1)[-1]
    for attempt in range(1, DOWNLOAD_ATTEMPTS + 1):
        try:
            return read_photo(port, name)
        except (TimeoutError, TransferError) as error:
            if attempt == DOWNLOAD_ATTEMPTS:
                raise TransferError(f"{name}: {error} after {attempt} attempts") from error
            print(f"{name}: {error}. Retrying ({attempt + 1}/{DOWNLOAD_ATTEMPTS}).", flush=True)
            port.reset_input_buffer()
            port.write(b"\nPING\n")
            if reply(port, "PING", 8).get("status") != "ok":
                raise TransferError(f"{name}: could not resume after the interrupted transfer") from error


def list_pictures(port):
    port.write(b"LIST_PICTURES\n")
    names = {}
    while True:
        record = reply(port, "LIST_PICTURES", 15)
        if record.get("status") == "done":
            if record.get("count") != len(names):
                raise ValueError("Incomplete photo listing")
            return list(names)
        name = record.get("name")
        if (record.get("status") != "entry" or not isinstance(name, str)
                or not PHOTO_NAME.fullmatch(name) or name in names):
            raise ValueError(f"Invalid photo listing entry: {record}")
        names[name] = None


def download_all(port, folder):
    names = list_pictures(port)
    if not names:
        print("No Tab5 photos found on the SD card.")
        return
    folder.mkdir(parents=True, exist_ok=True)
    for name in names:
        _, image = download(port, name)
        output = folder / name
        try:
            with output.open("xb") as file:
                file.write(image)
        except FileExistsError:
            if output.stat().st_size == len(image) and output.read_bytes() == image:
                print(f"Already saved {output}")
                continue
            raise FileExistsError(f"{output} has different contents. Choose another --output-dir.") from None
        print(output.resolve())
    print(f"{len(names)} photos verified in {folder.resolve()}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("port")
    parser.add_argument("name", nargs="?", help="existing JPEG filename. Omit to take a new photo")
    parser.add_argument("--output", type=Path, help="destination file. Defaults to the photo filename")
    parser.add_argument("--all", action="store_true", help="download all Tab5 photos on the SD card")
    parser.add_argument("--output-dir", type=Path, help="bulk destination. Defaults to Tab5-photos")
    args = parser.parse_args()
    if args.all and (args.name or args.output):
        parser.error("--all cannot be combined with a filename or --output")
    if args.output_dir and not args.all:
        parser.error("--output-dir requires --all")
    with connect(args.port) as port:
        if args.all:
            download_all(port, args.output_dir or Path("Tab5-photos"))
            return
        name, image = download(port, args.name)
    output = args.output or Path(name)
    with output.open("xb") as file:
        file.write(image)
    print(output.resolve())


if __name__ == "__main__":
    main()
