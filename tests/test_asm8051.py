"""Offline compatibility checks shared with the Windows build."""
import hashlib
import os
from pathlib import Path
import tempfile
import unittest

from tools.asm8051 import ASM_DIR, assemble
from tools import patch_ms2133_roi as patcher


class AssemblyTests(unittest.TestCase):
    def test_original_bytes(self):
        tested = set()
        for line in Path(__file__).with_name("asm8051.vectors").read_text().splitlines():
            if not line or line.startswith("#"):
                continue
            filename, pc, expected, *args = line.split()
            params = {k: int(v, 16) for k, v in (arg.split("=") for arg in args)}
            with self.subTest(source=filename, pc=pc, params=params):
                actual = assemble(filename, int(pc, 16), **params)
                self.assertEqual(hashlib.sha256(actual).hexdigest(), expected)
                tested.add(filename)
        self.assertEqual(tested, {p.name for p in ASM_DIR.glob("*.asm")})

    def test_source_paths_do_not_depend_on_working_directory(self):
        cwd = Path.cwd()
        with tempfile.TemporaryDirectory() as directory:
            try:
                os.chdir(directory)
                self.assertEqual(len(patcher.build_mjpg_clock_fix_stub(0xEA60)), 38)
                self.assertEqual(len(patcher.build_fmt_remap_stub(0xEA60)), 24)
            finally:
                os.chdir(cwd)

    def test_bad_inputs_fail_before_writing(self):
        with self.assertRaisesRegex(ValueError, "unknown symbol"):
            assemble("call_mode.asm", 0x8000)
        with self.assertRaisesRegex(ValueError, "out of range"):
            assemble("call_format.asm", 0x8000, STUB=0x10000)
        with self.assertRaisesRegex(ValueError, "invalid switch"):
            assemble("mode_commit.asm", 0x8000, DISABLE_SHARPENING=2)
        with self.assertRaisesRegex(ValueError, "16-bit address"):
            patcher.build_mode_commit_hook_stub(0xFFF0, True, True)
        with self.assertRaisesRegex(ValueError, "duplicate"):
            assemble("format_remap.asm", 0x8000, STORE_FMT=1)
        image = bytearray(patcher.CONTAINER_SIZE)
        with self.assertRaisesRegex(ValueError, "expected 3 bytes"):
            patcher._write_site(image, patcher.BANK2_FILE_BASE, 3, "call_mode.asm", STUB=0xEA60)
        self.assertEqual(image, bytes(patcher.CONTAINER_SIZE))


if __name__ == "__main__":
    unittest.main()
