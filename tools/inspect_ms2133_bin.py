#!/usr/bin/env python3
"""Read-only static inspector for MacroSilicon MS2133 firmware containers and SPI Flash dumps.

Inspects:
  1. Primary 0x18034 (98,356 B) 3-bank 8051 boot container & dual 16-bit checksums
  2. Optional secondary 3C C3 image at 0x18034+
  3. Trailing 0xFF code caves in Bank 0 / Bank 1 / Bank 2
  4. USB 2.0 / USB 3.0 Device, UVC, UAC, and HID descriptors + UTF-16LE strings
  5. Embedded HDMI EDID blocks (DTD timings, CTA-861 VICs, HDMI 2.0 VSDB, Audio SAD)
  6. Video pipeline register references (0xF5xx / 0xF6xx / 0xF8xx / 0xFCxx / 0xFExx)
"""

from __future__ import annotations

import argparse
import hashlib
import re
import struct
import sys
from pathlib import Path

CONTAINER_SIZE = 0x18034
FAMILY_PREFIX = bytes.fromhex("3cc38000ffffffff80000002")


def check_container(data: bytes) -> None:
    print("=== 1. Container & Checksum ===")
    print(f"File size : {len(data)} bytes (0x{len(data):x}, {len(data)/1024:.2f} KiB)")
    print(f"SHA-256   : {hashlib.sha256(data).hexdigest()}")

    if len(data) < CONTAINER_SIZE:
        print(f"WARNING   : File is smaller than standard 0x{CONTAINER_SIZE:x} MS2133 container.")
        if data[:2] == b"\x3c\xc3" and len(data) >= 0x34:
            sz = struct.unpack_from(">H", data, 2)[0]
            print(f"Header    : 3C C3 single-block image, declared body=0x{sz:04x} ({sz} B)")
            if len(data) >= 0x30 + sz + 4:
                hdr_sum = (sum(data[2:12]) + sum(data[16:48])) & 0xFFFF
                body_sum = sum(data[0x30 : 0x30 + sz]) & 0xFFFF
                foot_h, foot_b = struct.unpack_from(">HH", data, 0x30 + sz)
                print(
                    f"Checksum  : hdr=0x{hdr_sum:04x} (file 0x{foot_h:04x}, {'OK' if hdr_sum == foot_h else 'MISMATCH'}), "
                    f"body=0x{body_sum:04x} (file 0x{foot_b:04x}, {'OK' if body_sum == foot_b else 'MISMATCH'})"
                )
        return

    prefix_ok = data[:12] == FAMILY_PREFIX
    variant = data[12:16].hex()
    hdr_sum = (sum(data[2:12]) + sum(data[16:48])) & 0xFFFF
    body_sum = sum(data[0x30:0x18030]) & 0xFFFF
    foot_h, foot_b = struct.unpack_from(">HH", data, 0x18030)

    print(f"Family Hdr: {data[:12].hex()} ({'OK - MS2133 3-bank' if prefix_ok else 'UNEXPECTED'})")
    print(f"Variant   : {variant} (bytes 0x0C..0x0F)")
    print(f"Hdr Sum16 : calc=0x{hdr_sum:04x} stored=0x{foot_h:04x} ({'OK' if hdr_sum == foot_h else 'MISMATCH'})")
    print(f"Body Sum16: calc=0x{body_sum:04x} stored=0x{foot_b:04x} ({'OK' if body_sum == foot_b else 'MISMATCH'})")

    if len(data) > CONTAINER_SIZE + 0x10 and data[CONTAINER_SIZE : CONTAINER_SIZE + 2] == b"\x3c\xc3":
        sz2 = struct.unpack_from(">H", data, CONTAINER_SIZE + 2)[0]
        base2 = data[CONTAINER_SIZE + 8 : CONTAINER_SIZE + 12].hex()
        print(
            f"Image 2   : Detected at 0x{CONTAINER_SIZE:05x} (3C C3, body=0x{sz2:04x} / {sz2} B, base={base2})"
        )


def check_code_caves(data: bytes) -> None:
    if len(data) < CONTAINER_SIZE:
        return
    print("\n=== 2. Bank Usage & Trailing 0xFF Code Caves ===")
    for name, s, e in [
        ("Bank 0 (Common)", 0x00030, 0x08030),
        ("Bank 1", 0x08030, 0x10030),
        ("Bank 2", 0x10030, 0x18030),
    ]:
        chunk = data[s:e]
        last_used = len(chunk) - 1
        while last_used >= 0 and chunk[last_used] == 0xFF:
            last_used -= 1
        cave_start = s + last_used + 1
        cave_bytes = e - cave_start
        print(
            f"  {name:16s}: used={last_used + 1:5d} B | trailing 0xFF cave: "
            f"0x{cave_start:05x}..0x{e - 1:05x} ({cave_bytes:4d} B)"
        )


def parse_usb(data: bytes) -> None:
    limit = min(len(data), 0x8030)
    print("\n=== 3. USB Strings, Device & UVC/UAC Descriptors ===")

    utf16_hits = []
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", data[:limit]):
        s = m.group().decode("utf-16le", errors="ignore")
        utf16_hits.append((m.start(), s))
    if utf16_hits:
        print("  UTF-16LE strings (Bank 0):")
        for off, s in utf16_hits[:12]:
            print(f"    0x{off:05x}: {s!r}")

    for i in range(0x30, limit - 18):
        if data[i : i + 2] == b"\x12\x01" and data[i + 3] in (0x02, 0x03) and data[i + 2] in (0x00, 0x10, 0x20):
            d = data[i : i + 18]
            vid, pid, bcd = struct.unpack_from("<HHH", d, 8)
            print(
                f"  DeviceDesc @ 0x{i:05x}: bcdUSB={d[3]:x}.{d[2]:02x} "
                f"VID=0x{vid:04x} PID=0x{pid:04x} bcdDevice=0x{bcd:04x}"
            )

    for i in range(0x30, limit - 10):
        if data[i : i + 2] != b"\x09\x02":
            continue
        w_total = struct.unpack_from("<H", data, i + 2)[0]
        num_if = data[i + 4]
        if not (40 <= w_total <= 4096 and 1 <= num_if <= 10 and data[i + 5] == 1 and (data[i + 7] & 0x80)):
            continue
        if i + w_total > len(data):
            continue
        print(f"\n  ConfigDesc @ 0x{i:05x}: wTotalLength={w_total}, bNumInterfaces={num_if}")
        cfg = data[i : i + w_total]
        p = 0
        cur_cls = cur_sub = None
        while p + 2 <= len(cfg):
            dl, dt = cfg[p], cfg[p + 1]
            if dl == 0 or p + dl > len(cfg):
                break
            d = cfg[p : p + dl]
            if dt == 4:
                cur_cls, cur_sub = d[5], d[6]
                cname = {1: "Audio", 3: "HID", 0x0E: "Video"}.get(cur_cls, hex(cur_cls))
                print(f"    IF {d[2]} alt={d[3]} eps={d[4]} class={cname}(0x{cur_cls:02x}) sub=0x{cur_sub:02x}")
            elif dt == 0x24:
                st = d[2]
                if cur_cls == 0x0E and cur_sub == 2:
                    if st == 4:
                        fourcc = d[5:9].decode("latin1", errors="replace")
                        if d[5:9] == b"\x7d\xeb\x36\xe4":
                            fourcc = "RGB24"
                        print(f"      UVC UNCOMP fmt#{d[3]} {fourcc} ({d[21]}bpp, {d[4]} frames)")
                    elif st == 5:
                        w, h = struct.unpack_from("<HH", d, 5)
                        n = d[25]
                        fps = [
                            round(1e7 / struct.unpack_from("<I", d, 26 + 4 * k)[0], 2)
                            for k in range(n)
                            if struct.unpack_from("<I", d, 26 + 4 * k)[0]
                        ]
                        print(f"        #{d[3]:2d}: {w:4d}x{h:<4d} fps={fps}")
                    elif st == 6:
                        print(f"      UVC MJPEG  fmt#{d[3]} ({d[4]} frames)")
                    elif st == 7:
                        w, h = struct.unpack_from("<HH", d, 5)
                        n = d[25]
                        fps = [
                            round(1e7 / struct.unpack_from("<I", d, 26 + 4 * k)[0], 2)
                            for k in range(n)
                            if struct.unpack_from("<I", d, 26 + 4 * k)[0]
                        ]
                        print(f"        #{d[3]:2d}: {w:4d}x{h:<4d} fps={fps}")
                elif cur_cls == 1 and cur_sub == 2 and st == 2:
                    ch, subsz, bitres, nsam = d[4], d[5], d[6], d[7]
                    rates = [d[8 + 3 * k] | (d[9 + 3 * k] << 8) | (d[10 + 3 * k] << 16) for k in range(nsam)]
                    print(f"      UAC PCM: {ch}ch, {bitres}-bit ({subsz}B/slot), rates={rates} Hz")
            p += dl


def parse_edid(data: bytes) -> None:
    print("\n=== 4. Embedded EDID Blocks ===")
    pos = 0
    found = 0
    while True:
        idx = data.find(b"\x00\xff\xff\xff\xff\xff\xff\x00", pos)
        if idx == -1 or idx + 128 > len(data):
            break
        found += 1
        edid = data[idx : min(idx + 256, len(data))]
        mfg = struct.unpack_from(">H", edid, 8)[0]
        mfg_str = "".join(chr(((mfg >> s) & 0x1F) + 64) for s in (10, 5, 0))
        prod = struct.unpack_from("<H", edid, 10)[0]
        ext = edid[126]
        cs0 = sum(edid[:128]) & 0xFF
        cs1 = (sum(edid[128:256]) & 0xFF) if ext >= 1 and len(edid) >= 256 else None
        print(
            f"  EDID @ 0x{idx:05x}: Mfg={mfg_str} Prod=0x{prod:04x} Year={edid[17] + 1990} W{edid[16]} "
            f"v{edid[18]}.{edid[19]} ext={ext} csum0=0x{cs0:02x} csum1={hex(cs1) if cs1 is not None else 'N/A'}"
        )
        for i in range(4):
            b = edid[54 + i * 18 : 72 + i * 18]
            pclk = struct.unpack_from("<H", b, 0)[0] * 10000
            if pclk > 0:
                hact = b[2] | ((b[4] & 0xF0) << 4)
                hbl = b[3] | ((b[4] & 0x0F) << 8)
                vact = b[5] | ((b[7] & 0xF0) << 4)
                vbl = b[6] | ((b[7] & 0x0F) << 8)
                hz = pclk / ((hact + hbl) * (vact + vbl))
                print(f"    DTD{i}: {hact}x{vact} @ {hz:.2f} Hz ({pclk/1e6:.2f} MHz)")
            elif b[3] == 0xFD:
                print(f"    Range: V={b[5]}-{b[6]} Hz, H={b[7]}-{b[8]} kHz, MaxPclk={b[9] * 10} MHz")
        pos = idx + 8
    if not found:
        print("  (No embedded EDID header found)")


def scan_video_regs(data: bytes) -> None:
    print("\n=== 5. Video Pipeline Register References (0xF5xx/F6xx/F8xx/FCxx/FExx) ===")
    scan_end = min(len(data), 0x18030)
    for pg in (0xF5, 0xF6, 0xF8, 0xFC, 0xFE):
        regs: set[int] = set()
        for i in range(0x30, scan_end - 4):
            w = data[i : i + 4]
            if w[0] == 0x90 and w[1] == pg:
                regs.add((pg << 8) | w[2])
            elif w[0] == 0x7E and w[1] == pg and w[2] == 0x7F:
                regs.add((pg << 8) | w[3])
            elif w[0] == 0x7F and w[2] == 0x7E and w[3] == pg:
                regs.add((pg << 8) | w[1])
        if regs:
            sorted_regs = [f"0x{r:04x}" for r in sorted(regs)]
            preview = ", ".join(sorted_regs[:16])
            suffix = f", ... (+{len(sorted_regs) - 16} more)" if len(sorted_regs) > 16 else ""
            print(f"  0x{pg:02x}xx ({len(sorted_regs):2d} regs): {preview}{suffix}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Read-only static inspector for MS2133 firmware binaries.")
    parser.add_argument("firmware", type=Path, help="Path to MS2133 .bin firmware container or Flash dump")
    args = parser.parse_args()

    if not args.firmware.is_file():
        print(f"Error: file not found: {args.firmware}", file=sys.stderr)
        return 1

    data = args.firmware.read_bytes()
    check_container(data)
    check_code_caves(data)
    parse_usb(data)
    parse_edid(data)
    scan_video_regs(data)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
