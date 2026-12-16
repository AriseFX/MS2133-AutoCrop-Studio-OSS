#!/usr/bin/env python3
"""
MS2133-AutoCrop-Studio Phase 1 Hardware Lab CLI
-----------------------------------------------
Zero-flash-risk MS2133 HID diagnostics, SPI Flash double-read backup,
B5/B6 live register dump/diff, sharpening toggle, and live hardware ROI crop lab.

Supports:
  - Windows (zero external dependencies via native Win32 setupapi/hid/kernel32 ctypes)
  - macOS / Linux (via `pip install hidapi`, module `hid`)

Protocol verified against MS2133 stock / U3-ROM / ROI_V0.10 firmware & ms2133-webhid-flasher.
"""

from __future__ import annotations

import argparse
import contextlib
import ctypes
import hashlib
import json
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Callable, Dict, Iterator, List, Optional, Tuple

VID_MS2133 = 0x345F
PIDS_MS2133 = (0x2133, 0x0001)
REPORT_ID_CMD = 0x01
REPORT_ID_BULK = 0x03

# Key register blocks for snapshot dump & diff
REGISTER_BLOCKS: List[Tuple[str, int, int]] = [
    ("hdmi_uvc_1da8",     0x1DA8, 0x3A),   # 0x1DA8..0x1DE1 (HDMI InW/InH/PCLK/Hz, UVC OutW/OutH, 0x1DE1 half-width flag)
    ("clk_gates_f000",    0xF000, 0x4E),   # 0xF000..0xF04D (MJPEG/video clock gates F004/F008/F00C/F04C)
    ("dma_ch0_luma_f580", 0xF580, 0x41),   # 0xF580..0xF5C0 (includes F58A status, F597..F59F crop, F5BF enable)
    ("video_pipe_f600",   0xF600, 0x64),   # 0xF600..0xF663 (shadow commit, active W/H, scaler, bypass, timing/fine-crop)
    ("procamp_fc80",      0xFC80, 0x15),   # 0xFC80..0xFC94 (sharpening 0xFC8E/0xFC8F, proc-amp)
    ("mjpeg_dma_fe00",    0xFE00, 0xC0),   # 0xFE00..0xFEBF (output encoder 0xFE00..27, stock 0xFE30..67, chroma DMA 0xFE80..BF)
]

# Extended v4 Low-Latency / Genlock Sync register blocks (0xF580..0xF5FF, 0xF600..0xF66F, 0xFE00..0xFEBF)
V4_SYNC_BLOCKS: List[Tuple[str, int, int]] = [
    ("hdmi_uvc_1da8",     0x1DA8, 0x3A),
    ("clk_gates_f000",    0xF000, 0x50),
    ("dma_ch0_full_f580", 0xF580, 0x80),   # full 0xF580..0xF5FF (DMA base addrs + ping-pong + F5C0..F5FF)
    ("video_pipe_f600",   0xF600, 0x70),   # full 0xF600..0xF66F (timing + Genlock F636/F637/F65A..F66F)
    ("procamp_fc80",      0xFC80, 0x15),
    ("dma_ch1_full_fe00", 0xFE00, 0xC0),   # full 0xFE00..0xFEBF (output ctrl + Ch1 DMA)
]

# NV12-corrected v4 Fast-Scanout presets (all Hblank>=160, real NV12 PCLK = HT*(VT+H/2)*FPS <= 288 MHz; 960 runs @ 144Hz, others @ 240Hz)
V4_FAST_SCANOUT_PRESETS: Dict[int, Tuple[int, int, int]] = {
    # size: (ht, v3_vt, v4_vt)
    960: (1200, 988, 1168),
    800: (960, 828, 848),
    640: (800, 668, 1120),
    512: (672, 552, 1280),
    416: (576, 456, 1344),
    320: (560, 360, 1440),
    256: (640, 320, 1280),
}

REGISTER_NOTES: Dict[int, str] = {
    0x1DA8: "HDMI Input Width [BE HI]",
    0x1DA9: "HDMI Input Width [BE LO]",
    0x1DAA: "HDMI Input Height [BE HI]",
    0x1DAB: "HDMI Input Height [BE LO]",
    0x1DAC: "HDMI PCLK x100 MHz [BE HI]",
    0x1DAE: "HDMI Refresh x100 Hz [BE HI]",
    0x1DBD: "UVC Output Width [BE HI]",
    0x1DBF: "UVC Output Height [BE HI]",
    0x1DE1: "SDRAM Half-Width Mode Flag (1=960px @ 240Hz)",
    0xF004: "MJPEG Reset/Clock Gate (bit4=unlock)",
    0xF008: "MJPEG Bus/Core Gate (bit2=unlock)",
    0xF00C: "MJPEG Engine Clock Gate (bit2=unlock)",
    0xF04C: "Top Video/MJPEG Clock Gate (bit0=pipe, bit2=mjpg)",
    0xF11C: "Line Buffer Width [LO]",
    0xF11D: "Line Buffer Width [HI]",
    0xF581: "DMA Ch0 Mode (0x2A normal / 0x22 mode2)",
    0xF58A: "DMA Ch0 Status (bit2=streaming active)",
    0xF597: "DMA Ch0 Write Stride>>2 [LO] (sdramW>>2)",
    0xF598: "DMA Ch0 Write Stride>>2 [HI]",
    0xF599: "DMA Ch0 Read CropW>>2 [LO] (cropInW>>2)",
    0xF59A: "DMA Ch0 Read CropW>>2 [HI]",
    0xF59C: "DMA Ch0 ROI Y_start [LO]",
    0xF59D: "DMA Ch0 ROI Y_start [HI]",
    0xF59E: "DMA Ch0 ROI X_start>>2 [LO]",
    0xF59F: "DMA Ch0 ROI X_start>>2 [HI]",
    0xF5BF: "DMA Frame-Buffer Enable (0x07 on / 0x00 off)",
    0xF600: "Video Pipe Shadow Commit (bit0=commit)",
    0xF610: "Input Active W [LO]",
    0xF611: "Input Active W [HI]",
    0xF612: "Input Active H [LO]",
    0xF613: "Input Active H [HI]",
    0xF614: "Post-Input Active W [LO]",
    0xF615: "Post-Input Active W [HI]",
    0xF616: "Post-Input Active H [LO]",
    0xF617: "Post-Input Active H [HI]",
    0xF61D: "Pre-Scaler Out W [LO]",
    0xF61E: "Pre-Scaler Out W [HI]",
    0xF620: "Scaler Coefficient Reload Trigger (bit0=reload)",
    0xF622: "Scaler Src W [LO]",
    0xF623: "Scaler Src W [HI]",
    0xF624: "Scaler Dst W [LO]",
    0xF625: "Scaler Dst W [HI]",
    0xF626: "Scaler Src H [LO]",
    0xF627: "Scaler Src H [HI]",
    0xF628: "Scaler Dst H [LO]",
    0xF629: "Scaler Dst H [HI]",
    0xF632: "H-Scaler Ctrl (bit1=Bypass, bit7=Master)",
    0xF633: "V-Scaler Ctrl (bit1=Bypass, bit7=Master)",
    0xF635: "H-Scaler Upscale Mode (bit0=1 for 2x half-width restore)",
    0xF638: "Output HTotal [LO]",
    0xF639: "Output HTotal [HI]",
    0xF63A: "Output VTotal [LO]",
    0xF63B: "Output VTotal [HI]",
    0xF640: "Output HDE Start [LO]",
    0xF642: "Output HDE End [LO]",
    0xF648: "Fine Crop H-Start (0x60 + X%4) [LO]",
    0xF649: "Fine Crop H-Start [HI]",
    0xF64A: "Fine Crop H-End (OutW + 0x60 + X%4) [LO]",
    0xF64B: "Fine Crop H-End [HI]",
    0xF65E: "Shadow Commit Pre-Clear (0x00)",
    0xFC8E: "Sharpening Ctrl (ANL #0xEE disables halo)",
    0xFC8F: "Sharpening Aux (ANL #0xFE)",
    0xFE20: "UVC/MJPEG Output Control (bit0=enable)",
    0xFE8A: "DMA Ch1 Status (bit2=streaming active)",
    0xFE97: "DMA Ch1 Write Stride>>2 [LO] (sdramW>>2)",
    0xFE98: "DMA Ch1 Write Stride>>2 [HI]",
    0xFE99: "DMA Ch1 Read CropW>>2 [LO] (cropInW>>2)",
    0xFE9A: "DMA Ch1 Read CropW>>2 [HI]",
    0xFE9C: "DMA Ch1 ROI Chroma Y_start>>1 [LO]",
    0xFE9D: "DMA Ch1 ROI Chroma Y_start>>1 [HI]",
    0xFE9E: "DMA Ch1 ROI X_start>>2 [LO]",
    0xFE9F: "DMA Ch1 ROI X_start>>2 [HI]",
}


@dataclass
class HidDeviceDescriptor:
    path: str
    vendor_id: int
    product_id: int
    product_string: str
    manufacturer_string: str
    feature_report_len: int  # includes report ID byte on Win32; 0 if unknown on hidapi


# ---------------------------------------------------------------------------
# Pure Python Win32 HID Backend (Zero pip dependencies on Windows!)
# ---------------------------------------------------------------------------
class Win32HidTransport:
    def __init__(self, path: str, feature_report_len: int):
        self.path = path
        self.feature_report_len = max(9, feature_report_len)
        self._handle = None

    @staticmethod
    def enumerate() -> List[HidDeviceDescriptor]:
        import ctypes.wintypes as wt

        hid = ctypes.windll.hid
        setupapi = ctypes.windll.setupapi
        kernel32 = ctypes.windll.kernel32

        class GUID(ctypes.Structure):
            _fields_ = [
                ("Data1", ctypes.c_uint32),
                ("Data2", ctypes.c_uint16),
                ("Data3", ctypes.c_uint16),
                ("Data4", ctypes.c_ubyte * 8),
            ]

        class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
            _fields_ = [
                ("cbSize", wt.DWORD),
                ("InterfaceClassGuid", GUID),
                ("Flags", wt.DWORD),
                ("Reserved", ctypes.c_void_p),
            ]

        class HIDD_ATTRIBUTES(ctypes.Structure):
            _fields_ = [
                ("Size", wt.ULONG),
                ("VendorID", ctypes.c_ushort),
                ("ProductID", ctypes.c_ushort),
                ("VersionNumber", ctypes.c_ushort),
            ]

        class HIDP_CAPS(ctypes.Structure):
            _fields_ = [
                ("Usage", ctypes.c_ushort),
                ("UsagePage", ctypes.c_ushort),
                ("InputReportByteLength", ctypes.c_ushort),
                ("OutputReportByteLength", ctypes.c_ushort),
                ("FeatureReportByteLength", ctypes.c_ushort),
                ("Reserved", ctypes.c_ushort * 17),
                ("NumberLinkCollectionNodes", ctypes.c_ushort),
                ("NumberInputButtonCaps", ctypes.c_ushort),
                ("NumberInputValueCaps", ctypes.c_ushort),
                ("NumberInputDataIndices", ctypes.c_ushort),
                ("NumberOutputButtonCaps", ctypes.c_ushort),
                ("NumberOutputValueCaps", ctypes.c_ushort),
                ("NumberOutputDataIndices", ctypes.c_ushort),
                ("NumberFeatureButtonCaps", ctypes.c_ushort),
                ("NumberFeatureValueCaps", ctypes.c_ushort),
                ("NumberFeatureDataIndices", ctypes.c_ushort),
            ]

        hid_guid = GUID()
        hid.HidD_GetHidGuid(ctypes.byref(hid_guid))

        DIGCF_PRESENT = 0x02
        DIGCF_DEVICEINTERFACE = 0x10
        setupapi.SetupDiGetClassDevsW.restype = ctypes.c_void_p
        dev_info = setupapi.SetupDiGetClassDevsW(
            ctypes.byref(hid_guid), None, None, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        )
        INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
        if dev_info == INVALID_HANDLE_VALUE:
            return []

        results: List[HidDeviceDescriptor] = []
        try:
            idx = 0
            while True:
                iface = SP_DEVICE_INTERFACE_DATA()
                iface.cbSize = ctypes.sizeof(iface)
                if not setupapi.SetupDiEnumDeviceInterfaces(
                    ctypes.c_void_p(dev_info), None, ctypes.byref(hid_guid), idx, ctypes.byref(iface)
                ):
                    break
                idx += 1

                req_size = wt.DWORD(0)
                setupapi.SetupDiGetDeviceInterfaceDetailW(
                    ctypes.c_void_p(dev_info), ctypes.byref(iface), None, 0, ctypes.byref(req_size), None
                )
                if req_size.value == 0:
                    continue

                buf = ctypes.create_string_buffer(req_size.value)
                # cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8 on 64-bit, 6 on 32-bit
                cb_size = 8 if ctypes.sizeof(ctypes.c_void_p) == 8 else 6
                ctypes.memmove(buf, ctypes.byref(wt.DWORD(cb_size)), 4)
                if not setupapi.SetupDiGetDeviceInterfaceDetailW(
                    ctypes.c_void_p(dev_info), ctypes.byref(iface), buf, req_size.value, None, None
                ):
                    continue

                path = ctypes.wstring_at(ctypes.addressof(buf) + 4)

                # Open with share R/W, access 0 for attributes/caps query
                kernel32.CreateFileW.restype = ctypes.c_void_p
                handle = kernel32.CreateFileW(path, 0, 3, None, 3, 0, None)
                if handle == INVALID_HANDLE_VALUE:
                    continue
                try:
                    attrs = HIDD_ATTRIBUTES()
                    attrs.Size = ctypes.sizeof(attrs)
                    if not hid.HidD_GetAttributes(ctypes.c_void_p(handle), ctypes.byref(attrs)):
                        continue
                    if attrs.VendorID != VID_MS2133 or attrs.ProductID not in PIDS_MS2133:
                        continue

                    ppd = ctypes.c_void_p()
                    feat_len = 0
                    if hid.HidD_GetPreparsedData(ctypes.c_void_p(handle), ctypes.byref(ppd)):
                        try:
                            caps = HIDP_CAPS()
                            if hid.HidP_GetCaps(ppd, ctypes.byref(caps)) == 0x00110000:
                                feat_len = int(caps.FeatureReportByteLength)
                        finally:
                            hid.HidD_FreePreparsedData(ppd)

                    if feat_len < 9:
                        continue

                    pbuf = ctypes.create_unicode_buffer(256)
                    mbuf = ctypes.create_unicode_buffer(256)
                    pstr = pbuf.value if hid.HidD_GetProductString(ctypes.c_void_p(handle), pbuf, 512) else ""
                    mstr = mbuf.value if hid.HidD_GetManufacturerString(ctypes.c_void_p(handle), mbuf, 512) else ""
                    results.append(
                        HidDeviceDescriptor(
                            path=path,
                            vendor_id=attrs.VendorID,
                            product_id=attrs.ProductID,
                            product_string=pstr,
                            manufacturer_string=mstr,
                            feature_report_len=feat_len,
                        )
                    )
                finally:
                    kernel32.CloseHandle(ctypes.c_void_p(handle))
        finally:
            setupapi.SetupDiDestroyDeviceInfoList(ctypes.c_void_p(dev_info))
        return results

    def open(self) -> None:
        kernel32 = ctypes.windll.kernel32
        kernel32.CreateFileW.restype = ctypes.c_void_p
        GENERIC_READ = 0x80000000
        GENERIC_WRITE = 0x40000000
        handle = kernel32.CreateFileW(self.path, GENERIC_READ | GENERIC_WRITE, 3, None, 3, 0, None)
        if handle == ctypes.c_void_p(-1).value:
            # Fallback to 0 access (HidD_GetFeature/SetFeature still works on many Windows configs)
            handle = kernel32.CreateFileW(self.path, 0, 3, None, 3, 0, None)
        if handle == ctypes.c_void_p(-1).value:
            raise OSError(f"Failed to open Win32 HID device: {self.path}")
        self._handle = ctypes.c_void_p(handle)

    def close(self) -> None:
        if self._handle is not None:
            ctypes.windll.kernel32.CloseHandle(self._handle)
            self._handle = None

    def send_feature(self, report_id: int, data: bytes) -> None:
        buf_len = max(self.feature_report_len, 1 + len(data))
        buf = bytearray(buf_len)
        buf[0] = report_id
        buf[1 : 1 + len(data)] = data
        cbuf = (ctypes.c_ubyte * buf_len).from_buffer(buf)
        ok = ctypes.windll.hid.HidD_SetFeature(self._handle, cbuf, buf_len)
        if not ok:
            err = ctypes.windll.kernel32.GetLastError()
            raise OSError(f"HidD_SetFeature(ID={report_id}, len={buf_len}) failed, Win32 err={err}")

    def get_feature(self, report_id: int, length: int = 0) -> bytes:
        buf_len = max(self.feature_report_len, length)
        buf = bytearray(buf_len)
        buf[0] = report_id
        cbuf = (ctypes.c_ubyte * buf_len).from_buffer(buf)
        ok = ctypes.windll.hid.HidD_GetFeature(self._handle, cbuf, buf_len)
        if not ok:
            err = ctypes.windll.kernel32.GetLastError()
            raise OSError(f"HidD_GetFeature(ID={report_id}, len={buf_len}) failed, Win32 err={err}")
        return bytes(buf)


# ---------------------------------------------------------------------------
# macOS / Linux `hidapi` Backend
# ---------------------------------------------------------------------------
class HidApiTransport:
    def __init__(self, path: bytes, feature_report_len: int = 0):
        self.path = path
        self.feature_report_len = feature_report_len
        self._dev = None

    @staticmethod
    def _import_hid():
        try:
            import hid  # type: ignore
            return hid
        except ImportError as exc:
            raise RuntimeError(
                "Missing Python `hidapi` package on macOS/Linux. Install with:\n"
                "  pip install hidapi"
            ) from exc

    @classmethod
    def enumerate(cls) -> List[HidDeviceDescriptor]:
        hid = cls._import_hid()
        results: List[HidDeviceDescriptor] = []
        for info in hid.enumerate(VID_MS2133, 0):
            pid = int(info.get("product_id", 0))
            if pid not in PIDS_MS2133:
                continue
            p = info.get("path", b"")
            p_str = p.decode("utf-8", errors="replace") if isinstance(p, (bytes, bytearray)) else str(p)
            results.append(
                HidDeviceDescriptor(
                    path=p_str,
                    vendor_id=int(info.get("vendor_id", 0)),
                    product_id=pid,
                    product_string=str(info.get("product_string") or ""),
                    manufacturer_string=str(info.get("manufacturer_string") or ""),
                    feature_report_len=0,
                )
            )
        return results

    def open(self) -> None:
        hid = self._import_hid()
        dev = hid.device()
        raw_path = self.path.encode("utf-8") if isinstance(self.path, str) else self.path
        dev.open_path(raw_path)
        self._dev = dev

    def close(self) -> None:
        if self._dev is not None:
            try:
                self._dev.close()
            finally:
                self._dev = None

    def send_feature(self, report_id: int, data: bytes) -> None:
        pkt = bytes([report_id]) + data
        sent = self._dev.send_feature_report(pkt)
        if sent < 0:
            raise OSError(f"hid.send_feature_report(ID={report_id}, len={len(pkt)}) failed")

    def get_feature(self, report_id: int, length: int = 64) -> bytes:
        req_len = max(length, self.feature_report_len, 9)
        res = self._dev.get_feature_report(report_id, req_len)
        if not res:
            raise OSError(f"hid.get_feature_report(ID={report_id}, len={req_len}) returned empty")
        return bytes(res)


# ---------------------------------------------------------------------------
# MS2133 Protocol Layer (Stock / U3-ROM / ROI_V0.10)
# ---------------------------------------------------------------------------
class Ms2133Client:
    def __init__(self, transport, desc: HidDeviceDescriptor):
        self.t = transport
        self.desc = desc
        self.mode: str = "unknown"  # "stock", "roi"
        self.includes_report_id: Optional[bool] = None

    def __enter__(self) -> "Ms2133Client":
        self.t.open()
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self.t.close()

    @staticmethod
    def _hdr(opcode: int, *params: int) -> bytes:
        buf = bytearray(8)
        buf[0] = opcode & 0xFF
        for i, v in enumerate(params[:7]):
            buf[1 + i] = v & 0xFF
        return bytes(buf)

    def _strip_reply(self, raw: bytes, expected_opcode: int, min_len: int = 8) -> bytes:
        if len(raw) >= 1 and raw[0] == expected_opcode:
            self.includes_report_id = False
            data = raw
        elif len(raw) >= 2 and raw[0] == REPORT_ID_CMD and raw[1] == expected_opcode:
            self.includes_report_id = True
            data = raw[1:]
        else:
            raise RuntimeError(
                f"HID reply mismatch: expected opcode 0x{expected_opcode:02X}, got {raw[:12].hex(' ')}"
            )
        if len(data) < min_len:
            raise RuntimeError(f"HID reply too short ({len(data)} < {min_len})")
        return data

    def probe(self) -> Dict[str, object]:
        # Try stock B5/C5 echo first (safe read-only!)
        if self.desc.feature_report_len != 265:
            try:
                f01f = self.read_xdata(0xF01F)
                sfr_a0 = self.read_sfr(0xA0)
                self.mode = "stock"
                f58a = self.read_xdata(0xF58A)
                fe8a = self.read_xdata(0xFE8A)
                fc8e = self.read_xdata(0xFC8E)
                fc8f = self.read_xdata(0xFC8F)
                return {
                    "mode": "u3-rom" if self.desc.product_id == 0x0001 else "stock",
                    "vid": f"0x{self.desc.vendor_id:04X}",
                    "pid": f"0x{self.desc.product_id:04X}",
                    "product": self.desc.product_string,
                    "feature_report_len": self.desc.feature_report_len,
                    "includes_report_id": self.includes_report_id,
                    "xdata_f01f": f"0x{f01f:02X}",
                    "sfr_a0": f"0x{sfr_a0:02X}",
                    "streaming_active": bool((f58a | fe8a) & 0x04),
                    "f58a": f"0x{f58a:02X}",
                    "fe8a": f"0x{fe8a:02X}",
                    "sharpening_fc8e": f"0x{fc8e:02X}",
                    "sharpening_fc8f": f"0x{fc8f:02X}",
                    "sharpening_disabled": (fc8e & 0x11) == 0,
                }
            except Exception as stock_err:
                if self.desc.feature_report_len in (9, 4096):
                    raise RuntimeError(f"Stock B5/C5 probe failed: {stock_err}") from stock_err

        # Try ROI passive 0x52 query (264B payload)
        cmd = bytearray(264)
        cmd[0] = 0x52
        self.t.send_feature(REPORT_ID_CMD, bytes(cmd))
        raw = self.t.get_feature(REPORT_ID_CMD, 265)
        data = self._strip_reply(raw, 0x52, 8)
        if data[1] == 0x01 and data[2] == 0x02 and data[4] == 0x01:
            self.mode = "roi"
            return {
                "mode": "roi",
                "vid": f"0x{self.desc.vendor_id:04X}",
                "pid": f"0x{self.desc.product_id:04X}",
                "product": self.desc.product_string,
                "feature_report_len": self.desc.feature_report_len or 265,
                "roi_result": data[3],
                "maintenance_active": data[5] == 1,
            }
        raise RuntimeError(f"Unknown MS2133 HID protocol reply: {data[:12].hex(' ')}")

    def read_xdata(self, addr: int) -> int:
        hi = (addr >> 8) & 0xFF
        lo = addr & 0xFF
        self.t.send_feature(REPORT_ID_CMD, self._hdr(0xB5, hi, lo))
        raw = self.t.get_feature(REPORT_ID_CMD, 4096 if self.desc.feature_report_len >= 4096 else 64)
        data = self._strip_reply(raw, 0xB5, 8)
        if data[1] != hi or data[2] != lo:
            raise RuntimeError(f"B5 echo mismatch for 0x{addr:04X}: {data[:8].hex(' ')}")
        return data[3]

    def write_xdata(self, addr: int, val: int) -> None:
        self.t.send_feature(REPORT_ID_CMD, self._hdr(0xB6, (addr >> 8) & 0xFF, addr & 0xFF, val & 0xFF))

    def read_xdata_u16_le(self, addr: int) -> int:
        lo = self.read_xdata(addr)
        hi = self.read_xdata(addr + 1)
        return lo | (hi << 8)

    def write_xdata_u16_le(self, addr: int, val: int) -> None:
        self.write_xdata(addr, val & 0xFF)
        self.write_xdata(addr + 1, (val >> 8) & 0xFF)

    def read_sfr(self, sfr: int) -> int:
        self.t.send_feature(REPORT_ID_CMD, self._hdr(0xC5, sfr & 0xFF))
        raw = self.t.get_feature(REPORT_ID_CMD, 4096 if self.desc.feature_report_len >= 4096 else 64)
        data = self._strip_reply(raw, 0xC5, 8)
        if data[1] != (sfr & 0xFF):
            raise RuntimeError(f"C5 echo mismatch for 0x{sfr:02X}: {data[:8].hex(' ')}")
        return data[2]

    def write_sfr(self, sfr: int, val: int) -> None:
        self.t.send_feature(REPORT_ID_CMD, self._hdr(0xC6, sfr & 0xFF, val & 0xFF))

    @contextlib.contextmanager
    def spi_mux_stock(self) -> Iterator[Callable[[bytes, int], bytes]]:
        """Safely enters SPI mux (0xFD + SFR/XDATA setup), yields spi_transact(tx, rx_count), and always restores."""
        if (self.read_xdata(0xF58A) | self.read_xdata(0xFE8A)) & 0x04:
            raise RuntimeError("Video streaming is active! Close preview/OBS before SPI Flash access.")

        self.t.send_feature(REPORT_ID_CMD, self._hdr(0xFD))
        raw = self.t.get_feature(REPORT_ID_CMD, 4096 if self.desc.feature_report_len >= 4096 else 64)
        fd = self._strip_reply(raw, 0xFD, 8)
        if fd[1] != 0xFD or fd[2] != 0x00:
            raise RuntimeError(f"Factory 0xFD handshake failed: {fd[:8].hex(' ')}")

        saved_f01f = self.read_xdata(0xF01F)
        saved_a0 = self.read_sfr(0xA0)
        saved_b0 = self.read_sfr(0xB0)
        saved_c7 = self.read_sfr(0xC7)
        saved_ca = self.read_sfr(0xCA)
        base_a0 = saved_a0 | 0x1C

        def restore() -> None:
            self.write_sfr(0xA0, base_a0)
            self.write_sfr(0xCA, saved_ca)
            self.write_sfr(0xC7, saved_c7)
            self.write_sfr(0xC8, 0xC0)
            self.write_xdata(0xF01F, 0x00)
            self.write_sfr(0xA0, saved_a0)
            self.write_sfr(0xB0, saved_b0)
            self.write_xdata(0xF01F, saved_f01f)

        try:
            self.write_xdata(0xF01F, 0x00)
            self.write_sfr(0xB0, (saved_b0 & 0xE3) | 0x20)
            self.write_sfr(0xA0, base_a0)
            self.write_xdata(0xF01F, 0x10)
            self.write_sfr(0xCA, saved_ca & 0x3F)
            self.write_sfr(0xC7, 0x90)
            self.write_sfr(0xC7, 0xD0)
            self.write_sfr(0xC8, 0xC0)

            def xfer(v: int) -> int:
                self.write_sfr(0xC9, v)
                deadline = time.monotonic() + 1.0
                while True:
                    st = self.read_sfr(0xC8)
                    if st & 0x80:
                        self.write_sfr(0xC8, st | 0x80)
                        return self.read_sfr(0xC9)
                    if time.monotonic() >= deadline:
                        raise TimeoutError("SPI byte transfer timeout")
                    time.sleep(0.001)

            def spi_transact(tx: bytes, rx_count: int) -> bytes:
                self.write_sfr(0xA0, base_a0 & 0xFB)  # CS low
                try:
                    for b in tx:
                        xfer(b)
                    return bytes(xfer(0xFF) for _ in range(rx_count))
                finally:
                    self.write_sfr(0xA0, base_a0)  # CS high

            yield spi_transact
        finally:
            restore()

    def read_jedec_stock(self) -> Tuple[bytes, int]:
        """Safely enters SPI mux, reads JEDEC 0x9F (3 bytes), and restores all saved SFR/XDATA."""
        with self.spi_mux_stock() as spi_transact:
            jedec = spi_transact(b"\x9F", 3)
            cap_exp = jedec[2]
            if not (0x11 <= cap_exp <= 0x17):
                raise RuntimeError(f"Unexpected JEDEC capacity byte: {jedec.hex(' ')}")
            return jedec, 1 << cap_exp

    def read_flash_page_stock(self, addr: int) -> bytes:
        """Reads 256 bytes via factory 0xF7 (safe, universally supported across stock + Windows-flat)."""
        if self.includes_report_id is None:
            self.read_xdata(0xF01F)
        self.t.send_feature(
            REPORT_ID_CMD,
            self._hdr(0xF7, 1, (addr >> 16) & 0xFF, (addr >> 8) & 0xFF, addr & 0xFF, 1, 0, 0),
        )
        page = bytearray(256)
        data_off = 1 if self.includes_report_id else 0
        for off in range(0, 256, 8):
            self.t.send_feature(REPORT_ID_CMD, self._hdr(0xF7, 0, 0, 0, 0, 0, off, 0))
            raw = self.t.get_feature(REPORT_ID_CMD, 4096 if self.desc.feature_report_len >= 4096 else 64)
            page[off : off + 8] = raw[data_off : data_off + 8]
        return bytes(page)

    def read_flash_sector_stock(self, addr: int, use_e7: bool = True) -> Tuple[bytes, bool]:
        """Tries fast E7/ID3 4095+1 sector read; falls back cleanly to F7 page-by-page."""
        if use_e7:
            try:
                self.t.send_feature(
                    REPORT_ID_CMD,
                    self._hdr(
                        0xE7,
                        (addr >> 24) & 0xFF,
                        (addr >> 16) & 0xFF,
                        (addr >> 8) & 0xFF,
                        addr & 0xFF,
                        0x0F,
                        0xFF,
                        0x00,
                    ),
                )
                raw = self.t.get_feature(REPORT_ID_BULK, 4096)
                off = 1 if self.includes_report_id else 0
                if len(raw) >= 4095 + off and (off == 0 or raw[0] == REPORT_ID_BULK):
                    sec = bytearray(4096)
                    sec[0:4095] = raw[off : off + 4095]
                    # Read last 8 bytes via F7 and verify 7-byte overlap!
                    paddr = addr + 0xF00
                    self.t.send_feature(
                        REPORT_ID_CMD,
                        self._hdr(0xF7, 1, (paddr >> 16) & 0xFF, (paddr >> 8) & 0xFF, paddr & 0xFF, 1, 0, 0),
                    )
                    self.t.send_feature(REPORT_ID_CMD, self._hdr(0xF7, 0, 0, 0, 0, 0, 248, 0))
                    tail_raw = self.t.get_feature(REPORT_ID_CMD, 4096 if self.desc.feature_report_len >= 4096 else 64)
                    tail = tail_raw[off : off + 8]
                    if sec[4088:4095] != tail[0:7]:
                        raise RuntimeError(f"E7/F7 overlap mismatch at sector 0x{addr:06X}")
                    sec[4095] = tail[7]
                    return bytes(sec), True
            except Exception:
                use_e7 = False

        sec = bytearray(4096)
        for off in range(0, 4096, 256):
            sec[off : off + 256] = self.read_flash_page_stock(addr + off)
        return bytes(sec), False

    def dump_registers(self, label: str = "", blocks: Optional[List[Tuple[str, int, int]]] = None) -> Dict[str, object]:
        regs: Dict[str, int] = {}
        for _, start, length in (blocks or REGISTER_BLOCKS):
            for a in range(start, start + length):
                regs[f"0x{a:04X}"] = self.read_xdata(a)
        return {
            "timestamp": time.strftime("%Y-%m-%d %H:%M:%S"),
            "label": label,
            "product": self.desc.product_string,
            "registers": regs,
            "decoded": decode_video_state(regs),
        }


# ---------------------------------------------------------------------------
# Pure Math & Register Decoding (Used both live & in --selftest)
# ---------------------------------------------------------------------------
def u16_from_map(regs: Dict[str, int], addr: int) -> int:
    lo = regs.get(f"0x{addr:04X}", 0)
    hi = regs.get(f"0x{addr + 1:04X}", 0)
    return lo | (hi << 8)


def be16_from_map(regs: Dict[str, int], addr: int) -> int:
    hi = regs.get(f"0x{addr:04X}", 0)
    lo = regs.get(f"0x{addr + 1:04X}", 0)
    return (hi << 8) | lo


def decode_video_state(regs: Dict[str, int]) -> Dict[str, object]:
    f58a = regs.get("0xF58A", 0)
    fe8a = regs.get("0xFE8A", 0)
    f632 = regs.get("0xF632", 0)
    f633 = regs.get("0xF633", 0)
    fc8e = regs.get("0xFC8E", 0)
    fc8f = regs.get("0xFC8F", 0)
    half = regs.get("0x1DE1", 0) != 0
    h_fine_start = u16_from_map(regs, 0xF648)
    x_rem = max(0, h_fine_start - 0x60) if 0x60 <= h_fine_start <= 0x63 else 0
    raw_x = u16_from_map(regs, 0xF59E) << 2
    full_x = (raw_x << 1) if half else (raw_x + x_rem)
    mjpg_unlocked = (
        bool(regs.get("0xF04C", 0) & 0x04)
        and bool(regs.get("0xF004", 0) & 0x10)
        and bool(regs.get("0xF00C", 0) & 0x04)
        and bool(regs.get("0xF008", 0) & 0x04)
    )
    return {
        "streaming_active": bool((f58a | fe8a) & 0x04),
        "hdmi_in_w": be16_from_map(regs, 0x1DA8),
        "hdmi_in_h": be16_from_map(regs, 0x1DAA),
        "hdmi_pclk_mhz": be16_from_map(regs, 0x1DAC) / 100.0,
        "hdmi_refresh_hz": be16_from_map(regs, 0x1DAE) / 100.0,
        "half_width_mode": half,
        "uvc_out_w": be16_from_map(regs, 0x1DBD),
        "uvc_out_h": be16_from_map(regs, 0x1DBF),
        "mjpeg_clocks_unlocked": mjpg_unlocked,
        "dma_ch0_write_stride_px": u16_from_map(regs, 0xF597) << 2,
        "dma_ch0_read_crop_w_px": u16_from_map(regs, 0xF599) << 2,
        "dma_ch0_x_start_px": full_x,
        "dma_ch0_y_start_px": u16_from_map(regs, 0xF59C),
        "dma_ch1_y_start_px": u16_from_map(regs, 0xFE9C),
        "dma_ch1_x_start_px": u16_from_map(regs, 0xFE9E) << 2,
        "dma_enable_f5bf": regs.get("0xF5BF", 0),
        "active_in_w": u16_from_map(regs, 0xF610),
        "active_in_h": u16_from_map(regs, 0xF612),
        "active_post_w": u16_from_map(regs, 0xF614),
        "active_post_h": u16_from_map(regs, 0xF616),
        "scaler_src_w": u16_from_map(regs, 0xF622),
        "scaler_dst_w": u16_from_map(regs, 0xF624),
        "scaler_src_h": u16_from_map(regs, 0xF626),
        "scaler_dst_h": u16_from_map(regs, 0xF628),
        "h_scaler_bypass": bool(f632 & 0x02),
        "v_scaler_bypass": bool(f633 & 0x02),
        "out_htotal": u16_from_map(regs, 0xF638),
        "out_vtotal": u16_from_map(regs, 0xF63A),
        "out_hde_start": u16_from_map(regs, 0xF640),
        "out_hde_end": u16_from_map(regs, 0xF642),
        "fine_crop_h_start": h_fine_start,
        "fine_crop_h_end": u16_from_map(regs, 0xF64A),
        "sharpening_fc8e": f"0x{fc8e:02X}",
        "sharpening_fc8f": f"0x{fc8f:02X}",
        "sharpening_disabled": (fc8e & 0x11) == 0,
    }


def compute_roi_register_plan(
    x: int,
    y: int,
    w: int,
    h: int,
    pan_only: bool = False,
    hdmi_in_w: int = 1920,
    hdmi_in_h: int = 1080,
    half_width: bool = True,
    dst_w: int = 0,
    dst_h: int = 0,
) -> List[Tuple[int, int, str]]:
    """
    Computes silicon-verified (addr, byte_val, comment) live ROI write sequence
    aligned with Ms2133HidBackend.ComputeLiveRoiPlan (supports half-width 960@240Hz & full-width 1:1).
    """
    if w <= 0 or h <= 0 or w % 8 != 0 or h % 4 != 0:
        raise ValueError(f"Crop W={w} must be multiple of 8 and H={h} must be multiple of 4")
    in_w = hdmi_in_w if hdmi_in_w > 0 else 1920
    in_h = hdmi_in_h if hdmi_in_h > 0 else 1080
    sdram_w = (in_w >> 1) if half_width else in_w
    crop_in_w = (w >> 1) if half_width else w
    x_aligned = max(0, min(in_w - w, x & ~3))
    y_aligned = max(0, min(in_h - h, y & ~1))
    x_sdram = (x_aligned >> 1) if half_width else x_aligned
    out_w = dst_w if dst_w > 0 else w
    out_h = dst_h if dst_h > 0 else h

    writes: List[Tuple[int, int, str]] = []

    def add_u16(addr: int, val: int, note: str) -> None:
        writes.append((addr, val & 0xFF, f"{note} [LO] = {val} (0x{val:04X})"))
        writes.append((addr + 1, (val >> 8) & 0xFF, f"{note} [HI]"))

    if not pan_only:
        # Bypass front-end pre-scaler so SDRAM receives full sdram_w x in_h raw pixels
        add_u16(0xF614, sdram_w, "Post-Input Active W (Bypass Pre-Scaler)")
        add_u16(0xF616, in_h, "Post-Input Active H (Bypass Pre-Scaler)")
        add_u16(0xF61D, sdram_w, "Pre-Scaler Out W")
        add_u16(0xF11C, sdram_w, "Line Buffer W")
        # Dual-channel DMA: F597/FE97 = write stride, F599/FE99 = read crop width
        add_u16(0xF597, sdram_w >> 2, "DMA Ch0 Write Stride>>2")
        add_u16(0xFE97, sdram_w >> 2, "DMA Ch1 Write Stride>>2")
        add_u16(0xF599, crop_in_w >> 2, "DMA Ch0 Read CropW>>2")
        add_u16(0xFE99, crop_in_w >> 2, "DMA Ch1 Read CropW>>2")
        # Scaler (live hardware verified: 0xF622=SrcW, 0xF624=DstW, 0xF626=SrcH, 0xF628=DstH)
        add_u16(0xF622, crop_in_w, "Scaler Src W")
        add_u16(0xF624, out_w, "Scaler Dst W")
        add_u16(0xF626, h, "Scaler Src H")
        add_u16(0xF628, out_h, "Scaler Dst H")

    # Core ROI (X, Y) DMA start
    add_u16(0xF59C, y_aligned, f"DMA Ch0 Luma Y_start ({y_aligned})")
    add_u16(0xFE9C, y_aligned >> 1, f"DMA Ch1 Chroma Y_start>>1 ({y_aligned >> 1})")
    add_u16(0xF59E, x_sdram >> 2, f"DMA Ch0 X_start>>2 ({x_sdram >> 2})")
    add_u16(0xFE9E, x_sdram >> 2, f"DMA Ch1 X_start>>2 ({x_sdram >> 2})")

    return writes


def compute_fast_scanout_plan(
    size: int,
    ht: Optional[int] = None,
    vt: Optional[int] = None,
    force: bool = False,
) -> Tuple[List[Tuple[int, int, str]], Dict[str, float]]:
    """
    Computes NV12-corrected v4 Fast-Scanout timing writes (0xF638 HT, 0xF63A VT) with PLL & Hblank guards.
    Real NV12 PCLK @ 240Hz = HT * (VT + H/2) * 240 (must stay <= 288 MHz < 297 MHz chip ceiling).
    """
    if size not in V4_FAST_SCANOUT_PRESETS:
        raise ValueError(f"Unsupported square ROI size {size}; expected one of {sorted(V4_FAST_SCANOUT_PRESETS)}")
    def_ht, v3_vt, def_vt = V4_FAST_SCANOUT_PRESETS[size]
    use_ht = def_ht if ht is None else ht
    use_vt = def_vt if vt is None else vt
    target_fps = 144.0 if size >= 960 else 240.0
    hblank = use_ht - size
    nv12_vt = use_vt + (size // 2)
    nv12_vt_v3 = v3_vt + (size // 2)
    act_lines = size + (size // 2)
    pclk_240 = use_ht * nv12_vt * target_fps / 1e6
    pclk_60 = use_ht * nv12_vt * 60.0 / 1e6
    scan_ms = (act_lines / nv12_vt) * (1000.0 / target_fps)
    scan_ms_v3 = (act_lines / nv12_vt_v3) * (1000.0 / target_fps)
    burst_mbps = (size * size * 1.5) / (scan_ms / 1000.0) / 1e6

    if not force:
        if hblank < 160:
            raise ValueError(f"Hblank={hblank} < 160 risks left-edge FIFO underrun! Use HT>={size+160} or --force.")
        if pclk_240 > 288.0:
            raise ValueError(
                f"Real NV12 PCLK={pclk_240:.2f} MHz (HT={use_ht}, VT={use_vt}, NV12_VT={nv12_vt}) exceeds safe 288 MHz ceiling! "
                f"Lower VT or pass --force."
            )
        if pclk_60 < 16.0:
            raise ValueError(f"60Hz PCLK={pclk_60:.2f} MHz below safe PLL floor (16 MHz).")

    writes: List[Tuple[int, int, str]] = [
        (0xF638, use_ht & 0xFF, f"Output HTotal [LO] = {use_ht} (Hblank={hblank})"),
        (0xF639, (use_ht >> 8) & 0xFF, "Output HTotal [HI]"),
        (0xF63A, use_vt & 0xFF, f"Output VTotal [LO] = {use_vt} (NV12_VT={nv12_vt})"),
        (0xF63B, (use_vt >> 8) & 0xFF, "Output VTotal [HI]"),
    ]
    metrics = {
        "size": float(size),
        "ht": float(use_ht),
        "vt": float(use_vt),
        "nv12_vt": float(nv12_vt),
        "pclk_240_mhz": pclk_240,
        "pclk_60_mhz": pclk_60,
        "scanout_ms_v3": scan_ms_v3,
        "scanout_ms_v4": scan_ms,
        "saved_ms": scan_ms_v3 - scan_ms,
        "burst_mbps": burst_mbps,
    }
    return writes, metrics


def diff_snapshots(snap_a: Dict[str, object], snap_b: Dict[str, object]) -> List[Tuple[int, int, int, str]]:
    regs_a: Dict[str, int] = snap_a["registers"]  # type: ignore[assignment]
    regs_b: Dict[str, int] = snap_b["registers"]  # type: ignore[assignment]
    diffs: List[Tuple[int, int, int, str]] = []
    for k in sorted(set(regs_a) | set(regs_b), key=lambda s: int(s, 16)):
        va = regs_a.get(k, -1)
        vb = regs_b.get(k, -1)
        if va != vb:
            addr = int(k, 16)
            diffs.append((addr, va, vb, REGISTER_NOTES.get(addr, "")))
    return diffs


# ---------------------------------------------------------------------------
# Device Discovery Helper
# ---------------------------------------------------------------------------
def enumerate_devices() -> List[HidDeviceDescriptor]:
    if sys.platform == "win32":
        return Win32HidTransport.enumerate()
    return HidApiTransport.enumerate()


def open_first_device(index: int = 0) -> Ms2133Client:
    devs = enumerate_devices()
    if not devs:
        raise RuntimeError(
            "No MS2133 HID device found (VID 0x345F, PID 0x2133 or 0x0001).\n"
            "Check USB cable connection and permissions."
        )
    if index >= len(devs):
        raise RuntimeError(f"Device index {index} out of range (found {len(devs)} device(s)).")
    d = devs[index]
    transport = Win32HidTransport(d.path, d.feature_report_len) if sys.platform == "win32" else HidApiTransport(d.path.encode("utf-8"), d.feature_report_len)
    return Ms2133Client(transport, d)


# ---------------------------------------------------------------------------
# Self-Test (Runs offline without hardware)
# ---------------------------------------------------------------------------
def run_selftest() -> int:
    print("[SELF-TEST] Verifying MS2133 ROI math (half-width 240Hz & full-width 1:1), snapshot decode, and diff engine...")
    # 1. Half-width 1080p@240Hz -> 640x640 center crop: sdramW=960, cropInW=320, X=640->xSdram=320->80, Y=220/110
    plan_hw = compute_roi_register_plan(640, 220, 640, 640, pan_only=False, hdmi_in_w=1920, hdmi_in_h=1080, half_width=True)
    pmap_hw = {a: v for a, v, _ in plan_hw}
    assert (pmap_hw[0xF614] | (pmap_hw[0xF615] << 8)) == 960, "Half-width sdramW mismatch"
    assert (pmap_hw[0xF597] | (pmap_hw[0xF598] << 8)) == 240, "Write Stride>>2 mismatch"
    assert (pmap_hw[0xF599] | (pmap_hw[0xF59A] << 8)) == 80, "Read CropW>>2 mismatch"
    assert (pmap_hw[0xF59E] | (pmap_hw[0xF59F] << 8)) == 80, "Half-width X>>2 mismatch"
    assert (pmap_hw[0xF59C] | (pmap_hw[0xF59D] << 8)) == 220, "Y mismatch"
    assert (pmap_hw[0xFE9C] | (pmap_hw[0xFE9D] << 8)) == 110, "Chroma Y>>1 mismatch"
    assert (pmap_hw[0xF622] | (pmap_hw[0xF623] << 8)) == 320 and (pmap_hw[0xF624] | (pmap_hw[0xF625] << 8)) == 640

    # 2. Full-width 1080p@60Hz -> 416x416 center crop: sdramW=1920, cropInW=416, X=752->188, Y=332/166
    plan_fw = compute_roi_register_plan(752, 332, 416, 416, pan_only=False, hdmi_in_w=1920, hdmi_in_h=1080, half_width=False)
    pmap_fw = {a: v for a, v, _ in plan_fw}
    assert (pmap_fw[0xF597] | (pmap_fw[0xF598] << 8)) == 480
    assert (pmap_fw[0xF599] | (pmap_fw[0xF59A] << 8)) == 104
    assert (pmap_fw[0xF59E] | (pmap_fw[0xF59F] << 8)) == 188
    assert (pmap_fw[0xF622] | (pmap_fw[0xF623] << 8)) == 416 and (pmap_fw[0xF624] | (pmap_fw[0xF625] << 8)) == 416

    # 3. Decode & diff test
    regs_a = {f"0x{a:04X}": v for a, v in pmap_hw.items()}
    regs_a["0x1DE1"] = 1
    regs_b = {f"0x{a:04X}": v for a, v in pmap_fw.items()}
    regs_b["0x1DE1"] = 0
    snap_a = {"registers": regs_a}
    snap_b = {"registers": regs_b}
    dec_a = decode_video_state(regs_a)
    dec_b = decode_video_state(regs_b)
    assert dec_a["dma_ch0_x_start_px"] == 640 and dec_a["dma_ch0_y_start_px"] == 220
    assert dec_b["dma_ch0_x_start_px"] == 752 and dec_b["dma_ch0_y_start_px"] == 332
    diffs = diff_snapshots(snap_a, snap_b)
    assert len(diffs) > 10
    # 4. v4 Fast-Scanout math & PLL safety guard test
    fs_writes, fs_m = compute_fast_scanout_plan(640)
    assert len(fs_writes) == 4 and fs_m["nv12_vt"] == 1440 and 270.0 < fs_m["pclk_240_mhz"] < 280.0
    assert fs_m["saved_ms"] > 1.2 and fs_m["burst_mbps"] < 250.0
    try:
        compute_fast_scanout_plan(640, vt=1400)  # real NV12_VT=1720 -> 330 MHz > 288 MHz!
        raise AssertionError("PLL guard failed to reject 330 MHz NV12 Fast-Scanout!")
    except ValueError:
        pass
    # 5. 800x800 (240Hz) and 960x960 (144Hz) center crop & Fast-Scanout guard test
    plan_800 = compute_roi_register_plan(560, 140, 800, 800, pan_only=False, hdmi_in_w=1920, hdmi_in_h=1080, half_width=True)
    pmap_800 = {a: v for a, v, _ in plan_800}
    assert (pmap_800[0xF599] | (pmap_800[0xF59A] << 8)) == 100 and (pmap_800[0xF59E] | (pmap_800[0xF59F] << 8)) == 70
    assert (pmap_800[0xF59C] | (pmap_800[0xF59D] << 8)) == 140 and (pmap_800[0xFE9C] | (pmap_800[0xFE9D] << 8)) == 70
    assert (pmap_800[0xF622] | (pmap_800[0xF623] << 8)) == 400 and (pmap_800[0xF624] | (pmap_800[0xF625] << 8)) == 800
    fs800_writes, fs800_m = compute_fast_scanout_plan(800)
    assert len(fs800_writes) == 4 and fs800_m["nv12_vt"] == 1248 and 285.0 < fs800_m["pclk_240_mhz"] < 288.0

    plan_960 = compute_roi_register_plan(480, 60, 960, 960, pan_only=False, hdmi_in_w=1920, hdmi_in_h=1080, half_width=True)
    pmap_960 = {a: v for a, v, _ in plan_960}
    assert (pmap_960[0xF599] | (pmap_960[0xF59A] << 8)) == 120 and (pmap_960[0xF59E] | (pmap_960[0xF59F] << 8)) == 60
    assert (pmap_960[0xF59C] | (pmap_960[0xF59D] << 8)) == 60 and (pmap_960[0xFE9C] | (pmap_960[0xFE9D] << 8)) == 30
    assert (pmap_960[0xF622] | (pmap_960[0xF623] << 8)) == 480 and (pmap_960[0xF624] | (pmap_960[0xF625] << 8)) == 960
    fs960_writes, fs960_m = compute_fast_scanout_plan(960)
    assert len(fs960_writes) == 4 and fs960_m["nv12_vt"] == 1648 and 280.0 < fs960_m["pclk_240_mhz"] < 288.0
    print(f"[SELF-TEST] PASS: half-width 640x640/800x800/960x960, full-width 416x416, and v4 Fast-Scanout PLL guard verified ({len(diffs)} diff regs).")
    return 0


# ---------------------------------------------------------------------------
# CLI Commands
# ---------------------------------------------------------------------------
def main() -> int:
    ap = argparse.ArgumentParser(description="MS2133 Phase 1 HID Hardware Lab & Flash Backup CLI")
    ap.add_argument("--device", type=int, default=0, help="Device index if multiple MS2133 cards attached")
    sub = ap.add_subparsers(dest="cmd", required=True)

    sub.add_parser("selftest", help="Run offline unit tests (no hardware required)")
    sub.add_parser("list", help="List connected MS2133 HID devices")

    p_probe = sub.add_parser("probe", help="Read-only device probe + register overview + optional JEDEC")
    p_probe.add_argument("--jedec", action="store_true", help="Also query SPI Flash JEDEC ID (requires video stream stopped)")

    p_bak = sub.add_parser("backup", help="Double-read full SPI Flash backup with SHA-256 verification")
    p_bak.add_argument("-o", "--output", required=True, help="Output .bin path (e.g. backups/stock.bin)")
    p_bak.add_argument("--no-e7", action="store_true", help="Disable fast E7/ID3 bulk read and use F7 page read only")

    p_dump = sub.add_parser("dump", help="Dump video/crop/scaler/DMA registers to JSON")
    p_dump.add_argument("-o", "--output", required=True, help="Output JSON snapshot path")
    p_dump.add_argument("--label", default="", help="Human label (e.g. '1080p60-in_1080p60-out')")

    p_diff = sub.add_parser("diff", help="Diff two JSON register snapshots")
    p_diff.add_argument("snap_a", help="First JSON snapshot")
    p_diff.add_argument("snap_b", help="Second JSON snapshot")

    p_sharp = sub.add_parser("sharpen", help="Check or toggle MS2133 sharpening filter (0xFC8E/0xFC8F)")
    p_sharp.add_argument("action", choices=["status", "off", "on"])

    sub.add_parser("mjpg-unlock", help="Pre-unlock MJPEG encoder clock gates (0xF004/0xF008/0xF00C/0xF04C) for instant 240fps MJPG")

    p_crop = sub.add_parser("live-crop", help="Compute or live-apply hardware ROI crop via 0xB6 (zero Flash write)")
    p_crop.add_argument("--x", type=int, required=True, help="Crop start X (4-pixel aligned)")
    p_crop.add_argument("--y", type=int, required=True, help="Crop start Y (even aligned)")
    p_crop.add_argument("--w", type=int, required=True, help="Crop width (multiple of 8)")
    p_crop.add_argument("--h", type=int, required=True, help="Crop height (multiple of 4)")
    p_crop.add_argument("--in-w", type=int, default=1920, help="HDMI input width for dry-run (auto-read when --apply)")
    p_crop.add_argument("--in-h", type=int, default=1080, help="HDMI input height for dry-run (auto-read when --apply)")
    p_crop.add_argument("--full-width", action="store_true", help="Assume full-width SDRAM (half=0) for dry-run (auto-read when --apply)")
    p_crop.add_argument("--pan-only", action="store_true", help="Only update X/Y start + shadow commit")
    p_crop.add_argument("--apply", action="store_true", help="Actually send B6 writes to connected card (default is dry-run)")

    p_v4sync = sub.add_parser("v4-dump-sync", help="Dump extended DMA/Genlock/Timing registers (F580..F5FF, F600..F66F, FE00..FEBF)")
    p_v4sync.add_argument("-o", "--output", required=True, help="Output JSON snapshot path")
    p_v4sync.add_argument("--label", default="v4-sync-640-240hz", help="Snapshot label")

    p_v4fs = sub.add_parser("v4-fast-scanout", help="Zero-flash live test of v4 Fast-Scanout (high VT/PCLK) with NV12 PLL guard")
    p_v4fs.add_argument("--size", type=int, choices=[960, 800, 640, 512, 416, 320, 256], default=640, help="Square ROI size")
    p_v4fs.add_argument("--ht", type=int, default=None, help="Override HTotal (default keeps Hblank>=160)")
    p_v4fs.add_argument("--vt", type=int, default=None, help="Override VTotal (default uses NV12-safe v4 candidate)")
    p_v4fs.add_argument("--force", action="store_true", help="Bypass 288 MHz / Hblank>=160 safety guard")
    p_v4fs.add_argument("--apply", action="store_true", help="Send 0xB6 writes live to card (unplug/replug restores)")

    p_rd = sub.add_parser("read-reg", help="Read XDATA register(s) via 0xB5")
    p_rd.add_argument("addr", help="Hex address (e.g. 0xF632)")
    p_rd.add_argument("count", type=int, nargs="?", default=1)

    p_wr = sub.add_parser("write-reg", help="Write single XDATA register via 0xB6")
    p_wr.add_argument("addr", help="Hex address (e.g. 0xFC8E)")
    p_wr.add_argument("value", help="Hex byte value (e.g. 0x00)")

    args = ap.parse_args()

    if args.cmd == "selftest":
        return run_selftest()

    if args.cmd == "list":
        devs = enumerate_devices()
        if not devs:
            print("No MS2133 HID devices found.")
            return 1
        for i, d in enumerate(devs):
            print(f"[{i}] VID=0x{d.vendor_id:04X} PID=0x{d.product_id:04X} featLen={d.feature_report_len} product='{d.product_string}' path={d.path}")
        return 0

    if args.cmd == "diff":
        a = json.loads(Path(args.snap_a).read_text(encoding="utf-8"))
        b = json.loads(Path(args.snap_b).read_text(encoding="utf-8"))
        diffs = diff_snapshots(a, b)
        print(f"Diff: '{a.get('label') or args.snap_a}'  -->  '{b.get('label') or args.snap_b}'")
        print(f"Changed registers: {len(diffs)}")
        for addr, va, vb, note in diffs:
            print(f"  0x{addr:04X}: 0x{va:02X} ({va:3d}) -> 0x{vb:02X} ({vb:3d})   {note}")
        print("\nDecoded A:", json.dumps(a.get("decoded", {}), indent=2))
        print("Decoded B:", json.dumps(b.get("decoded", {}), indent=2))
        return 0

    if args.cmd == "live-crop" and not args.apply:
        half = not args.full_width
        plan = compute_roi_register_plan(
            args.x, args.y, args.w, args.h,
            pan_only=args.pan_only, hdmi_in_w=args.in_w, hdmi_in_h=args.in_h, half_width=half,
        )
        print(f"[DRY-RUN] Live ROI plan for ({args.x}, {args.y}, {args.w}x{args.h}) in={args.in_w}x{args.in_h} half={int(half)} pan_only={args.pan_only}:")
        if not args.pan_only:
            print("  B6 0xF604 = (reg & 0xC3) | 0x04  # Pre-scaler bypass ctrl 0")
            print("  B6 0xF605 = (reg & 0x0F) | 0x30  # Pre-scaler bypass ctrl 1")
        for addr, val, note in plan:
            print(f"  B6 0x{addr:04X} = 0x{val:02X}   # {note}")
        if not args.pan_only:
            print(f"  B6 0xF632 = {'0x80 (H-Scaler 2x restore)' if half else '0x82 (H-Scaler 1:1 bypass)'}")
            print("  B6 0xF633 = 0x82     # V-Scaler 1:1 Bypass")
            print(f"  B6 0xF635 {'|= 0x01' if half else '&= 0xFE'}  # H-Scaler Upscale bit0")
            print("  B6 0xFC8E &= 0xEE    # Disable Sharpening")
            print("  B6 0xFC8F &= 0xFE    # Disable Sharpening Aux")
        print("  B6 0xF65E = 0x00     # Shadow Commit Pre-Clear")
        print("  B6 0xF600 |= 0x01    # Shadow Commit Trigger")
        if not args.pan_only:
            print("  B6 0xF620 |= 0x01    # Scaler Coefficient Reload")
        print("\nRe-run with --apply when card is connected and previewing.")
        return 0

    if args.cmd == "v4-fast-scanout" and not args.apply:
        writes, m = compute_fast_scanout_plan(args.size, ht=args.ht, vt=args.vt, force=args.force)
        print(
            f"[DRY-RUN] v4 Fast-Scanout {args.size}x{args.size} NV12 @ 240Hz: "
            f"HT={int(m['ht'])} VT={int(m['vt'])} (NV12_VT={int(m['nv12_vt'])})"
        )
        print(
            f"  PCLK @ 240Hz = {m['pclk_240_mhz']:.2f} MHz | @ 60Hz = {m['pclk_60_mhz']:.2f} MHz | "
            f"Burst = {m['burst_mbps']:.0f} MB/s"
        )
        print(
            f"  Scanout time : {m['scanout_ms_v3']:.2f} ms (v3) -> {m['scanout_ms_v4']:.2f} ms (v4) "
            f"[saves {m['saved_ms']:.2f} ms]"
        )
        for addr, val, note in writes:
            print(f"  B6 0x{addr:04X} = 0x{val:02X}   # {note}")
        print("  B6 0xF65E = 0x00     # Shadow Commit Pre-Clear")
        print("  B6 0xF600 |= 0x01    # Shadow Commit Trigger")
        print("\nRe-run with --apply while 240fps NV12 stream is active, then benchmark latency & streaks.")
        return 0

    with open_first_device(args.device) as cli:
        if args.cmd == "probe":
            info = cli.probe()
            print(json.dumps(info, indent=2, ensure_ascii=False))
            if cli.mode == "stock":
                snap = cli.dump_registers("probe")
                print("\n=== Decoded Live Video Pipeline ===")
                print(json.dumps(snap["decoded"], indent=2, ensure_ascii=False))
                if args.jedec:
                    jedec, cap = cli.read_jedec_stock()
                    print(f"\nSPI Flash JEDEC: {jedec.hex(' ').upper()} -> Capacity: {cap // 1024} KiB ({cap} bytes)")
            return 0

        if args.cmd == "backup":
            cli.probe()
            if cli.mode != "stock":
                raise RuntimeError("Backup currently implemented for stock/U3-ROM protocol; ROI mode coming next.")
            out_path = Path(args.output)
            out_path.parent.mkdir(parents=True, exist_ok=True)
            use_e7 = not args.no_e7
            t0 = time.monotonic()
            with cli.spi_mux_stock() as spi_transact:
                jedec = spi_transact(b"\x9F", 3)
                cap_exp = jedec[2]
                if not (0x11 <= cap_exp <= 0x17):
                    raise RuntimeError(f"Unexpected JEDEC capacity byte: {jedec.hex(' ')}")
                cap = 1 << cap_exp
                print(f"SPI Flash JEDEC={jedec.hex(' ').upper()}, capacity={cap // 1024} KiB. Starting double-read...")
                pass1 = bytearray(cap)
                for p in (1, 2):
                    for addr in range(0, cap, 4096):
                        sec, used_e7 = cli.read_flash_sector_stock(addr, use_e7=use_e7)
                        use_e7 = used_e7
                        if p == 1:
                            pass1[addr : addr + 4096] = sec
                        elif sec != pass1[addr : addr + 4096]:
                            raise RuntimeError(f"Double-read mismatch at sector 0x{addr:06X}! Aborting.")
                        pct = ((p - 1) * cap + addr + 4096) * 100 // (2 * cap)
                        print(f"\r  Pass {p}/2: 0x{addr + 4096:06X}/{cap:06X} ({pct:3d}%) [{'E7' if used_e7 else 'F7'}]", end="", flush=True)
                print()
            if all(b == 0xFF for b in pass1) or all(b == 0x00 for b in pass1):
                raise RuntimeError("Backup read returned an all-0xFF/0x00 blank image (SPI mux inactive or bus error)!")
            sha = hashlib.sha256(pass1).hexdigest()
            out_path.write_bytes(pass1)
            print(f"SUCCESS: Double-read verified in {time.monotonic() - t0:.1f}s")
            print(f"  Saved  : {out_path}")
            print(f"  Size   : {len(pass1)} bytes")
            print(f"  SHA-256: {sha}")
            return 0

        if args.cmd == "dump":
            cli.probe()
            snap = cli.dump_registers(args.label)
            out_path = Path(args.output)
            out_path.parent.mkdir(parents=True, exist_ok=True)
            out_path.write_text(json.dumps(snap, indent=2, ensure_ascii=False), encoding="utf-8")
            print(f"Saved register snapshot to {out_path}")
            print(json.dumps(snap["decoded"], indent=2, ensure_ascii=False))
            return 0

        if args.cmd == "sharpen":
            cli.probe()
            v8e = cli.read_xdata(0xFC8E)
            v8f = cli.read_xdata(0xFC8F)
            print(f"Before: 0xFC8E=0x{v8e:02X}, 0xFC8F=0x{v8f:02X}")
            if args.action == "off":
                cli.write_xdata(0xFC8E, v8e & 0xEE)
                cli.write_xdata(0xFC8F, v8f & 0xFE)
            elif args.action == "on":
                cli.write_xdata(0xFC8E, v8e | 0x11)
                cli.write_xdata(0xFC8F, v8f | 0x01)
            n8e = cli.read_xdata(0xFC8E)
            n8f = cli.read_xdata(0xFC8F)
            print(f"After : 0xFC8E=0x{n8e:02X}, 0xFC8F=0x{n8f:02X} (disabled={(n8e & 0x11) == 0})")
            return 0

        if args.cmd == "mjpg-unlock":
            cli.probe()
            cli.write_xdata(0xF04C, cli.read_xdata(0xF04C) | 0x04)
            cli.write_xdata(0xF004, cli.read_xdata(0xF004) | 0x10)
            cli.write_xdata(0xF00C, cli.read_xdata(0xF00C) | 0x04)
            cli.write_xdata(0xF008, cli.read_xdata(0xF008) | 0x04)
            print(
                f"MJPEG clock gates unlocked: "
                f"F004=0x{cli.read_xdata(0xF004):02X} F008=0x{cli.read_xdata(0xF008):02X} "
                f"F00C=0x{cli.read_xdata(0xF00C):02X} F04C=0x{cli.read_xdata(0xF04C):02X}"
            )
            return 0

        if args.cmd == "live-crop":
            cli.probe()
            in_w = (cli.read_xdata(0x1DA8) << 8) | cli.read_xdata(0x1DA9)
            in_h = (cli.read_xdata(0x1DAA) << 8) | cli.read_xdata(0x1DAB)
            uvc_w = (cli.read_xdata(0x1DBD) << 8) | cli.read_xdata(0x1DBE)
            uvc_h = (cli.read_xdata(0x1DBF) << 8) | cli.read_xdata(0x1DC0)
            half = cli.read_xdata(0x1DE1) != 0
            if in_w < 320 or in_h < 240:
                in_w, in_h = 1920, 1080
            dst_w = uvc_w if uvc_w >= 160 else args.w
            dst_h = uvc_h if uvc_h >= 120 else args.h
            plan = compute_roi_register_plan(
                args.x, args.y, args.w, args.h,
                pan_only=args.pan_only, hdmi_in_w=in_w, hdmi_in_h=in_h,
                half_width=half, dst_w=dst_w, dst_h=dst_h,
            )
            if not args.pan_only:
                cli.write_xdata(0xF604, (cli.read_xdata(0xF604) & 0xC3) | 0x04)
                cli.write_xdata(0xF605, (cli.read_xdata(0xF605) & 0x0F) | 0x30)
            for addr, val, _ in plan:
                cli.write_xdata(addr, val)
            if not args.pan_only:
                crop_in_w = (args.w >> 1) if half else args.w
                h_upscale = crop_in_w < dst_w
                cli.write_xdata(0xF632, 0x82 if crop_in_w == dst_w else 0x80)
                cli.write_xdata(0xF633, 0x82 if args.h == dst_h else 0x80)
                f635 = cli.read_xdata(0xF635)
                cli.write_xdata(0xF635, (f635 | 0x01) if h_upscale else (f635 & 0xFE))
                cli.write_xdata(0xFC8E, cli.read_xdata(0xFC8E) & 0xEE)
                cli.write_xdata(0xFC8F, cli.read_xdata(0xFC8F) & 0xFE)
            cli.write_xdata(0xF65E, 0x00)
            cli.write_xdata(0xF600, cli.read_xdata(0xF600) | 0x01)
            if not args.pan_only:
                cli.write_xdata(0xF620, cli.read_xdata(0xF620) | 0x01)
            print(
                f"Applied live ROI: HDMI {in_w}x{in_h} ({'half-width 960+2x' if half else 'full-width 1:1'}) -> "
                f"crop ({args.x & ~3}, {args.y & ~1}) {args.w}x{args.h} -> out {dst_w}x{dst_h}."
            )
            print("Unplug/replug USB to restore factory defaults anytime.")
            return 0

        if args.cmd == "v4-dump-sync":
            cli.probe()
            snap = cli.dump_registers(args.label, blocks=V4_SYNC_BLOCKS)
            out_path = Path(args.output)
            out_path.parent.mkdir(parents=True, exist_ok=True)
            out_path.write_text(json.dumps(snap, indent=2, ensure_ascii=False), encoding="utf-8")
            print(f"Saved extended v4 sync snapshot ({len(snap['registers'])} regs) to {out_path}")
            print(json.dumps(snap["decoded"], indent=2, ensure_ascii=False))
            return 0

        if args.cmd == "v4-fast-scanout":
            cli.probe()
            writes, m = compute_fast_scanout_plan(args.size, ht=args.ht, vt=args.vt, force=args.force)
            for addr, val, _ in writes:
                cli.write_xdata(addr, val)
            cli.write_xdata(0xF65E, 0x00)
            cli.write_xdata(0xF600, cli.read_xdata(0xF600) | 0x01)
            print(
                f"Applied v4 Fast-Scanout {args.size}x{args.size}: HT={int(m['ht'])} VT={int(m['vt'])} "
                f"(NV12_VT={int(m['nv12_vt'])}, PCLK={m['pclk_240_mhz']:.2f} MHz, est save {m['saved_ms']:.2f} ms)."
            )
            print("Unplug/replug USB anytime to revert to flashed firmware defaults.")
            return 0

        if args.cmd == "read-reg":
            cli.probe()
            base = int(args.addr, 16)
            vals = [cli.read_xdata(base + i) for i in range(args.count)]
            for i, v in enumerate(vals):
                print(f"0x{base + i:04X} = 0x{v:02X} ({v:3d})  {REGISTER_NOTES.get(base + i, '')}")
            return 0

        if args.cmd == "write-reg":
            cli.probe()
            addr = int(args.addr, 16)
            val = int(args.value, 16)
            before = cli.read_xdata(addr)
            cli.write_xdata(addr, val)
            after = cli.read_xdata(addr)
            print(f"0x{addr:04X}: 0x{before:02X} -> wrote 0x{val:02X} -> readback 0x{after:02X}")
            return 0

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
