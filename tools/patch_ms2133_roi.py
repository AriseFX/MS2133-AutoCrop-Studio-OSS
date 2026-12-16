#!/usr/bin/env python3
"""
MS2133 Signature-Based 8051 Firmware Patcher & Static Verifier
==============================================================
Safely patches MacroSilicon MS2133 (OCapIII / VCK U4 Plus) 0x18034 firmware containers:
  1. [mjpg240] Permanent 1080p240/720p240/1440p144 MJPG clock-gate fix
     (38-byte Bank 2 cave hook at B2:D577 -> B2:EA20, enables F04C/F004/F00C/F008 before 0xBD0E).
  2. [nosharp] Default hardware sharpening halo disable (0xFC8E &= 0xEE, 0xFC8F &= 0xFE).
  3. [nv12roi] USB 3.0 NV12 240fps square hardware center ROI modes (640x640, 416x416, 320x320)
     replacing Frames #3/#4/#5 (720x576, 720x480, 640x480) in-place (zero wTotalLength change),
     updating the internal USB3 NV12 LUT, and injecting a verified Bank 2 8051 ROI hook.
  4. [edid]    Optional 256-byte embedded EDID replacement in Bank 0.
  5. [name]    Optional dynamic USB product name replacement in Header 0x10..0x2F (max 15 ASCII chars).

Every generated binary is automatically verified by:
  - Container header magic & dual 16-bit checksum verification
  - Untouched tail (0x18034..EOF) byte-identity check
  - Built-in 8051 instruction-level simulation of every injected Bank 2 stub!
"""

import argparse
import hashlib
import struct
import sys
from pathlib import Path
from typing import Dict, List, Optional, Tuple

HEADER_SIZE = 0x30
BODY_SIZE = 0x18000
CONTAINER_SIZE = 0x18034
BANK2_FILE_BASE = 0x10030
BANK2_CODE_BASE = 0x8000
DEFAULT_ESPORTS_USB_NAME = "AutoCap"
FORBIDDEN_STOCK_USB_NAMES = {
    "usb3 video",
    "usb2 video",
    "usb video",
    "usb3 digital audio",
    "usb2 digital audio",
    "ocap3video",
    "ocap3audio",
    "macrosilicon",
    "ms2133",
    "ms2133 video",
    "ms2133 audio",
    "u4 4k60",
}

HEADER_MAGIC = bytes.fromhex("3c c3 80 00 ff ff ff ff 80 00 00 02")

# Signatures in Bank 2 (verified on VCK U4 Plus / OCapIII_20261125Fix)
SIG_MJPG_CALL = bytes.fromhex("e5 30 b4 01 0c a2 af e4 33 90 22 57 12 bd 0e")
SIG_MJPG_CALL_OFFSET = 12  # offset of `12 bd 0e` (LCALL 0xBD0E) inside signature

SIG_MODE_ENABLE = bytes.fromhex("90 f0 4c e0 44 01 f0 e5 30 b4 03 0a 90 1c ba")
# Replaces first 7 bytes (`90 f0 4c e0 44 01 f0`) with `12 <hi> <lo> 00 00 00 00`

# Signature at B2:C880 where UVC SET_CUR bFormatIndex (XDATA 0x130A) is loaded into XDATA 0x22D5
SIG_UVC_FMT_COMMIT = bytes.fromhex("90 13 0a e0 90 22 d5 f0 90 13 0b e0 90 22 d6 f0 12 c6 87")
# Replaces first 8 bytes (`90 13 0a e0 90 22 d5 f0`) with `12 <hi> <lo> 00 00 00 00 00`

# Signature of stock USB 3.0 ConfigDesc header (wTotalLength=0x05EE=1518, bNumInterfaces=5)
SIG_USB3_CFG_HDR = bytes.fromhex("09 02 ee 05 05 01 00 80 40 08 0b 00 02 0e 03 00 02")

# Signature of back-to-back USB3 (0x3295) + USB2 (0x32AF) 26-byte default VS_PROBE/COMMIT templates
SIG_USB3_PROBE_DEF = bytes.fromhex(
    "00 00 01 01 15 16 05 00 00 00 00 00 00 00 00 00 00 00 00 48 3f 00 00 40 00 00"
    "00 00 01 01 15 16 05 00 00 00 00 00 00 00 00 00 00 00 00 48 3f 00 00 40 00 00"
)

# Signature for internal USB3 NV12 BE16 (W, H) LUT (5-entry common prefix + 7-entry 1A0B1C0B layout)
SIG_LUT_5 = struct.pack(
    ">10H",
    1920, 1080,
    1280, 720,
    720, 576,
    720, 480,
    640, 480,
)
SIG_LUT_7 = struct.pack(
    ">14H",
    1920, 1080,
    1280, 720,
    720, 576,
    720, 480,
    640, 480,
    3840, 2160,
    2560, 1440,
)
SIG_MJPG_STUB_PREFIX = bytes.fromhex("c0 e0 90 f0 4c e0 44 04 f0")

# NV12 GUID in USB3 VS_FORMAT_UNCOMPRESSED
GUID_NV12 = b"NV12\x00\x00\x10\x00\x80\x00\x00\xaa\x00\x38\x9b\x71"

# Default square ROI modes
# Hybrid mode (in-place replacement of Frames #3, #4, #5)
DEFAULT_ROI_MODES = [(640, 640), (416, 416), (320, 320)]
# Pure ROI mode (slimmed USB3 ConfigDesc exposing ONLY 5 NV12 square ROI modes @ 240fps)
PURE_ROI_MODES = [(640, 640), (512, 512), (416, 416), (320, 320), (256, 256)]
DEFAULT_ROI_INTERVALS = [41666, 69444, 83333, 166666]  # 240, 144, 120, 60 fps (100ns units)


def get_roi_intervals_for_mode(w: int, h: int) -> List[int]:
    return DEFAULT_ROI_INTERVALS

# Signature for the unused 21-byte Output Video Timing Table entries starting at slot [4] (file 0x03066):
#   [4] 1600x1200, [5] 1360x768, [6] 1280x1024, [7] 1280x960, [8] 1280x720 (KEEP!), [9] 1024x768
SIG_UNUSED_TIMING_3 = bytes.fromhex(
    "07 08 70 04 e2 06 40 04 b0 3f 48 17 70 00 f8 00 14 00 c0 00 03"
    "07 07 00 03 1b 05 50 03 00 21 66 17 72 00 b8 00 0d 00 70 00 06"
    "07 06 98 04 2a 05 00 04 00 2a 30 17 72 00 b4 00 14 00 70 00 03"
)

# Compact 21-byte timing records keeping Hblank>=160 (zero left-edge FIFO underrun!) AND NV12@240Hz/60Hz inside PLL window:
#   640x640: HT=800, VT=668 (Hblank=160, NV12 VT=988) -> 189.70 MHz @ 240Hz, 47.42 MHz @ 60Hz (silicon-verified 0/40!)
#   512x512: HT=672, VT=552 (Hblank=160, NV12 VT=808) -> 130.31 MHz @ 240Hz, 32.58 MHz @ 60Hz
#   416x416: HT=576, VT=456 (Hblank=160, NV12 VT=664) ->  91.79 MHz @ 240Hz, 22.95 MHz @ 60Hz (silicon-verified 0/100!)
#   320x320: HT=560, VT=360 (Hblank=240, NV12 VT=520) ->  69.89 MHz @ 240Hz, 17.47 MHz @ 60Hz (silicon-verified 0/99!)
#   256x256: HT=640, VT=320 (Hblank=384, NV12 VT=448) ->  68.81 MHz @ 240Hz, 17.20 MHz @ 60Hz
DEFAULT_ROI_TIMING_RECORDS = [
    # (slot_rel_to_1600x1200, ht, vt, w, h, pclk_10khz_at_60hz, hz_x100, hde_start, vde_start, hsw, vsw)
    (0, 800, 668, 640, 640, 3206, 6000, 96, 20, 32, 5),
    (1, 576, 456, 416, 416, 1576, 6000, 64, 20, 32, 5),
    (2, 560, 360, 320, 320, 1210, 6000, 64, 20, 32, 5),
]

PURE_ROI_TIMING_RECORDS = [
    # Replaces [4]1600x1200, [5]1360x768, [6]1280x1024, [7]1280x960, [9]1024x768 (skips [8]1280x720 & [11..13] USB2 SD!)
    (0, 800, 668, 640, 640, 3206, 6000, 96, 20, 32, 5),
    (1, 672, 552, 512, 512, 2226, 6000, 80, 20, 32, 5),
    (2, 576, 456, 416, 416, 1576, 6000, 64, 20, 32, 5),
    (3, 560, 360, 320, 320, 1210, 6000, 64, 20, 32, 5),
    (5, 640, 320, 256, 256, 1229, 6000, 64, 20, 32, 5),
]

# v6.0 Zero-Streak DMA-Quantum (0xF583=0x03 / 0xFE83=0x03) + Narrow-Hblank Ultra-Fast Scanout timing records:
#   Empirically verified on live MS2133 silicon (600~1200 frames, 0 extra UV rows, 240.0fps locked):
#   0xF583=0x03 reduces Ch0 Luma burst quantum from 0x0A -> 0x03 so Ch1 Chroma prefetch works down to Hblank=0.47 us!
#   640x640 @ 240fps: HT=848 (Hb=208, 0.557us), VT=1516 (NV12=1836) -> 373.66 MHz (pk=282.0MB/s, scan 2.18ms, FC90 2.60ms, -0.33~0.40ms vs v5.1)
#   512x512 @ 240fps: HT=688 (Hb=176, 0.472us), VT=2004 (NV12=2260) -> 373.17 MHz (pk=277.7MB/s, scan 1.42ms, FC90 1.82ms, -0.39ms vs v5.1)
#   416x416 @ 240fps: HT=592 (Hb=176, 0.470us), VT=2428 (NV12=2636) -> 374.52 MHz (pk=263.2MB/s, scan 0.99ms, FC90 1.43ms, -0.26ms vs v5.1)
#   320x320 @ 240fps: HT=496 (Hb=176, 0.470us), VT=2984 (NV12=3144) -> 374.26 MHz (pk=241.5MB/s, scan 0.64ms, FC90 1.10ms, -0.20ms vs v5.1)
#   256x256 @ 240fps: HT=432 (Hb=176, 0.471us), VT=3476 (NV12=3604) -> 373.66 MHz (pk=221.4MB/s, scan 0.44ms, FC90 0.88ms, -0.16ms vs v5.1)
DEFAULT_ROI_FAST_SCANOUT_TIMING_RECORDS = [
    (0, 848, 1516, 640, 640, 7713, 6000, 128, 8, 32, 5),
    (1, 592, 2428, 416, 416, 8624, 6000, 128, 8, 32, 5),
    (2, 496, 2984, 320, 320, 8880, 6000, 128, 8, 32, 5),
]

PURE_ROI_FAST_SCANOUT_TIMING_RECORDS = [
    (0, 848, 1516, 640, 640, 7713, 6000, 128, 8, 32, 5),
    (1, 688, 2004, 512, 512, 8273, 6000, 128, 8, 32, 5),
    (2, 592, 2428, 416, 416, 8624, 6000, 128, 8, 32, 5),
    (3, 496, 2984, 320, 320, 8880, 6000, 128, 8, 32, 5),
    (5, 432, 3476, 256, 256, 9010, 6000, 128, 8, 32, 5),
]


# ---------------------------------------------------------------------------
# Minimal Self-Verifying 8051 Assembler (with labels & range-checked jumps)
# ---------------------------------------------------------------------------
class Asm8051:
    def __init__(self, origin: int):
        self.origin = origin
        self.buf = bytearray()
        self.labels: Dict[str, int] = {}
        self.fixups: List[Tuple[int, str, str]] = []  # (offset_in_buf, label, kind)

    @property
    def pc(self) -> int:
        return self.origin + len(self.buf)

    def label(self, name: str) -> None:
        if name in self.labels:
            raise ValueError(f"Duplicate label: {name}")
        self.labels[name] = self.pc

    def emit(self, *bs: int) -> None:
        for b in bs:
            self.buf.append(b & 0xFF)

    def nop(self) -> None: self.emit(0x00)
    def ret(self) -> None: self.emit(0x22)
    def clr_a(self) -> None: self.emit(0xE4)
    def clr_c(self) -> None: self.emit(0xC3)
    def rrc_a(self) -> None: self.emit(0x13)
    def inc_dptr(self) -> None: self.emit(0xA3)
    def movx_a_dptr(self) -> None: self.emit(0xE0)
    def movx_dptr_a(self) -> None: self.emit(0xF0)
    def mov_dptr(self, imm16: int) -> None: self.emit(0x90, (imm16 >> 8) & 0xFF, imm16 & 0xFF)
    def mov_a_imm(self, imm8: int) -> None: self.emit(0x74, imm8)
    def mov_a_dir(self, dir8: int) -> None: self.emit(0xE5, dir8)
    def mov_a_r(self, r: int) -> None: self.emit(0xE8 + r)
    def mov_r_a(self, r: int) -> None: self.emit(0xF8 + r)
    def mov_r_imm(self, r: int, imm8: int) -> None: self.emit(0x78 + r, imm8)
    def push(self, dir8: int) -> None: self.emit(0xC0, dir8)
    def pop(self, dir8: int) -> None: self.emit(0xD0, dir8)
    def orl_a_imm(self, imm8: int) -> None: self.emit(0x44, imm8)
    def orl_a_r(self, r: int) -> None: self.emit(0x48 + r)
    def anl_a_imm(self, imm8: int) -> None: self.emit(0x54, imm8)
    def subb_a_r(self, r: int) -> None: self.emit(0x98 + r)
    def ljmp_abs(self, addr: int) -> None: self.emit(0x02, (addr >> 8) & 0xFF, addr & 0xFF)
    def lcall_abs(self, addr: int) -> None: self.emit(0x12, (addr >> 8) & 0xFF, addr & 0xFF)

    def _rel_branch(self, opcode: int, target: str) -> None:
        self.emit(opcode)
        self.fixups.append((len(self.buf), target, "rel8"))
        self.emit(0x00)

    def jz(self, target: str) -> None: self._rel_branch(0x60, target)
    def jnz(self, target: str) -> None: self._rel_branch(0x70, target)
    def jc(self, target: str) -> None: self._rel_branch(0x40, target)
    def jnc(self, target: str) -> None: self._rel_branch(0x50, target)
    def sjmp(self, target: str) -> None: self._rel_branch(0x80, target)

    def cjne_a_imm(self, imm8: int, target: str) -> None:
        self.emit(0xB4, imm8)
        self.fixups.append((len(self.buf), target, "rel8"))
        self.emit(0x00)

    def cjne_a_dir(self, dir8: int, target: str) -> None:
        self.emit(0xB5, dir8)
        self.fixups.append((len(self.buf), target, "rel8"))
        self.emit(0x00)

    def cjne_r_imm(self, r: int, imm8: int, target: str) -> None:
        self.emit(0xB8 + r, imm8)
        self.fixups.append((len(self.buf), target, "rel8"))
        self.emit(0x00)

    def ljmp(self, target: str) -> None:
        self.emit(0x02)
        self.fixups.append((len(self.buf), target, "abs16"))
        self.emit(0x00, 0x00)

    def lcall(self, target: str) -> None:
        self.emit(0x12)
        self.fixups.append((len(self.buf), target, "abs16"))
        self.emit(0x00, 0x00)

    # Convenience compound macros
    def xdata_or(self, addr: int, mask: int) -> None:
        self.mov_dptr(addr)
        self.movx_a_dptr()
        self.orl_a_imm(mask)
        self.movx_dptr_a()

    def xdata_and(self, addr: int, mask: int) -> None:
        self.mov_dptr(addr)
        self.movx_a_dptr()
        self.anl_a_imm(mask)
        self.movx_dptr_a()

    def xdata_and_or(self, addr: int, and_mask: int, or_mask: int) -> None:
        self.mov_dptr(addr)
        self.movx_a_dptr()
        self.anl_a_imm(and_mask)
        self.orl_a_imm(or_mask)
        self.movx_dptr_a()

    def load_be16(self, addr: int, r_hi: int, r_lo: int) -> None:
        self.mov_dptr(addr)
        self.movx_a_dptr()
        self.mov_r_a(r_hi)
        self.inc_dptr()
        self.movx_a_dptr()
        self.mov_r_a(r_lo)

    def store_le16(self, addr: int, r_hi: int, r_lo: int) -> None:
        self.mov_dptr(addr)
        self.mov_a_r(r_lo)
        self.movx_dptr_a()
        self.inc_dptr()
        self.mov_a_r(r_hi)
        self.movx_dptr_a()

    def shr1_pair(self, r_hi: int, r_lo: int) -> None:
        self.clr_c()
        self.mov_a_r(r_hi)
        self.rrc_a()
        self.mov_r_a(r_hi)
        self.mov_a_r(r_lo)
        self.rrc_a()
        self.mov_r_a(r_lo)

    def build(self) -> bytes:
        for off, target, kind in self.fixups:
            if target not in self.labels:
                raise ValueError(f"Unresolved label: {target}")
            t_addr = self.labels[target]
            if kind == "rel8":
                next_pc = self.origin + off + 1
                delta = t_addr - next_pc
                if delta < -128 or delta > 127:
                    raise ValueError(f"rel8 out of range ({delta}) to label {target} at 0x{t_addr:04X}")
                self.buf[off] = delta & 0xFF
            elif kind == "abs16":
                self.buf[off] = (t_addr >> 8) & 0xFF
                self.buf[off + 1] = t_addr & 0xFF
            else:
                raise ValueError(f"Unknown fixup kind: {kind}")
        return bytes(self.buf)


# ---------------------------------------------------------------------------
# Code Generators for Bank 2 Code Cave
# ---------------------------------------------------------------------------
def build_fmt_remap_stub(origin: int, fmt_xdata_addr: int = 0x22D5, fn_handle: int = 0x33A8, fn_speed: int = 0x37EA) -> bytes:
    """
    24-byte stub hooked at UVC SET_CUR bFormatIndex store (`MOV DPTR,#0x130A; MOVX A,@DPTR; MOV DPTR,#fmtXdata; MOVX @DPTR,A` -> `LCALL origin; 5x NOP`).
    In Pure-ROI mode, USB 3.0 ConfigDesc exposes only 1 format:
      - Format descriptor #1: NV12 (bFormatIndex = 1, 5 square ROI modes @ 240fps)
    When USB 3.0 SuperSpeed (speed==5), translates host bFormatIndex 1 -> internal 3 (NV12).
    Leaves USB 2.0 (speed!=5) completely untouched.
    """
    a = Asm8051(origin)
    a.lcall_abs(fn_handle)       # load USB device handle
    a.lcall_abs(fn_speed)        # A = USB speed (5=SuperSpeed USB3, 3=HighSpeed USB2)
    a.mov_r_a(7)                 # R7 = USB speed
    a.mov_dptr(0x130A)           # host bFormatIndex from SET_CUR
    a.movx_a_dptr()
    a.cjne_r_imm(7, 0x05, "store_fmt")  # non-USB3 -> passthrough
    a.cjne_a_imm(0x01, "store_fmt")     # USB3 NV12 (1) -> internal NV12 (3)
    a.mov_a_imm(0x03)
    a.label("store_fmt")
    a.mov_dptr(fmt_xdata_addr)
    a.movx_dptr_a()
    a.ret()
    return a.build()


def build_mjpg_clock_fix_stub(origin: int, orig_target: int = 0xBD0E, dptr_addr: int = 0x2257) -> bytes:
    """
    38-byte stub hooked at MJPEG init call (`LCALL orig_target` -> `LCALL origin`).
    Unlocks all 4 MJPEG clock/reset gates before calling original MJPEG encoder init.
    Preserves ACC and DPTR=dptr_addr identically.
    """
    a = Asm8051(origin)
    a.push(0xE0)                # PUSH ACC
    a.xdata_or(0xF04C, 0x04)    # MJPEG top clock gate
    a.xdata_or(0xF004, 0x10)    # MJPEG reset/clock bit 4
    a.xdata_or(0xF00C, 0x04)    # MJPEG engine clock bit 2
    a.xdata_or(0xF008, 0x04)    # MJPEG bus/core bit 2
    a.pop(0xE0)                 # POP ACC
    a.mov_dptr(dptr_addr)       # Restore DPTR expected by orig_target
    a.ljmp_abs(orig_target)     # Tail-call original MJPEG init
    return a.build()


def find_mjpg_call_site(buf: bytes) -> Tuple[int, int, int, int]:
    """Locate unique Bank 2 MJPEG init call (`E5 30 B4 01 ?? A2 AF E4 33 90 ?? ?? 12 ?? ??`)."""
    hits = []
    b2_end = BANK2_FILE_BASE + 0x8000
    for i in range(BANK2_FILE_BASE, b2_end - 14):
        if (
            buf[i] == 0xE5 and buf[i + 1] == 0x30 and buf[i + 2] == 0xB4 and buf[i + 3] == 0x01
            and 0x08 <= buf[i + 4] <= 0x18
            and buf[i + 5] == 0xA2 and buf[i + 6] == 0xAF and buf[i + 7] == 0xE4 and buf[i + 8] == 0x33
            and buf[i + 9] == 0x90 and buf[i + 12] == 0x12
        ):
            hits.append(i)
    if len(hits) != 1:
        raise RuntimeError(f"Expected 1 Bank 2 MJPEG call site, found {len(hits)}: {[hex(x) for x in hits]}")
    sig_off = hits[0]
    dptr_addr = (buf[sig_off + 10] << 8) | buf[sig_off + 11]
    target_addr = (buf[sig_off + 13] << 8) | buf[sig_off + 14]
    return sig_off, sig_off + 12, dptr_addr, target_addr


def is_mjpg_clock_fix_applied(buf: bytes, target_addr: int) -> bool:
    if target_addr < 0xEA00:
        return False
    stub_file = BANK2_FILE_BASE + (target_addr - BANK2_CODE_BASE)
    return buf[stub_file : stub_file + len(SIG_MJPG_STUB_PREFIX)] == SIG_MJPG_STUB_PREFIX


def find_loopout_edid_merge_sites(buf: bytes) -> Tuple[int, int, bool]:
    """
    Locate Bank 2 HDMI TX loop-out HPD EDID-merger overlay calls (`LCALL 0x2C7B` at plug-in + unplug).
    Stock MS2133 `0x18034` overlay (SEC:8F08) hardcodes HJW Block 0 slots (0..2=DTD, 3=0xFD) and corrupts
    custom/imported EDIDs when a loop-out monitor is attached.
    Returns (plug_call_file, unplug_call_file, already_locked).
    """
    b2_end = BANK2_FILE_BASE + 0x8000
    hits = []
    for i in range(BANK2_FILE_BASE, b2_end - 22):
        is_stock = buf[i] == 0x12
        is_locked = buf[i] == 0x80 and buf[i + 1] == 0x15 and buf[i + 2] == 0x00
        if not (is_stock or is_locked):
            continue
        if (
            buf[i + 3 : i + 18] == b"\x90\x3f\x04\xe0\xb4\xff\x0d\xa3\xe0\xb4\xff\x08\x7f\xc8\x12"
            and buf[i + 20] == 0x12
        ):
            retry_fn = (buf[i + 21] << 8) | buf[i + 22]
            if is_stock and ((buf[i + 1] << 8) | buf[i + 2]) != retry_fn:
                continue
            hits.append((i, retry_fn, is_locked))
    if len(hits) != 1:
        raise RuntimeError(f"Expected 1 Bank 2 loop-out EDID merge site, found {len(hits)}")
    plug_off, overlay_fn, plug_locked = hits[0]
    fn_hi, fn_lo = (overlay_fn >> 8) & 0xFF, overlay_fn & 0xFF
    unplug_hits = []
    for j in range(plug_off + 23, min(b2_end - 4, plug_off + 221)):
        if buf[j - 2] == 0xEF and buf[j - 1] == 0xF0 and buf[j + 3] == 0x80:
            u_stock = buf[j] == 0x12 and buf[j + 1] == fn_hi and buf[j + 2] == fn_lo
            u_nop = buf[j] == 0x00 and buf[j + 1] == 0x00 and buf[j + 2] == 0x00
            if u_stock or u_nop:
                unplug_hits.append((j, u_nop))
    if len(unplug_hits) != 1:
        raise RuntimeError(f"Expected 1 Bank 2 loop-out EDID unplug site, found {len(unplug_hits)}")
    unplug_off, unplug_locked = unplug_hits[0]
    return plug_off, unplug_off, bool(plug_locked and unplug_locked)


def find_uvc_fmt_commit_site(buf: bytes) -> Tuple[int, int, int, int]:
    """Locate unique Bank 2 UVC SET_CUR bFormatIndex store and auto-extract (fmt_xdata, fn_handle, fn_speed)."""
    b2_end = BANK2_FILE_BASE + 0x8000
    hits = []
    for i in range(BANK2_FILE_BASE, b2_end - 16):
        if (
            buf[i : i + 5] == b"\x90\x13\x0a\xe0\x90"
            and buf[i + 7 : i + 13] == b"\xf0\x90\x13\x0b\xe0\x90"
            and buf[i + 15 : i + 17] == b"\xf0\x12"
        ):
            a1 = (buf[i + 5] << 8) | buf[i + 6]
            a2 = (buf[i + 13] << 8) | buf[i + 14]
            if a2 == a1 + 1:
                hits.append((i, a1))
    if len(hits) != 1:
        raise RuntimeError(f"Expected 1 UVC SET_CUR bFormatIndex store, found {len(hits)}")
    hook_off, fmt_xdata = hits[0]
    for j in range(hook_off + 18, min(b2_end - 8, hook_off + 96)):
        if buf[j] == 0x12 and buf[j + 3] == 0x12 and buf[j + 6] == 0xB4 and buf[j + 7] == 0x03:
            fn_handle = (buf[j + 1] << 8) | buf[j + 2]
            fn_speed = (buf[j + 4] << 8) | buf[j + 5]
            return hook_off, fmt_xdata, fn_handle, fn_speed
    if fmt_xdata == 0x22D5:
        return hook_off, fmt_xdata, 0x33A8, 0x37EA
    raise RuntimeError("Failed to auto-locate USB speed query helpers near UVC SET_CUR handler.")


def build_mode_commit_hook_stub(origin: int, disable_sharpening: bool, nv12_square_roi: bool, fast_scanout: bool = False) -> bytes:
    """
    Hooked at B2:D5CC (replacing 7-byte `0xF04C |= 0x01` with `LCALL origin; 4x NOP`).
    1. Always executes displaced `0xF04C |= 0x01`.
    2. If disable_sharpening: clears 0xFC8E bits 0 & 4 (`&= 0xEE`) and 0xFC8F bit 0 (`&= 0xFE`).
    3. If nv12_square_roi: when DATA[0x30]==0x03 (NV12) && XDATA[0xF5BF]==0x07 && XDATA[0x1CBA]!=0
       && OutW==OutH && OutW!=0 && OutW<=InW && OutH<=InH, applies silicon-verified
       Hardware Center ROI crop on pre-scaler bypass + dual-channel SDRAM DMA + Scaler + shadow commit.
    Preserves PSW and R0..R7 completely.
    """
    a = Asm8051(origin)

    # 1. Original displaced instruction: XDATA[0xF04C] |= 0x01
    a.xdata_or(0xF04C, 0x01)

    # 2. Optional default sharpening disable (zero halo on text/crosshair)
    if disable_sharpening:
        a.xdata_and(0xFC8E, 0xEE)
        a.xdata_and(0xFC8F, 0xFE)

    if not nv12_square_roi:
        a.ret()
        return a.build()

    # 3. Fast guard: only active for NV12 (DATA[0x30] == 0x03) with SDRAM active (F5BF==0x07, 1CBA!=0)
    a.mov_a_dir(0x30)
    a.cjne_a_imm(0x03, "clear_xy_fast")
    a.mov_dptr(0xF5BF)
    a.movx_a_dptr()
    a.cjne_a_imm(0x07, "clear_xy_fast")
    a.mov_dptr(0x1CBA)
    a.movx_a_dptr()
    a.jnz("enter_roi")

    a.label("clear_xy_fast")
    # Ensure non-ROI modes never inherit stale X/Y DMA crop offsets from a prior square ROI session
    a.clr_a()
    for reg in (0xF59C, 0xF59D, 0xF59E, 0xF59F, 0xFE9C, 0xFE9D, 0xFE9E, 0xFE9F):
        a.mov_dptr(reg)
        a.movx_dptr_a()
    if fast_scanout:
        a.mov_dptr(0xF583)
        a.mov_a_imm(0x0A)
        a.movx_dptr_a()
        a.mov_dptr(0xFE83)
        a.movx_dptr_a()
    a.ret()

    a.label("enter_roi")
    # Save PSW and R0..R7 (direct IRAM 0x00..0x07, bank 0)
    a.push(0xD0)
    for r in range(8):
        a.push(r)

    # Load OutW -> R6:R7 (from XDATA 0x1DBD..0x1DBE) and OutH -> R0:R1 (0x1DBF..0x1DC0)
    a.load_be16(0x1DBD, 6, 7)
    a.load_be16(0x1DBF, 0, 1)

    # Require OutW != 0
    a.mov_a_r(6)
    a.orl_a_r(7)
    a.jnz("out_nz")
    a.ljmp("clear_and_restore")

    a.label("out_nz")
    # Require square mode: OutW == OutH (R6==R0 && R7==R1)
    a.mov_a_r(6)
    a.cjne_a_dir(0x00, "not_square")
    a.mov_a_r(7)
    a.cjne_a_dir(0x01, "not_square")
    a.sjmp("is_square")
    a.label("not_square")
    a.ljmp("clear_and_restore")

    a.label("is_square")
    # Load InW -> R4:R5 (0x1DA8..0x1DA9); compute diffX = InW - OutW -> R2:R3
    a.load_be16(0x1DA8, 4, 5)
    a.clr_c()
    a.mov_a_r(5)
    a.subb_a_r(7)
    a.mov_r_a(3)
    a.mov_a_r(4)
    a.subb_a_r(6)
    a.mov_r_a(2)
    a.jnc("inw_ok")
    a.ljmp("clear_and_restore")

    a.label("inw_ok")
    # Load InH -> R0:R1 (0x1DAA..0x1DAB); compute diffY = InH - OutH (= InH - R6:R7) -> R0:R1
    a.load_be16(0x1DAA, 0, 1)
    a.clr_c()
    a.mov_a_r(1)
    a.subb_a_r(7)
    a.mov_r_a(1)
    a.mov_a_r(0)
    a.subb_a_r(6)
    a.mov_r_a(0)
    a.jnc("inh_ok")
    a.ljmp("clear_and_restore")

    a.label("inh_ok")
    # yStart = (diffY >> 1) & ~1 -> R0:R1
    a.shr1_pair(0, 1)
    a.mov_a_r(1)
    a.anl_a_imm(0xFE)
    a.mov_r_a(1)
    a.store_le16(0xF59C, 0, 1)    # Luma Y_start
    a.shr1_pair(0, 1)             # Chroma Y_start = yStart >> 1
    a.store_le16(0xFE9C, 0, 1)

    # xFull = (diffX >> 1) & ~3 -> R2:R3
    a.shr1_pair(2, 3)
    a.mov_a_r(3)
    a.anl_a_imm(0xFC)
    a.mov_r_a(3)

    # Check half-width flag XDATA[0x1DE1]:
    #   if 1: sdramW=InW>>1, cropInW=OutW>>1, xSdram=xFull>>1, F632=0x80, F635|=0x01 (H-upscale!)
    #   if 0: sdramW=InW,    cropInW=OutW,    xSdram=xFull,    F632=0x82, F635&=0xFE (1:1 bypass)
    a.mov_dptr(0x1DE1)
    a.movx_a_dptr()
    a.jz("full_width")

    # Half-width (e.g. 1080p@240Hz -> 960x1080 in SDRAM)
    a.shr1_pair(4, 5)             # R4:R5 = sdramW = InW >> 1
    a.shr1_pair(6, 7)             # R6:R7 = cropInW = OutW >> 1
    a.shr1_pair(2, 3)             # R2:R3 = xSdram = xFull >> 1
    a.mov_dptr(0xF632)
    a.mov_a_imm(0x80)             # H-Scaler 2x restore (cropInW -> OutW)
    a.movx_dptr_a()
    a.xdata_or(0xF635, 0x01)      # CRITICAL: Enable H-Scaler Upscale mode (B2:ABF2)!
    a.sjmp("apply_regs")

    a.label("full_width")
    a.mov_dptr(0xF632)
    a.mov_a_imm(0x82)             # Pure 1:1 H-Scaler bypass
    a.movx_dptr_a()
    a.xdata_and(0xF635, 0xFE)     # Disable H-Scaler Upscale mode

    a.label("apply_regs")
    # V-Scaler always pure 1:1 bypass
    a.mov_dptr(0xF633)
    a.mov_a_imm(0x82)
    a.movx_dptr_a()

    # Pre-scaler bypass: keep full sdramW x InH into SDRAM
    a.xdata_and_or(0xF604, 0xC3, 0x04)
    a.xdata_and_or(0xF605, 0x0F, 0x30)
    a.store_le16(0xF614, 4, 5)    # Post-Input Active W = sdramW
    a.store_le16(0xF61D, 4, 5)    # Pre-Scaler output W = sdramW
    a.store_le16(0xF11C, 4, 5)    # Line buffer W = sdramW
    a.load_be16(0x1DAA, 0, 1)     # InH
    a.store_le16(0xF616, 0, 1)    # Post-Input Active H = InH

    # Scaler SrcW = cropInW (R6:R7), DstW = OutW, SrcH = OutH, DstH = OutH
    a.store_le16(0xF622, 6, 7)    # Scaler SrcW = cropInW
    a.load_be16(0x1DBD, 0, 1)     # OutW (== OutH)
    a.store_le16(0xF624, 0, 1)    # Scaler DstW = OutW
    a.store_le16(0xF626, 0, 1)    # Scaler SrcH = OutH
    a.store_le16(0xF628, 0, 1)    # Scaler DstH = OutH

    # DMA Write Stride: F597 = FE97 = sdramW >> 2 (R4:R5 >>= 2)
    a.shr1_pair(4, 5)
    a.shr1_pair(4, 5)
    a.store_le16(0xF597, 4, 5)
    a.store_le16(0xFE97, 4, 5)

    # DMA Read Crop Width: F599 = FE99 = cropInW >> 2 (R6:R7 >>= 2)
    a.shr1_pair(6, 7)
    a.shr1_pair(6, 7)
    a.store_le16(0xF599, 6, 7)
    a.store_le16(0xFE99, 6, 7)

    # DMA Read X_start: F59E = FE9E = xSdram >> 2 (R2:R3 >>= 2)
    a.shr1_pair(2, 3)
    a.shr1_pair(2, 3)
    a.store_le16(0xF59E, 2, 3)
    a.store_le16(0xFE9E, 2, 3)

    if fast_scanout:
        # v6.0 DMA Arbiter Quantum: 0x0A -> 0x03 unlocks narrow-Hblank (0.47~0.56us) zero-streak scanout
        a.mov_dptr(0xF583)
        a.mov_a_imm(0x03)
        a.movx_dptr_a()
        a.mov_dptr(0xFE83)
        a.movx_dptr_a()

    # Shadow commit + Scaler coefficient reload trigger (0xF620 bit 0, B2:AC80)!
    a.mov_dptr(0xF65E)
    a.clr_a()
    a.movx_dptr_a()
    a.xdata_or(0xF600, 0x01)
    a.xdata_or(0xF620, 0x01)
    a.sjmp("restore_ret")

    a.label("clear_and_restore")
    a.clr_a()
    for reg in (0xF59C, 0xF59D, 0xF59E, 0xF59F, 0xFE9C, 0xFE9D, 0xFE9E, 0xFE9F):
        a.mov_dptr(reg)
        a.movx_dptr_a()
    # Commit cleared X/Y DMA crop offsets to shadow registers (Hybrid non-square NV12 safety)
    a.mov_dptr(0xF65E)
    a.movx_dptr_a()
    if fast_scanout:
        a.mov_dptr(0xF583)
        a.mov_a_imm(0x0A)
        a.movx_dptr_a()
        a.mov_dptr(0xFE83)
        a.movx_dptr_a()
    a.xdata_or(0xF600, 0x01)

    a.label("restore_ret")
    for r in range(7, -1, -1):
        a.pop(r)
    a.pop(0xD0)

    a.label("fast_ret")
    a.ret()
    return a.build()


# ---------------------------------------------------------------------------
# Built-In 8051 Instruction-Level Simulator to Verify Every Injected Stub!
# ---------------------------------------------------------------------------
class Sim8051:
    def __init__(self, code_bank2: bytes, call_mocks: Optional[Dict[int, object]] = None):
        self.code = code_bank2  # 32 KiB mapped at 0x8000..0xFFFF
        self.call_mocks = call_mocks or {}
        self.iram = bytearray(256)
        self.xdata = bytearray(65536)
        self.acc = 0
        self.psw = 0
        self.sp = 0x50
        self.dptr = 0
        self.pc = 0x8000

    def _rb(self, addr: int) -> int:
        if addr < 0x8000 or addr > 0xFFFF:
            raise RuntimeError(f"Sim PC out of Bank 2: 0x{addr:04X}")
        return self.code[addr - 0x8000]

    def _read_dir(self, d: int) -> int:
        if d == 0xE0: return self.acc
        if d == 0xD0: return self.psw
        if d == 0x81: return self.sp
        return self.iram[d]

    def _write_dir(self, d: int, v: int) -> None:
        v &= 0xFF
        if d == 0xE0: self.acc = v
        elif d == 0xD0: self.psw = v
        elif d == 0x81: self.sp = v
        else: self.iram[d] = v

    @property
    def cy(self) -> int: return (self.psw >> 7) & 1
    @cy.setter
    def cy(self, v: int) -> None:
        self.psw = (self.psw | 0x80) if v else (self.psw & 0x7F)

    def set_be16(self, addr: int, val: int) -> None:
        self.xdata[addr] = (val >> 8) & 0xFF
        self.xdata[addr + 1] = val & 0xFF

    def get_le16(self, addr: int) -> int:
        return self.xdata[addr] | (self.xdata[addr + 1] << 8)

    def run_call(self, entry: int, stop_addrs=(), max_steps: int = 2000) -> Tuple[int, int]:
        # Push sentinel return address 0x0000
        self.sp += 1; self.iram[self.sp] = 0x00
        self.sp += 1; self.iram[self.sp] = 0x00
        self.pc = entry
        steps = 0
        while steps < max_steps:
            if self.pc == 0x0000 or self.pc in stop_addrs:
                return self.pc, steps
            op = self._rb(self.pc); self.pc += 1
            steps += 1
            if op == 0x00: continue
            elif op == 0x22:  # RET
                hi = self.iram[self.sp]; self.sp -= 1
                lo = self.iram[self.sp]; self.sp -= 1
                self.pc = (hi << 8) | lo
            elif op == 0x02:  # LJMP
                hi = self._rb(self.pc); lo = self._rb(self.pc + 1); self.pc = (hi << 8) | lo
            elif op == 0x12:  # LCALL
                hi = self._rb(self.pc); lo = self._rb(self.pc + 1); ret = self.pc + 2
                target = (hi << 8) | lo
                if target in self.call_mocks:
                    self.call_mocks[target](self)
                    self.pc = ret
                else:
                    self.sp += 1; self.iram[self.sp] = ret & 0xFF
                    self.sp += 1; self.iram[self.sp] = (ret >> 8) & 0xFF
                    self.pc = target
            elif op == 0x90:  # MOV DPTR, #imm16
                hi = self._rb(self.pc); lo = self._rb(self.pc + 1); self.pc += 2
                self.dptr = (hi << 8) | lo
            elif op == 0xA3: self.dptr = (self.dptr + 1) & 0xFFFF
            elif op == 0xE0: self.acc = self.xdata[self.dptr]
            elif op == 0xF0: self.xdata[self.dptr] = self.acc
            elif op == 0xE4: self.acc = 0
            elif op == 0xC3: self.cy = 0
            elif op == 0x13:  # RRC A
                old_c = self.cy
                self.cy = self.acc & 1
                self.acc = ((self.acc >> 1) | (old_c << 7)) & 0xFF
            elif op == 0x74: self.acc = self._rb(self.pc); self.pc += 1
            elif op == 0xE5: self.acc = self._read_dir(self._rb(self.pc)); self.pc += 1
            elif op == 0xF5: self._write_dir(self._rb(self.pc), self.acc); self.pc += 1
            elif op == 0x24:  # ADD A, #imm
                s = self.acc + self._rb(self.pc); self.pc += 1
                self.cy = 1 if s > 0xFF else 0
                self.acc = s & 0xFF
            elif op == 0x34:  # ADDC A, #imm
                s = self.acc + self._rb(self.pc) + self.cy; self.pc += 1
                self.cy = 1 if s > 0xFF else 0
                self.acc = s & 0xFF
            elif 0xE8 <= op <= 0xEF: self.acc = self.iram[op & 7]
            elif 0xF8 <= op <= 0xFF: self.iram[op & 7] = self.acc
            elif 0x78 <= op <= 0x7F: self.iram[op & 7] = self._rb(self.pc); self.pc += 1
            elif op == 0xC0:  # PUSH dir
                v = self._read_dir(self._rb(self.pc)); self.pc += 1
                self.sp += 1; self.iram[self.sp] = v
            elif op == 0xD0:  # POP dir
                d = self._rb(self.pc); self.pc += 1
                v = self.iram[self.sp]; self.sp -= 1
                self._write_dir(d, v)
            elif op == 0x44: self.acc |= self._rb(self.pc); self.pc += 1
            elif 0x48 <= op <= 0x4F: self.acc |= self.iram[op & 7]
            elif op == 0x54: self.acc &= self._rb(self.pc); self.pc += 1
            elif 0x98 <= op <= 0x9F:  # SUBB A, Rn
                diff = self.acc - self.iram[op & 7] - self.cy
                self.cy = 1 if diff < 0 else 0
                self.acc = diff & 0xFF
            elif op in (0x60, 0x70, 0x40, 0x50, 0x80):
                rel = self._rb(self.pc); self.pc += 1
                off = rel if rel < 128 else rel - 256
                take = (
                    (op == 0x80)
                    or (op == 0x60 and self.acc == 0)
                    or (op == 0x70 and self.acc != 0)
                    or (op == 0x40 and self.cy == 1)
                    or (op == 0x50 and self.cy == 0)
                )
                if take: self.pc = (self.pc + off) & 0xFFFF
            elif op in (0xB4, 0xB5):  # CJNE A, #imm/dir, rel
                rhs = self._rb(self.pc) if op == 0xB4 else self._read_dir(self._rb(self.pc))
                rel = self._rb(self.pc + 1); self.pc += 2
                off = rel if rel < 128 else rel - 256
                self.cy = 1 if self.acc < rhs else 0
                if self.acc != rhs: self.pc = (self.pc + off) & 0xFFFF
            elif 0xB8 <= op <= 0xBF:  # CJNE Rn, #imm, rel
                lhs = self.iram[op & 7]
                rhs = self._rb(self.pc)
                rel = self._rb(self.pc + 1); self.pc += 2
                off = rel if rel < 128 else rel - 256
                self.cy = 1 if lhs < rhs else 0
                if lhs != rhs: self.pc = (self.pc + off) & 0xFFFF
            else:
                raise RuntimeError(f"Unsupported opcode 0x{op:02X} at 0x{self.pc-1:04X}")
        raise RuntimeError(f"Sim exceeded {max_steps} steps at PC=0x{self.pc:04X}")


# ---------------------------------------------------------------------------
# Checksum & Container Helpers
# ---------------------------------------------------------------------------
def compute_checksums(data: bytes) -> Tuple[int, int]:
    hsum = (sum(data[2:12]) + sum(data[16:HEADER_SIZE])) & 0xFFFF
    bsum = sum(data[HEADER_SIZE : HEADER_SIZE + BODY_SIZE]) & 0xFFFF
    return hsum, bsum


def fix_checksums(buf: bytearray) -> Tuple[int, int]:
    hsum, bsum = compute_checksums(buf)
    buf[0x18030] = (hsum >> 8) & 0xFF
    buf[0x18031] = hsum & 0xFF
    buf[0x18032] = (bsum >> 8) & 0xFF
    buf[0x18033] = bsum & 0xFF
    return hsum, bsum


def find_unique(buf: bytes, pat: bytes, start: int, end: int, desc: str) -> int:
    hits = []
    pos = start
    while True:
        idx = buf.find(pat, pos, end)
        if idx < 0:
            break
        hits.append(idx)
        pos = idx + 1
    if len(hits) != 1:
        raise RuntimeError(f"Signature '{desc}' expected 1 match in 0x{start:X}..0x{end:X}, got {len(hits)}: {[hex(x) for x in hits]}")
    return hits[0]


def find_bank2_cave(buf: bytes) -> Tuple[int, int]:
    """Return (file_offset, free_bytes) of trailing 0xFF cave in Bank 2."""
    b2_start = BANK2_FILE_BASE
    b2_end = b2_start + 0x8000
    p = b2_end - 1
    while p >= b2_start and buf[p] == 0xFF:
        p -= 1
    cave_file = p + 1
    # Align up to 16-byte boundary for neatness
    cave_aligned = (cave_file + 15) & ~15
    return cave_aligned, b2_end - cave_aligned


def _build_vs_frame_uncomp(frame_idx: int, w: int, h: int, intervals: List[int]) -> bytes:
    """Build a 42-byte UVC VS_FRAME_UNCOMPRESSED descriptor (NV12, 4 discrete intervals)."""
    assert len(intervals) == 4
    max_fb = (w * h * 3) // 2
    min_fps = round(10_000_000 / max(intervals))
    max_fps = round(10_000_000 / min(intervals))
    min_br = max_fb * 8 * min_fps
    max_br = max_fb * 8 * max_fps
    return struct.pack(
        "<BBBBBHHIIIIB4I",
        42, 0x24, 0x05, frame_idx, 0x00,
        w, h, min_br, max_br, max_fb, intervals[0],
        4, intervals[0], intervals[1], intervals[2], intervals[3],
    )


def _build_vs_frame_mjpeg_from_stock(stock_1080_frame: bytes, frame_idx: int, intervals: List[int]) -> bytes:
    """Trim stock 1920x1080 VS_FRAME_MJPEG to 4 discrete intervals (240/144/120/60fps), preserving stock bitrate/buffer fields."""
    assert len(intervals) == 4 and len(stock_1080_frame) >= 26
    out = bytearray(stock_1080_frame[:26])
    out[0] = 42                 # bLength = 26 + 4*4
    out[3] = frame_idx          # bFrameIndex = 1
    struct.pack_into("<I", out, 21, intervals[0])  # dwDefaultFrameInterval = 41666 (240fps)
    out[25] = 4                 # bFrameIntervalType = 4
    for iv in intervals:
        out.extend(struct.pack("<I", iv))
    return bytes(out)


def _locate_usb3_nv12_lut(buf: bytearray) -> int:
    return _locate_usb3_nv12_lut_with_helpers(buf)[0]


def _locate_usb3_nv12_lut_with_helpers(buf: bytearray) -> Tuple[int, Optional[int], Optional[int]]:
    # Method 1: Authoritative Bank 2 NV12 USB3 LUT lookup extraction (returns entry1_file, fn_w_file, fn_h_file)
    b2_end = BANK2_FILE_BASE + 0x8000
    for i in range(BANK2_FILE_BASE, b2_end - 29):
        if (
            buf[i : i + 5] == b"\xe5\x30\x64\x03\x70"
            and buf[i + 6] == 0x12 and buf[i + 9] == 0x12
            and buf[i + 12 : i + 17] == b"\x75\xf0\x04\xb4\x05"
            and buf[i + 18 : i + 22] == b"\xe5\x31\xa4\x12"
        ):
            fn_addr = (buf[i + 22] << 8) | buf[i + 23]
            if fn_addr >= BANK2_CODE_BASE:
                fn_file = BANK2_FILE_BASE + (fn_addr - BANK2_CODE_BASE)
                if (
                    fn_file + 9 <= b2_end
                    and buf[fn_file] == 0x24 and buf[fn_file + 2 : fn_file + 7] == b"\xf5\x82\xe5\xf0\x34"
                    and buf[fn_file + 8] == 0x22
                ):
                    base_code = (buf[fn_file + 7] << 8) | buf[fn_file + 1]
                    entry1_file = HEADER_SIZE + base_code + 4
                    if buf[entry1_file : entry1_file + len(SIG_LUT_5)] == SIG_LUT_5:
                        fn_h_file: Optional[int] = None
                        if buf[i + 24] == 0x12 and buf[i + 27] == 0x12:
                            h_addr = (buf[i + 28] << 8) | buf[i + 29]
                            if h_addr >= BANK2_CODE_BASE:
                                h_file = BANK2_FILE_BASE + (h_addr - BANK2_CODE_BASE)
                                if (
                                    h_file + 9 <= b2_end
                                    and buf[h_file] == 0x24 and buf[h_file + 2 : h_file + 7] == b"\xf5\x82\xe5\xf0\x34"
                                    and buf[h_file + 8] == 0x22
                                ):
                                    base_h_code = (buf[h_file + 7] << 8) | buf[h_file + 1]
                                    if base_h_code == ((base_code + 2) & 0xFFFF):
                                        fn_h_file = h_file
                        return entry1_file, fn_file, fn_h_file

    # Method 2: 1A0B1C0B layout (two back-to-back 7-entry BE16 LUTs)
    lut_hits = []
    pos = HEADER_SIZE
    while True:
        idx = buf.find(SIG_LUT_7, pos, HEADER_SIZE + 0x8000)
        if idx < 0:
            break
        lut_hits.append(idx)
        pos = idx + 1
    if len(lut_hits) >= 2 and lut_hits[1] - lut_hits[0] == 28:
        return lut_hits[1], None, None

    # Method 3: 5-entry prefix fallback (YUY2 then NV12)
    yuy2 = buf.find(SIG_LUT_5, HEADER_SIZE, HEADER_SIZE + 0x8000)
    nv12 = buf.find(SIG_LUT_5, yuy2 + 20, HEADER_SIZE + 0x8000) if yuy2 >= 0 else -1
    if yuy2 >= 0 and nv12 >= 0 and 20 <= nv12 - yuy2 <= 36:
        return nv12, None, None
    raise RuntimeError("Unable to locate internal USB3 NV12 resolution LUT.")


def _find_usb3_nv12_vs_format(buf: bytearray) -> int:
    cfg_off = _find_usb3_config_desc(buf)
    tot = struct.unpack_from("<H", buf, cfg_off + 2)[0]
    end = cfg_off + tot
    pos = cfg_off
    cur_if = -1
    while pos + 2 <= end:
        ln = buf[pos]
        if ln < 2 or pos + ln > end:
            break
        dt = buf[pos + 1]
        if dt == 0x04 and ln >= 3:
            cur_if = buf[pos + 2]
        elif dt == 0x24 and cur_if == 1 and ln == 0x1B and buf[pos + 2] == 0x04 and buf[pos + 3] == 0x03 and buf[pos + 5 : pos + 21] == GUID_NV12:
            return pos
        pos += ln
    raise RuntimeError("USB3 NV12 VS_FORMAT_UNCOMPRESSED descriptor not found.")


def _patch_timing_slots(buf: bytearray, records: List[tuple], fast_scanout: bool = False) -> List[str]:
    logs = []
    tim_off = find_unique(
        buf, SIG_UNUSED_TIMING_3, HEADER_SIZE, HEADER_SIZE + 0x8000,
        "Output Video Timing Table (unused 1600x1200/1360x768/1280x1024)",
    )
    for slot_rel, ht, vt, w, h, pclk, hz, hde_s, vde_s, hsw, vsw in records:
        if ht - w < 160:
            raise ValueError(f"Timing record {w}x{h} HT={ht} violates Hblank>=160 safety guard!")
        if hde_s + w + 16 > ht:
            raise ValueError(f"Timing record {w}x{h} HDE_Start={hde_s}+W violates HT={ht} front-porch guard!")
        nv12_vt = vt + (h // 2)
        if nv12_vt > 4090:
            raise ValueError(f"Timing record {w}x{h} NV12_VT={nv12_vt} exceeds 12-bit VTG limit 4090!")
        mode_intervals = get_roi_intervals_for_mode(w, h)
        max_fps = round(10_000_000 / mode_intervals[0])
        pclk_max_mhz = ht * nv12_vt * float(max_fps) / 1e6
        pclk_60_mhz = ht * nv12_vt * 60.0 / 1e6
        if pclk_max_mhz > 380.0:
            raise ValueError(f"Timing record {w}x{h} NV12@{max_fps}Hz={pclk_max_mhz:.2f} MHz exceeds 380 MHz single-pixel VTG clock limit!")
        for iv in mode_intervals:
            fps_i = round(10_000_000 / iv)
            pclk_i_mhz = ht * nv12_vt * float(fps_i) / 1e6
            if 312.5 < pclk_i_mhz < 348.0:
                raise ValueError(f"Timing record {w}x{h} NV12@{fps_i}Hz={pclk_i_mhz:.2f} MHz falls in PLL3 VCO dead zone (312.5..348 MHz)!")
        peak_mbs = (w / float(ht)) * pclk_max_mhz
        if peak_mbs > 285.0:
            raise ValueError(f"Timing record {w}x{h} peak FIFO BW={peak_mbs:.1f} MB/s exceeds 285 MB/s silicon ceiling!")
        hblank_us = (ht - w) / pclk_max_mhz
        min_hblank_us = 0.45 if fast_scanout else 0.90
        if (fast_scanout or pclk_max_mhz > 250.0) and hblank_us < min_hblank_us:
            raise ValueError(f"Timing record {w}x{h} Hblank={hblank_us:.3f} us violates >={min_hblank_us:.2f} us Chroma zero-streak floor!")
        off = tim_off + slot_rel * 21
        if off < HEADER_SIZE or off + 21 > HEADER_SIZE + 0x8000 or buf[off] != 0x07:
            raise RuntimeError(f"Output Timing Slot[+{slot_rel}] @ 0x{off:05X} is invalid or out of table bounds.")
        buf[off] = 0x07
        struct.pack_into(">10H", buf, off + 1, ht, vt, w, h, pclk, hz, hde_s, vde_s, hsw, vsw)
        logs.append(
            f"Patched Output Timing Slot[+{slot_rel}] @ 0x{off:05X}: {w}x{h} HT={ht} VT={vt} "
            f"(NV12_VT={nv12_vt}, NV12@{max_fps}Hz={pclk_max_mhz:.2f} MHz, @60Hz={pclk_60_mhz:.2f} MHz)"
        )
    return logs


def patch_uvc_nv12_square_modes(buf: bytearray, modes: List[Tuple[int, int]], intervals: List[int], fast_scanout: bool = False) -> List[str]:
    """
    Hybrid mode: replace USB3 NV12 Frames #3, #4, #5 in-place (len=42, 4 intervals -> zero wTotalLength change!)
    while keeping all other stock resolutions intact.
    """
    if len(modes) != 3 or len(intervals) != 4:
        raise ValueError("Exactly 3 ROI modes and 4 frame intervals required for in-place len=42 slot replacement.")

    logs = []
    fmt_off = _find_usb3_nv12_vs_format(buf)
    num_frames = buf[fmt_off + 4]
    if num_frames < 5:
        raise RuntimeError(f"USB3 NV12 has only {num_frames} frames (need >=5).")
    logs.append(f"Found USB3 NV12 VS_FORMAT_UNCOMPRESSED @ file 0x{fmt_off:05X} (numFrames={num_frames})")

    p = fmt_off + buf[fmt_off]
    patched_frames = 0
    for f_expected in range(1, num_frames + 1):
        ln = buf[p]
        if buf[p + 1] != 0x24 or buf[p + 2] != 0x05 or buf[p + 3] != f_expected:
            raise RuntimeError(f"Unexpected descriptor at 0x{p:05X} while walking NV12 frames (expected Frame#{f_expected})")
        if f_expected in (3, 4, 5):
            if ln != 42 or buf[p + 25] != 4:
                raise RuntimeError(f"NV12 Frame#{f_expected} at 0x{p:05X} has len={ln}, nInt={buf[p+25]} (expected 42, 4)")
            w, h = modes[f_expected - 3]
            old_w, old_h = struct.unpack_from("<HH", buf, p + 5)
            buf[p : p + 42] = _build_vs_frame_uncomp(f_expected, w, h, intervals)
            logs.append(
                f"Patched USB3 NV12 Frame#{f_expected} @ 0x{p:05X}: {old_w}x{old_h} -> {w}x{h} "
                f"(fps={[round(1e7/x) for x in intervals]})"
            )
            patched_frames += 1
        p += ln
    assert patched_frames == 3

    nv12_lut = _locate_usb3_nv12_lut(buf)
    for i, (w, h) in enumerate(modes):
        entry_off = nv12_lut + (2 + i) * 4
        old_w, old_h = struct.unpack_from(">HH", buf, entry_off)
        struct.pack_into(">HH", buf, entry_off, w, h)
        logs.append(f"Patched Internal USB3 NV12 LUT[{2+i}] @ 0x{entry_off:05X}: {old_w}x{old_h} -> {w}x{h}")

    logs.extend(_patch_timing_slots(buf, DEFAULT_ROI_FAST_SCANOUT_TIMING_RECORDS if fast_scanout else DEFAULT_ROI_TIMING_RECORDS, fast_scanout=fast_scanout))
    return logs


def patch_uvc_pure_roi_modes(buf: bytearray, modes: List[Tuple[int, int]], intervals: List[int], fast_scanout: bool = False) -> List[str]:
    """
    Pure-ROI mode: slim USB 3.0 ConfigDesc to expose ONLY:
      - NV12 (bFormatIndex=1, only USB3 format): 640/512/416/320/256 @ 240/144/120/60 fps
    Preserves EP 0x83, IF#2/#3 Audio, IF#4 HID + exact 22-byte HID tail (required by B0:6EA7 dynamic offset).
    HDMI loop-through & USB 2.0 descriptors are 100% untouched.
    """
    if len(modes) != 5 or len(intervals) != 4:
        raise ValueError("Pure-ROI mode requires exactly 5 square NV12 modes and 4 intervals.")

    logs = []
    cfg_off = _find_usb3_config_desc(buf)
    old_total = struct.unpack_from("<H", buf, cfg_off + 2)[0]
    cfg_end = cfg_off + old_total

    # Walk stock ConfigDesc to extract exact slices without hardcoded offsets
    pos = cfg_off
    vs_hdr_off = None
    nv12_fmt_bytes = None
    color_bytes = None
    tail_off = None  # starts at EP 0x83 (bDescriptorType=0x05, bEndpointAddress=0x83)
    cur_if = -1
    while pos < cfg_end:
        ln = buf[pos]
        dt = buf[pos + 1]
        sub = buf[pos + 2] if ln > 2 else 0
        if ln == 0 or pos + ln > cfg_end:
            raise RuntimeError(f"Malformed stock USB3 descriptor at 0x{pos:05X}")
        if dt == 0x04:
            cur_if = buf[pos + 2]
        elif dt == 0x24 and cur_if == 1 and sub == 0x01 and vs_hdr_off is None:
            vs_hdr_off = pos
        elif dt == 0x24 and cur_if == 1 and sub == 0x04 and buf[pos + 5 : pos + 21] == GUID_NV12:
            nv12_fmt_bytes = bytearray(buf[pos : pos + ln])
        elif dt == 0x24 and cur_if == 1 and sub == 0x0D and color_bytes is None:
            color_bytes = bytes(buf[pos : pos + ln])
        elif dt == 0x05 and cur_if == 1 and buf[pos + 2] == 0x83 and tail_off is None:
            tail_off = pos
        pos += ln

    if None in (vs_hdr_off, nv12_fmt_bytes, color_bytes, tail_off):
        raise RuntimeError("Failed to locate required sections inside stock USB 3.0 ConfigDesc.")

    prefix_bytes = bytearray(buf[cfg_off:vs_hdr_off])   # Config(9)+IAD+IF#0 VC+IF#1 VS
    tail_bytes = bytes(buf[tail_off:cfg_end])           # EP 0x83 + Audio IF#2/#3 + HID IF#4 (ends with 22B HID+EP84+SS)

    # Verify exact 22-byte HID tail required by B0:6EA7 (`0x1340 + wTotalLength` -> HID_DESC!)
    if len(tail_bytes) < 22 or tail_bytes[-22] != 9 or tail_bytes[-21] != 0x21:
        raise RuntimeError("Stock USB 3.0 ConfigDesc tail does not end with expected 22-byte HID_DESC+EP84+SS!")

    stock_nv12_frames = nv12_fmt_bytes[4]

    # Build NV12 format descriptor (bFormatIndex=1, 5 square frames @ 240fps)
    nv12_fmt_bytes[3] = 1          # bFormatIndex = 1 (remapped -> 3 internally by Bank 2 hook)
    nv12_fmt_bytes[4] = len(modes) # bNumFrameDescriptors = 5
    nv12_fmt_bytes[22] = 1         # bDefaultFrameIndex = 1 (640x640)
    nv12_block = bytearray(nv12_fmt_bytes)
    for idx, (w, h) in enumerate(modes, start=1):
        nv12_block.extend(_build_vs_frame_uncomp(idx, w, h, get_roi_intervals_for_mode(w, h)))
    nv12_block.extend(color_bytes)

    # Build VS_INPUT_HEADER (14 bytes = 13 fixed + 1 bmaControls for bNumFormats=1)
    vs_hdr = bytearray(buf[vs_hdr_off : vs_hdr_off + 13])
    vs_hdr[0] = 14                 # bLength = 14
    vs_hdr[3] = 1                  # bNumFormats = 1
    vs_hdr.extend(b"\x00")         # bmaControls[0]
    vs_total = len(vs_hdr) + len(nv12_block)
    struct.pack_into("<H", vs_hdr, 4, vs_total)

    new_cfg = bytearray()
    new_cfg.extend(prefix_bytes)
    new_cfg.extend(vs_hdr)
    new_cfg.extend(nv12_block)
    new_cfg.extend(tail_bytes)

    if len(new_cfg) > old_total:
        raise RuntimeError(f"New ConfigDesc ({len(new_cfg)}B) exceeds stock ({old_total}B)!")
    struct.pack_into("<H", new_cfg, 2, len(new_cfg))

    # Write slimmed ConfigDesc & zero-pad freed trailing bytes inside the original 1518B slot
    buf[cfg_off : cfg_off + len(new_cfg)] = new_cfg
    for z in range(cfg_off + len(new_cfg), cfg_end):
        buf[z] = 0x00

    logs.append(
        f"Slimmed USB 3.0 ConfigDesc @ 0x{cfg_off:05X}: wTotalLength {old_total} -> {len(new_cfg)} B "
        f"(1 format: NV12[640/512/416/320/256@240fps]; EP83/Audio/HID preserved intact)"
    )

    # Update default USB3 VS_PROBE/COMMIT interval (30fps -> 240fps) and dwMaxVideoFrameSize (640x640 NV12)
    probe_off = find_unique(buf, SIG_USB3_PROBE_DEF, HEADER_SIZE, HEADER_SIZE + 0x8000, "USB3 Default VS_PROBE template")
    struct.pack_into("<I", buf, probe_off + 4, intervals[0])
    def_fb = (modes[0][0] * modes[0][1] * 3) // 2
    struct.pack_into("<I", buf, probe_off + 18, def_fb)
    logs.append(f"Updated USB3 default VS_PROBE @ 0x{probe_off:05X}: fmt=1(NV12), 640x640 @ 240fps, maxFrameSize={def_fb} B")

    # Update internal USB3 NV12 LUT[0..4] to match the 5 square modes
    nv12_lut, fn_w_file, fn_h_file = _locate_usb3_nv12_lut_with_helpers(buf)
    if stock_nv12_frames >= len(modes):
        for i, (w, h) in enumerate(modes):
            entry_off = nv12_lut + i * 4
            old_w, old_h = struct.unpack_from(">HH", buf, entry_off)
            struct.pack_into(">HH", buf, entry_off, w, h)
            logs.append(f"Patched Internal USB3 NV12 LUT[{i}] @ 0x{entry_off:05X}: {old_w}x{old_h} -> {w}x{h}")
    else:
        if fn_w_file is None or fn_h_file is None:
            raise RuntimeError(
                f"Stock USB3 NV12 descriptor has only {stock_nv12_frames} frame slots and no relocatable LUT helpers found (need >={len(modes)})."
            )
        b0_end = HEADER_SIZE + 0x8000
        p0 = b0_end - 1
        while p0 >= HEADER_SIZE and buf[p0] == 0xFF:
            p0 -= 1
        cave0_file = ((p0 + 1) + 15) & ~15
        need_bytes = 4 + len(modes) * 4
        if cave0_file + need_bytes > b0_end:
            raise RuntimeError("Insufficient Bank 0 cave space to relocate USB3 NV12 LUT.")
        buf[cave0_file : cave0_file + 4] = b"\x00\x00\x00\x00"
        for i, (w, h) in enumerate(modes):
            struct.pack_into(">HH", buf, cave0_file + 4 + i * 4, w, h)
        new_base_code = cave0_file - HEADER_SIZE
        new_base_h_code = new_base_code + 2
        buf[fn_w_file + 1] = new_base_code & 0xFF
        buf[fn_w_file + 7] = (new_base_code >> 8) & 0xFF
        buf[fn_h_file + 1] = new_base_h_code & 0xFF
        buf[fn_h_file + 7] = (new_base_h_code >> 8) & 0xFF
        logs.append(
            f"Relocated Internal USB3 NV12 LUT[0..{len(modes)-1}] to Bank 0 cave @ 0x{cave0_file+4:05X} "
            f"(CODE 0x{new_base_code+4:04X}; fnW=0x{fn_w_file:05X}, fnH=0x{fn_h_file:05X}; stock adjacent LUT untouched)"
        )

    # Patch 5 unused 21-byte Output Video Timing Table slots (skipping 1280x720 & USB2 SD!)
    logs.extend(_patch_timing_slots(buf, PURE_ROI_FAST_SCANOUT_TIMING_RECORDS if fast_scanout else PURE_ROI_TIMING_RECORDS, fast_scanout=fast_scanout))
    return logs


def _find_usb3_config_desc(buf: bytes) -> int:
    """Locate USB 3.0 ConfigDesc header regardless of wTotalLength (`09 02 ?? ?? 05 01 00 80 40 08 0B 00 02 0E 03 00 02`)."""
    tail_sig = SIG_USB3_CFG_HDR[4:]
    hits = []
    pos = HEADER_SIZE
    end = HEADER_SIZE + 0x8000
    while True:
        idx = buf.find(tail_sig, pos, end)
        if idx < 0:
            break
        if idx >= HEADER_SIZE + 4 and buf[idx - 4] == 0x09 and buf[idx - 3] == 0x02:
            hits.append(idx - 4)
        pos = idx + 1
    if len(hits) != 1:
        raise RuntimeError(f"Expected 1 USB 3.0 ConfigDesc in Bank 0, got {len(hits)}: {[hex(x) for x in hits]}")
    return hits[0]


def verify_usb3_config_desc(patched: bytes, pure_roi: bool) -> List[str]:
    """Walk the patched USB 3.0 ConfigDesc byte-by-byte and assert UVC + Audio + HID integrity."""
    cfg_off = _find_usb3_config_desc(patched)
    assert patched[cfg_off] == 9 and patched[cfg_off + 1] == 0x02, f"Missing USB3 ConfigDesc at 0x{cfg_off:05X}"
    tot = struct.unpack_from("<H", patched, cfg_off + 2)[0]
    end = cfg_off + tot
    pos = cfg_off
    cur_if = -1
    if_nums = []
    vs_hdr_wtot = None
    vs_hdr_start = None
    ep83_pos = None
    hid_desc_pos = None
    formats = []
    while pos < end:
        ln = patched[pos]
        dt = patched[pos + 1]
        sub = patched[pos + 2] if ln > 2 else 0
        assert ln >= 2 and pos + ln <= end, f"Descriptor overrun at 0x{pos:05X}"
        if dt == 0x04:
            cur_if = patched[pos + 2]
            if_nums.append(cur_if)
        elif dt == 0x24 and cur_if == 1 and sub == 0x01:
            vs_hdr_start = pos
            vs_hdr_wtot = struct.unpack_from("<H", patched, pos + 4)[0]
            b_num_fmt = patched[pos + 3]
            assert ln == 13 + b_num_fmt, f"VS_INPUT_HEADER len {ln} != 13+{b_num_fmt}"
        elif dt == 0x24 and cur_if == 1 and sub == 0x04:
            formats.append(("NV12" if patched[pos + 5 : pos + 21] == GUID_NV12 else "UNCOMP", patched[pos + 3], []))
        elif dt == 0x24 and cur_if == 1 and sub == 0x06:
            formats.append(("MJPEG", patched[pos + 3], []))
        elif dt == 0x24 and cur_if == 1 and sub in (0x05, 0x07):
            w, h = struct.unpack_from("<HH", patched, pos + 5)
            formats[-1][2].append((patched[pos + 3], w, h))
        elif dt == 0x05 and cur_if == 1 and patched[pos + 2] == 0x83:
            ep83_pos = pos
        elif dt == 0x21 and cur_if == 4:
            hid_desc_pos = pos
        pos += ln

    assert pos == end, "USB3 ConfigDesc length mismatch"
    assert ep83_pos is not None and vs_hdr_start is not None
    assert ep83_pos - vs_hdr_start == vs_hdr_wtot, f"VS_INPUT_HEADER wTotalLength {vs_hdr_wtot} != actual {ep83_pos - vs_hdr_start}"
    assert hid_desc_pos == end - 22, f"HID_DESC offset {hid_desc_pos - cfg_off} != wTotalLength-22 ({tot - 22}) (breaks B0:6EA7!)"
    assert set(if_nums) == {0, 1, 2, 3, 4}, f"Interfaces altered: {if_nums}"

    if pure_roi:
        assert len(formats) == 1
        assert formats[0][0] == "NV12" and formats[0][1] == 1
        assert [(w, h) for _, w, h in formats[0][2]] == PURE_ROI_MODES
        return [f"[DESC OK] Pure-ROI USB3 ConfigDesc verified ({tot}B, IF#0..4 intact, HID_DESC @ end-22 OK, 5x NV12 ROI @ 240fps)"]
    return [f"[DESC OK] Hybrid USB3 ConfigDesc verified ({tot}B, IF#0..4 intact, HID_DESC @ end-22 OK)"]


def normalize_esports_usb_name(name: Optional[str]) -> str:
    clean = (name or "").strip() or DEFAULT_ESPORTS_USB_NAME
    raw = clean.encode("ascii")
    if not (1 <= len(raw) <= 15):
        raise ValueError("Dynamic USB product name must be 1..15 ASCII characters.")
    if clean.lower() in FORBIDDEN_STOCK_USB_NAMES:
        raise ValueError(f"Stock/generic USB name '{clean}' is forbidden; use '{DEFAULT_ESPORTS_USB_NAME}' or a custom name.")
    return clean


def patch_usb_brand_and_serials(buf: bytearray, mode_key: str, s3_digit: str, s2_digit: str, usb_name: str) -> List[str]:
    """Scrub stock static USB strings and assign mode+name-derived 8-char MS2133 USB3/USB2 serials so Windows never serves stale FriendlyName caches."""
    logs: List[str] = []
    # Scan Bank 0 UTF-16LE USB string descriptors
    entries: List[Tuple[int, int, str]] = []
    i = HEADER_SIZE
    end = HEADER_SIZE + 0x4000
    while i < end - 6:
        dlen = buf[i]
        if 6 <= dlen <= 64 and (dlen % 2) == 0 and buf[i + 1] == 0x03 and i + dlen <= HEADER_SIZE + 0x8000:
            chars = []
            ok = True
            for k in range(2, dlen, 2):
                lo, hi = buf[i + k], buf[i + k + 1]
                if hi != 0 or not (0x20 <= lo <= 0x7E):
                    ok = False
                    break
                chars.append(chr(lo))
            if ok and len(chars) >= 2:
                entries.append((i, dlen, "".join(chars)))
                i += dlen
                continue
        i += 1

    def write_str(off: int, orig_dlen: int, val: str) -> None:
        max_c = max(0, (orig_dlen - 2) // 2)
        if len(val) > max_c:
            return
        buf[off] = 2 + len(val) * 2
        buf[off + 1] = 0x03
        for idx in range(max_c):
            buf[off + 2 + idx * 2] = ord(val[idx]) if idx < len(val) else 0x00
            buf[off + 2 + idx * 2 + 1] = 0x00

    for off, dlen, val in entries:
        low = val.lower()
        max_c = (dlen - 2) // 2
        if low == "macrosilicon":
            write_str(off, dlen, DEFAULT_ESPORTS_USB_NAME)
        elif low in FORBIDDEN_STOCK_USB_NAMES:
            repl = usb_name if len(usb_name) <= max_c else DEFAULT_ESPORTS_USB_NAME
            if len(repl) <= max_c:
                write_str(off, dlen, repl)

    # FNV-1a 32-bit folded to 16-bit (matches C# Ms2133FirmwareEngine.ComputeAsciiLowerFnv1a)
    h = 0x811C9DC5
    for ch in f"{mode_key}|{usb_name}".lower():
        h ^= ord(ch) & 0xFF
        h = (h * 0x01000193) & 0xFFFFFFFF
    h16 = ((h ^ (h >> 16)) & 0xFFFF)
    sn3 = f"ACP{s3_digit}{h16:04X}"
    sn2 = f"ACP{s2_digit}{h16:04X}"

    sn_count = 0
    for off, dlen, val in entries:
        if (dlen - 2) // 2 == 8 and (val.isdigit() or val.upper().startswith(("ACP", "ZTK"))):
            write_str(off, dlen, sn3 if sn_count == 0 else sn2)
            sn_count += 1
            if sn_count >= 2:
                break
    if sn_count > 0:
        logs.append(f"Patched USB3/USB2 Serial Numbers -> {sn3} / {sn2} (clears Windows stale FriendlyName cache)")
    return logs


def patch_header_product_name(buf: bytearray, name: str) -> str:
    clean = normalize_esports_usb_name(name)
    raw = clean.encode("ascii")
    slot = bytes([len(raw) + 1]) + raw + bytes([0xFF] * (15 - len(raw)))
    buf[0x10:0x20] = slot
    buf[0x20:0x30] = slot
    return f"Patched Header 0x10..0x2F dynamic Video/Audio name -> \"{clean}\""


def verify_simulation(
    patched: bytes,
    mjpg_cave_pc: Optional[int],
    fmt_cave_pc: Optional[int],
    roi_cave_pc: Optional[int],
    disable_sharp: bool,
    nv12_roi: bool,
    pure_roi: bool = False,
    fast_scanout: bool = False,
    mjpg_dptr: int = 0x2257,
    mjpg_orig_target: int = 0xBD0E,
    fmt_xdata: int = 0x22D5,
    fn_handle: int = 0x33A8,
    fn_speed: int = 0x37EA,
) -> List[str]:
    """Run instruction-level 8051 simulation on the actual patched Bank 2 bytes!"""
    b2 = patched[BANK2_FILE_BASE : BANK2_FILE_BASE + 0x8000]
    results = []

    if mjpg_cave_pc is not None:
        sim = Sim8051(b2)
        sim.acc = 0x01
        sim.dptr = 0x1234
        sim.xdata[0xF04C] = 0x01
        sim.xdata[0xF004] = 0xEF
        sim.xdata[0xF00C] = 0xFB
        sim.xdata[0xF008] = 0x00
        sp0 = sim.sp
        pc_end, steps = sim.run_call(mjpg_cave_pc, stop_addrs=(mjpg_orig_target,))
        assert pc_end == mjpg_orig_target, f"Expected tail-jump to 0x{mjpg_orig_target:04X}, got 0x{pc_end:04X}"
        assert sim.sp == sp0 + 2, f"Expected intact call frame SP={sp0+2}, got {sim.sp}"
        assert sim.acc == 0x01, f"Expected ACC=0x01 preserved, got 0x{sim.acc:02X}"
        assert sim.dptr == mjpg_dptr, f"Expected DPTR=0x{mjpg_dptr:04X}, got 0x{sim.dptr:04X}"
        assert sim.xdata[0xF04C] == 0x05, f"F04C=0x{sim.xdata[0xF04C]:02X}"
        assert sim.xdata[0xF004] == 0xFF, f"F004=0x{sim.xdata[0xF004]:02X}"
        assert sim.xdata[0xF00C] == 0xFF, f"F00C=0x{sim.xdata[0xF00C]:02X}"
        assert sim.xdata[0xF008] == 0x04, f"F008=0x{sim.xdata[0xF008]:02X}"
        results.append(f"[SIM OK] MJPG240 stub @ B2:0x{mjpg_cave_pc:04X} ({steps} insns): F04C/F004/F00C/F008 unlocked, ACC & DPTR=0x{mjpg_dptr:04X} preserved, tail->0x{mjpg_orig_target:04X}")

    if fmt_cave_pc is not None:
        for speed, host_fmt, exp_internal, desc in [
            (5, 1, 3, "USB3 NV12 (host 1 -> internal 3)"),
            (3, 2, 2, "USB2 YUY2 passthrough (host 2 -> internal 2)"),
            (3, 1, 1, "USB2 MJPEG passthrough (host 1 -> internal 1)"),
        ]:
            mocks = {
                fn_handle: lambda s: None,
                fn_speed: (lambda spd: (lambda s: setattr(s, "acc", spd)))(speed),
            }
            sim = Sim8051(b2, call_mocks=mocks)
            sim.xdata[0x130A] = host_fmt
            sim.xdata[fmt_xdata] = 0xAA
            sp0 = sim.sp
            pc_end, steps = sim.run_call(fmt_cave_pc)
            assert pc_end == 0x0000 and sim.sp == sp0
            assert sim.xdata[fmt_xdata] == exp_internal, f"{desc}: got {sim.xdata[fmt_xdata]}, expected {exp_internal}"
        results.append(f"[SIM OK] Format-Remap stub @ B2:0x{fmt_cave_pc:04X}: USB3 1->3(NV12), USB2 passthrough OK (XDATA=0x{fmt_xdata:04X})")

    if roi_cave_pc is not None:
        # Case 1: Non-NV12 (MJPEG) -> must NOT touch DMA/Scaler, only F04C|=1 (+ optional sharp off)
        sim = Sim8051(b2)
        sim.iram[0x30] = 0x01
        sim.xdata[0xF04C] = 0x04
        sim.xdata[0xFC8E] = 0x15
        sim.xdata[0xFC8F] = 0x03
        sim.xdata[0xF59C] = 0xAA
        sp0 = sim.sp
        pc_end, steps = sim.run_call(roi_cave_pc)
        assert pc_end == 0x0000 and sim.sp == sp0
        assert sim.xdata[0xF04C] == 0x05
        if nv12_roi:
            assert sim.xdata[0xF59C] == 0x00 and sim.xdata[0xF59E] == 0x00
            if fast_scanout:
                assert sim.xdata[0xF583] == 0x0A and sim.xdata[0xFE83] == 0x0A
        else:
            assert sim.xdata[0xF59C] == 0xAA
        if disable_sharp:
            assert sim.xdata[0xFC8E] == 0x04 and sim.xdata[0xFC8F] == 0x02
        results.append(f"[SIM OK] Non-NV12 bypass ({steps} insns): F04C|=1, sharp={'OFF' if disable_sharp else 'unchanged'}, stale XY={'cleared' if nv12_roi else 'untouched'}")

        if nv12_roi:
            # Case 2: Non-square NV12 (1920x1080) -> must clear stale X/Y crop offsets, shadow-commit, and skip ROI
            sim = Sim8051(b2)
            sim.iram[0x30] = 0x03; sim.xdata[0xF5BF] = 0x07; sim.xdata[0x1CBA] = 0x01
            sim.set_be16(0x1DA8, 1920); sim.set_be16(0x1DAA, 1080)
            sim.set_be16(0x1DBD, 1920); sim.set_be16(0x1DBF, 1080)
            sim.xdata[0xF59C] = 0x55; sim.xdata[0xF59E] = 0x33
            sim.xdata[0xF65E] = 0xFF; sim.xdata[0xF600] = 0x00
            for r in range(8): sim.iram[r] = 0xA0 + r
            sp0 = sim.sp
            pc_end, steps = sim.run_call(roi_cave_pc)
            assert pc_end == 0x0000 and sim.sp == sp0 and sim.xdata[0xF59C] == 0x00 and sim.xdata[0xF59E] == 0x00
            assert sim.xdata[0xF65E] == 0x00 and (sim.xdata[0xF600] & 0x01) == 1
            if fast_scanout:
                assert sim.xdata[0xF583] == 0x0A and sim.xdata[0xFE83] == 0x0A
            assert all(sim.iram[r] == 0xA0 + r for r in range(8)), "Registers R0..R7 clobbered!"
            results.append(f"[SIM OK] Non-square 1080p NV12 guard ({steps} insns): stale X/Y cleared & shadow-committed, R0..R7 & SP intact")

            # Case 3..8: ALL 5 square NV12 ROI modes at 240Hz (half=1) and 640 at 60Hz (half=0)
            test_cases = [
                (1920, 1080, 640, 1,  960, 240,  80, 220, 110,  80, 320, 640, 0x80, 1),
                (1920, 1080, 512, 1,  960, 240,  64, 284, 142,  88, 256, 512, 0x80, 1),
                (1920, 1080, 416, 1,  960, 240,  52, 332, 166,  94, 208, 416, 0x80, 1),
                (1920, 1080, 320, 1,  960, 240,  40, 380, 190, 100, 160, 320, 0x80, 1),
                (1920, 1080, 256, 1,  960, 240,  32, 412, 206, 104, 128, 256, 0x80, 1),
                (1920, 1080, 640, 0, 1920, 480, 160, 220, 110, 160, 640, 640, 0x82, 0),
            ]
            for inw, inh, out, half, exp_sdram, exp_97, exp_99, exp_y, exp_yc, exp_x, exp_sw, exp_dw, exp_f632, exp_f635 in test_cases:
                sim = Sim8051(b2)
                sim.iram[0x30] = 0x03; sim.xdata[0xF5BF] = 0x07; sim.xdata[0x1CBA] = 0x01; sim.xdata[0x1DE1] = half
                sim.set_be16(0x1DA8, inw); sim.set_be16(0x1DAA, inh)
                sim.set_be16(0x1DBD, out); sim.set_be16(0x1DBF, out)
                sim.xdata[0xF604] = 0x4B; sim.xdata[0xF605] = 0x03; sim.xdata[0xF600] = 0x00; sim.xdata[0xF620] = 0x00; sim.xdata[0xF65E] = 0xFF
                for r in range(8): sim.iram[r] = 0xB0 + r
                sp0 = sim.sp
                pc_end, steps = sim.run_call(roi_cave_pc)
                assert pc_end == 0x0000 and sim.sp == sp0
                assert all(sim.iram[r] == 0xB0 + r for r in range(8)), "Registers R0..R7 clobbered!"
                assert sim.xdata[0xF604] == 0x47 and sim.xdata[0xF605] == 0x33
                assert sim.get_le16(0xF614) == exp_sdram and sim.get_le16(0xF61D) == exp_sdram and sim.get_le16(0xF11C) == exp_sdram
                assert sim.get_le16(0xF616) == inh
                assert sim.get_le16(0xF597) == exp_97 and sim.get_le16(0xFE97) == exp_97
                assert sim.get_le16(0xF599) == exp_99 and sim.get_le16(0xFE99) == exp_99
                assert sim.get_le16(0xF59C) == exp_y and sim.get_le16(0xFE9C) == exp_yc
                assert sim.get_le16(0xF59E) == exp_x and sim.get_le16(0xFE9E) == exp_x
                assert sim.get_le16(0xF622) == exp_sw and sim.get_le16(0xF624) == exp_dw
                assert sim.get_le16(0xF626) == out and sim.get_le16(0xF628) == out
                assert sim.xdata[0xF632] == exp_f632 and sim.xdata[0xF633] == 0x82
                assert (sim.xdata[0xF635] & 0x01) == exp_f635
                assert sim.xdata[0xF65E] == 0x00 and (sim.xdata[0xF600] & 0x01) == 1 and (sim.xdata[0xF620] & 0x01) == 1
                if fast_scanout:
                    assert sim.xdata[0xF583] == 0x03 and sim.xdata[0xFE83] == 0x03
                results.append(
                    f"[SIM OK] {inw}x{inh} (half={half}) -> {out}x{out} NV12 ({steps} insns): "
                    f"F614={exp_sdram} F597={exp_97} F599={exp_99} Y={exp_y}/{exp_yc} X={exp_x} H={exp_sw}->{exp_dw} F632=0x{exp_f632:02X} F635={exp_f635}"
                )

    if pure_roi:
        # Simulate Bank 2 USB3 NV12 LUT helpers (fnW/fnH) directly for bFrameIndex=1..7!
        b2_end = BANK2_FILE_BASE + 0x8000
        for i in range(BANK2_FILE_BASE, b2_end - 29):
            if (
                patched[i : i + 5] == b"\xe5\x30\x64\x03\x70"
                and patched[i + 6] == 0x12 and patched[i + 9] == 0x12
                and patched[i + 12 : i + 17] == b"\x75\xf0\x04\xb4\x05"
                and patched[i + 18 : i + 22] == b"\xe5\x31\xa4\x12"
                and patched[i + 24] == 0x12 and patched[i + 27] == 0x12
            ):
                fn_w_pc = (patched[i + 22] << 8) | patched[i + 23]
                fn_h_pc = (patched[i + 28] << 8) | patched[i + 29]
                if fn_w_pc >= BANK2_CODE_BASE and fn_h_pc >= BANK2_CODE_BASE:
                    for f_idx, (exp_w, exp_h) in enumerate(PURE_ROI_MODES, start=1):
                        sim_w = Sim8051(b2)
                        sim_w.acc = (f_idx * 4) & 0xFF
                        sim_w.iram[0xF0] = (f_idx * 4) >> 8
                        pc_end, _ = sim_w.run_call(fn_w_pc)
                        assert pc_end == 0x0000
                        w_code = (sim_w.acc << 8) | sim_w.iram[0x82]
                        got_w = struct.unpack_from(">H", patched, HEADER_SIZE + w_code)[0]

                        sim_h = Sim8051(b2)
                        sim_h.acc = (f_idx * 4) & 0xFF
                        sim_h.iram[0xF0] = (f_idx * 4) >> 8
                        pc_end, _ = sim_h.run_call(fn_h_pc)
                        assert pc_end == 0x0000
                        h_code = (sim_h.acc << 8) | sim_h.iram[0x82]
                        got_h = struct.unpack_from(">H", patched, HEADER_SIZE + h_code)[0]
                        assert (got_w, got_h) == (exp_w, exp_h), (
                            f"USB3 NV12 LUT Frame#{f_idx}: got {got_w}x{got_h}, expected {exp_w}x{exp_h}"
                        )
                    results.append(
                        f"[SIM OK] USB3 NV12 LUT helpers fnW=B2:0x{fn_w_pc:04X} / fnH=B2:0x{fn_h_pc:04X}: "
                        f"all {len(PURE_ROI_MODES)} modes verified via 8051 simulation"
                    )
                    break

    results.extend(verify_usb3_config_desc(patched, pure_roi))
    return results


def patch_firmware(
    stock_bytes: bytes,
    fix_mjpg240: bool = True,
    disable_sharpening: bool = False,
    nv12_square_roi: bool = False,
    pure_roi: bool = False,
    fast_scanout: bool = False,
    edid_bytes: Optional[bytes] = None,
    usb_name: Optional[str] = DEFAULT_ESPORTS_USB_NAME,
    lock_loopout_edid: Optional[bool] = None,
) -> Tuple[bytes, List[str]]:
    if pure_roi:
        nv12_square_roi = True
    if lock_loopout_edid is None:
        lock_loopout_edid = bool(pure_roi or edid_bytes is not None)
    if len(stock_bytes) < CONTAINER_SIZE:
        raise ValueError(f"Input too small ({len(stock_bytes)} < {CONTAINER_SIZE})")
    if stock_bytes[: len(HEADER_MAGIC)] != HEADER_MAGIC:
        raise ValueError("Invalid MS2133 3C C3 header magic.")

    orig_hsum = (stock_bytes[0x18030] << 8) | stock_bytes[0x18031]
    orig_bsum = (stock_bytes[0x18032] << 8) | stock_bytes[0x18033]
    calc_h, calc_b = compute_checksums(stock_bytes)
    if orig_hsum != calc_h or orig_bsum != calc_b:
        raise ValueError(f"Stock image checksum invalid (Hdr {orig_hsum:04X}!={calc_h:04X} or Body {orig_bsum:04X}!={calc_b:04X})")

    buf = bytearray(stock_bytes)
    logs: List[str] = []

    cave_file, cave_free = find_bank2_cave(buf)
    cave_pc = BANK2_CODE_BASE + (cave_file - BANK2_FILE_BASE)
    logs.append(f"Bank 2 Code Cave: file 0x{cave_file:05X} (B2:0x{cave_pc:04X}), {cave_free} bytes free")

    mjpg_cave_pc: Optional[int] = None
    mjpg_dptr: int = 0x2257
    mjpg_orig_target: int = 0xBD0E
    fmt_cave_pc: Optional[int] = None
    fmt_xdata: int = 0x22D5
    fn_handle: int = 0x33A8
    fn_speed: int = 0x37EA
    roi_cave_pc: Optional[int] = None

    # 1. Permanent 1080p240 MJPG Clock-Gate Fix (idempotent if already present)
    if fix_mjpg240:
        sig_file, call_file, mjpg_dptr, mjpg_orig_target = find_mjpg_call_site(buf)
        call_pc = BANK2_CODE_BASE + (call_file - BANK2_FILE_BASE)
        if is_mjpg_clock_fix_applied(buf, mjpg_orig_target):
            mjpg_cave_pc = mjpg_orig_target
            stub_file = BANK2_FILE_BASE + (mjpg_cave_pc - BANK2_CODE_BASE)
            mjpg_orig_target = (buf[stub_file + 36] << 8) | buf[stub_file + 37]
            logs.append(f"MJPG240 clock fix already present: B2:0x{call_pc:04X} -> B2:0x{mjpg_cave_pc:04X} (tail->0x{mjpg_orig_target:04X})")
        else:
            mjpg_cave_pc = cave_pc
            stub = build_mjpg_clock_fix_stub(mjpg_cave_pc, mjpg_orig_target, mjpg_dptr)
            if len(stub) > cave_free:
                raise RuntimeError("Insufficient Bank 2 cave space for MJPG stub.")
            buf[cave_file : cave_file + len(stub)] = stub
            buf[call_file : call_file + 3] = bytes([0x12, (mjpg_cave_pc >> 8) & 0xFF, mjpg_cave_pc & 0xFF])
            logs.append(
                f"Injected MJPG240 clock fix: B2:0x{call_pc:04X} (file 0x{call_file:05X}) LCALL 0x{mjpg_orig_target:04X} -> LCALL 0x{mjpg_cave_pc:04X} ({len(stub)} B, DPTR=0x{mjpg_dptr:04X})"
            )
            advance = (len(stub) + 15) & ~15
            cave_file += advance
            cave_pc += advance
            cave_free -= advance

    # 2. Pure-ROI Format Index Remap Hook (host USB3 bFormatIndex 1 -> internal 3 NV12)
    if pure_roi:
        fmt_hook_file, fmt_xdata, fn_handle, fn_speed = find_uvc_fmt_commit_site(buf)
        fmt_hook_pc = BANK2_CODE_BASE + (fmt_hook_file - BANK2_FILE_BASE)
        fmt_cave_pc = cave_pc
        stub = build_fmt_remap_stub(fmt_cave_pc, fmt_xdata, fn_handle, fn_speed)
        if len(stub) > cave_free:
            raise RuntimeError("Insufficient Bank 2 cave space for format remap stub.")
        buf[cave_file : cave_file + len(stub)] = stub
        buf[fmt_hook_file : fmt_hook_file + 8] = bytes([0x12, (fmt_cave_pc >> 8) & 0xFF, fmt_cave_pc & 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00])
        logs.append(
            f"Injected Pure-ROI Format Remap hook: B2:0x{fmt_hook_pc:04X} (file 0x{fmt_hook_file:05X}) -> LCALL 0x{fmt_cave_pc:04X} ({len(stub)} B, XDATA=0x{fmt_xdata:04X})"
        )
        advance = (len(stub) + 15) & ~15
        cave_file += advance
        cave_pc += advance
        cave_free -= advance

    # 3. Mode Commit Hook (Sharpening Off and/or NV12 Square 240fps ROI)
    if disable_sharpening or nv12_square_roi:
        hook_file = find_unique(buf, SIG_MODE_ENABLE, BANK2_FILE_BASE, BANK2_FILE_BASE + 0x8000, "B2 Mode Commit F04C|=1")
        hook_pc = BANK2_CODE_BASE + (hook_file - BANK2_FILE_BASE)
        roi_cave_pc = cave_pc
        stub = build_mode_commit_hook_stub(roi_cave_pc, disable_sharpening, nv12_square_roi, fast_scanout=fast_scanout)
        if len(stub) > cave_free:
            raise RuntimeError("Insufficient Bank 2 cave space for ROI/Sharpening stub.")
        buf[cave_file : cave_file + len(stub)] = stub
        buf[hook_file : hook_file + 7] = bytes([0x12, (roi_cave_pc >> 8) & 0xFF, roi_cave_pc & 0xFF, 0x00, 0x00, 0x00, 0x00])
        logs.append(
            f"Injected Mode Commit hook: B2:0x{hook_pc:04X} (file 0x{hook_file:05X}) -> LCALL 0x{roi_cave_pc:04X} ({len(stub)} B; sharpOff={disable_sharpening}, nv12Roi={nv12_square_roi}, fastScanoutV6={fast_scanout})"
        )
        advance = (len(stub) + 15) & ~15
        cave_file += advance
        cave_pc += advance
        cave_free -= advance

    # 4. USB 3.0 Descriptors, Internal LUT & Output Video Timing Table
    if pure_roi:
        logs.extend(patch_uvc_pure_roi_modes(buf, PURE_ROI_MODES, DEFAULT_ROI_INTERVALS, fast_scanout=fast_scanout))
    elif nv12_square_roi:
        logs.extend(patch_uvc_nv12_square_modes(buf, DEFAULT_ROI_MODES, DEFAULT_ROI_INTERVALS, fast_scanout=fast_scanout))

    # 5. Optional Embedded EDID Replacement
    if edid_bytes is not None:
        if len(edid_bytes) != 256 or edid_bytes[:8] != b"\x00\xff\xff\xff\xff\xff\xff\x00":
            raise ValueError("Invalid 256-byte EDID block.")
        norm_edid = bytearray(edid_bytes)
        if norm_edid[126] != 1:
            norm_edid[126] = 1
            norm_edid[127] = (256 - (sum(norm_edid[:127]) & 0xFF)) & 0xFF
        edid_off = find_unique(buf, b"\x00\xff\xff\xff\xff\xff\xff\x00", HEADER_SIZE, HEADER_SIZE + 0x8000, "Embedded Bank 0 EDID")
        buf[edid_off : edid_off + 256] = norm_edid
        logs.append(f"Replaced embedded 256B EDID @ file 0x{edid_off:05X}")

    # 5b. Lock Embedded EDID on HDMI Loop-Out (bypass stock 0x18034 EDID merger SEC:8F08 that corrupts custom/imported EDIDs)
    if lock_loopout_edid:
        plug_off, unplug_off, already_locked = find_loopout_edid_merge_sites(buf)
        plug_pc = BANK2_CODE_BASE + (plug_off - BANK2_FILE_BASE)
        unplug_pc = BANK2_CODE_BASE + (unplug_off - BANK2_FILE_BASE)
        if already_locked:
            logs.append(f"Loop-out EDID lock already present: B2:0x{plug_pc:04X} / B2:0x{unplug_pc:04X}")
        else:
            buf[plug_off : plug_off + 3] = b"\x80\x15\x00"
            buf[unplug_off : unplug_off + 3] = b"\x00\x00\x00"
            logs.append(
                f"Injected Loop-out EDID lock: B2:0x{plug_pc:04X} (SJMP +0x15) / B2:0x{unplug_pc:04X} (3x NOP); "
                f"HDMI 2.0 SCDC TX handshake preserved intact"
            )

    # 6. Mandatory Branded USB Name (Header 0x10..0x2F, defaults to AutoCap, rejects stock names)
    clean_name = normalize_esports_usb_name(usb_name or DEFAULT_ESPORTS_USB_NAME)
    logs.append(patch_header_product_name(buf, clean_name))
    mode_key = ("E60" if fast_scanout else "ESP6") if pure_roi else (("H60" if fast_scanout else "HYB3") if nv12_square_roi else ("TUN" if disable_sharpening else "STD"))
    s3_d, s2_d = ("2", "3") if pure_roi else (("4", "5") if nv12_square_roi else (("6", "7") if disable_sharpening else ("0", "1")))
    logs.extend(patch_usb_brand_and_serials(buf, mode_key, s3_d, s2_d, clean_name))

    # 7. Recalculate dual 16-bit checksums & verify untouched tail
    new_h, new_b = fix_checksums(buf)
    logs.append(f"Updated checksums: Hdr 0x{orig_hsum:04X} -> 0x{new_h:04X}, Body 0x{orig_bsum:04X} -> 0x{new_b:04X}")

    patched = bytes(buf)
    if patched[CONTAINER_SIZE:] != stock_bytes[CONTAINER_SIZE:]:
        raise RuntimeError("INTERNAL ERROR: Bytes >= 0x18034 were modified!")

    diff_offs = [i for i in range(len(patched)) if patched[i] != stock_bytes[i]]
    sectors = sorted({i // 4096 for i in diff_offs})
    logs.append(
        f"Diff summary: {len(diff_offs)} bytes changed across {len(sectors)} 4KiB sector(s): "
        + ", ".join(f"0x{s*4096:05X}" for s in sectors)
    )
    logs.append(f"Patched SHA-256: {hashlib.sha256(patched).hexdigest()}")

    # 8. Run built-in 8051 instruction-level simulator & USB descriptor verifier!
    logs.extend(
        verify_simulation(
            patched,
            mjpg_cave_pc,
            fmt_cave_pc,
            roi_cave_pc,
            disable_sharpening,
            nv12_square_roi,
            pure_roi,
            fast_scanout=fast_scanout,
            mjpg_dptr=mjpg_dptr,
            mjpg_orig_target=mjpg_orig_target,
            fmt_xdata=fmt_xdata,
            fn_handle=fn_handle,
            fn_speed=fn_speed,
        )
    )
    return patched, logs


def main() -> int:
    ap = argparse.ArgumentParser(description="MS2133 Signature-Based 8051 ROI & MJPG240 Firmware Patcher")
    ap.add_argument("input_bin", help="Verified stock MS2133 flash dump (.bin)")
    ap.add_argument("output_bin", help="Output patched firmware (.bin)")
    ap.add_argument("--no-mjpg240", action="store_true", help="Disable permanent 1080p240 MJPG clock-gate fix")
    ap.add_argument("--disable-sharpening", action="store_true", help="Disable hardware sharpening halo by default")
    ap.add_argument("--nv12-roi", action="store_true", help="Hybrid mode: inject 640/416/320 NV12 ROI while keeping stock resolutions")
    ap.add_argument("--pure-roi", action="store_true", help="Pure-ROI mode: expose ONLY 640/512/416/320/256@240fps NV12")
    ap.add_argument("--fast-scanout", action="store_true", help="Experimental v4 Fast-Scanout timing (higher VT/PCLK <= 276.5 MHz to cut scanout latency by ~1.3-2.6ms)")
    ap.add_argument("--edid", help="Optional 256-byte EDID .bin to replace embedded Bank 0 EDID")
    ap.add_argument("--lock-loopout-edid", dest="lock_loopout_edid", action="store_true", default=None, help="Lock embedded EDID when HDMI loop-out monitor is attached (default ON for --pure-roi or --edid)")
    ap.add_argument("--no-lock-loopout-edid", dest="lock_loopout_edid", action="store_false", help="Keep stock HDMI loop-out EDID merger enabled")
    ap.add_argument("--usb-name", default=DEFAULT_ESPORTS_USB_NAME, help=f"1..15 ASCII USB Video/Audio display name (default: {DEFAULT_ESPORTS_USB_NAME}, stock names forbidden)")
    args = ap.parse_args()

    stock = Path(args.input_bin).read_bytes()
    edid = Path(args.edid).read_bytes() if args.edid else None
    patched, logs = patch_firmware(
        stock,
        fix_mjpg240=not args.no_mjpg240,
        disable_sharpening=args.disable_sharpening,
        nv12_square_roi=args.nv12_roi,
        pure_roi=args.pure_roi,
        fast_scanout=args.fast_scanout,
        edid_bytes=edid,
        usb_name=args.usb_name,
        lock_loopout_edid=args.lock_loopout_edid,
    )
    Path(args.output_bin).write_bytes(patched)
    for line in logs:
        print(line)
    print(f"Wrote verified patched firmware: {args.output_bin} ({len(patched)} bytes)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
