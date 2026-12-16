"""Reject private files and any firmware except the pinned AutoCap image."""
import hashlib
import re
import subprocess
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
BUNDLE = "firmware/MS2133-AutoCap-1A07170E.bin"
BUNDLE_SHA256 = "1f83e8b5f3b40530c3bd27a9f88f01e8340d6e0bd65140c0a641c041052895b4"
LOCAL_DIRS = {"backups", "dist", "dumps", "firmware", "private", "provisioning", "scratch"}
LOCAL_EXTS = {
    ".bin", ".rom", ".img", ".edid", ".hex", ".ocap", ".dump", ".dmp", ".dat",
    ".csv", ".log", ".key", ".pem", ".p12", ".pfx", ".snk", ".lic", ".exe",
    ".dll", ".pdb", ".zip", ".7z", ".gz",
}
PRIVATE_KEY = re.compile(rb"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----")
LONG_LITERAL = re.compile(rb"[A-Za-z0-9+/]{2048,}")


def local_only(name):
    path = PurePosixPath(name.lower())
    return (LOCAL_DIRS.intersection(path.parts) or path.suffix in LOCAL_EXTS
            or path.name == "builtinfirmwarecore.cs" or path.name == ".env"
            or path.name.startswith(".env."))


def check():
    entries = subprocess.check_output(["git", "ls-files", "-s", "-z"], cwd=ROOT)
    errors = []
    has_bundle = False
    for entry in entries.rstrip(b"\0").split(b"\0"):
        if not entry:
            continue
        meta, raw = entry.split(b"\t", 1)
        name = raw.decode("utf-8")
        mode, oid, _ = meta.split()
        if name == BUNDLE:
            has_bundle = True
            image = subprocess.check_output(["git", "cat-file", "blob", oid.decode()], cwd=ROOT)
            if mode != b"100644" or len(image) != 0x18034 or hashlib.sha256(image).hexdigest() != BUNDLE_SHA256:
                errors.append(name)
            continue
        if local_only(name) or mode not in (b"100644", b"100755"):
            errors.append(name)
            continue
        data = subprocess.check_output(["git", "cat-file", "blob", oid.decode()], cwd=ROOT)
        if name == "app.ico" and data.startswith(b"\0\0\1\0"):
            continue
        if name.startswith("docs/screenshots/") and name.endswith(".png") and data.startswith(b"\x89PNG\r\n\x1a\n"):
            continue
        if b"\0" in data or PRIVATE_KEY.search(data) or LONG_LITERAL.search(data):
            errors.append(name)
    if not has_bundle:
        errors.append("Missing " + BUNDLE)
    if errors:
        raise SystemExit("Review local-only or unexpected data in:\n" + "\n".join(errors))
    print("Public source tree check passed.")


if __name__ == "__main__":
    check()
