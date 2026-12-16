"""Small two-pass assembler for the MCS-51 subset in asm/8051.tbl."""

import re
from functools import lru_cache
from pathlib import Path

ASM_DIR = Path(__file__).resolve().parents[1] / "asm"
REGISTERS = {"A", "C", "DPTR", "@DPTR"} | {f"R{i}" for i in range(8)}


def _lines(path):
    for line_no, raw in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        line = raw.partition(";")[0].strip().upper()
        if line:
            yield line_no, line


def _form(line):
    """Separate fixed operands (registers) from numeric fields, keeping # significant."""
    mnemonic, *args = line.split(None, 1)
    key = [mnemonic]
    fields = []
    if args:
        for operand in args[0].split(","):
            operand = operand.strip()
            if operand in REGISTERS:
                key.append(operand)
            else:
                immediate = operand.startswith("#")
                key.append("#?" if immediate else "?")
                fields.append(operand[1:] if immediate else operand)
    return tuple(key), fields


@lru_cache(maxsize=1)
def _opcodes():
    result = {}
    for line_no, line in _lines(ASM_DIR / "8051.tbl"):
        code, pattern = line.split(None, 1)
        for index in range(8 if "RN" in pattern else 1):
            key, kinds = _form(pattern.replace("RN", f"R{index}"))
            opcode = int(code, 16) + index
            if key in result or opcode > 255 or not set(kinds) <= {"U8", "U16", "REL8"}:
                raise ValueError(f"8051.tbl:{line_no}: invalid instruction form {line}")
            result[key] = opcode, kinds
    return result


def _value(token, pc, symbols, where):
    if token in symbols:
        return symbols[token]
    if re.fullmatch(r"0X[0-9A-F]+", token):
        return int(token, 16)
    if re.fullmatch(r"[0-9]+", token):
        return int(token)
    if re.fullmatch(r"\$\+[0-9]+", token):
        return pc + int(token[2:])
    raise ValueError(f"{where}: unknown symbol or invalid operand '{token}'")


def assemble(filename: str, origin: int, **params: int) -> bytes:
    """Resolve symbols and active branches, then encode with the final label addresses."""
    if not 0 <= origin <= 0xFFFF:
        raise ValueError(f"{filename}: invalid origin {origin}")
    opcodes = _opcodes()
    params = {name.upper(): value for name, value in params.items()}
    symbols = params.copy()
    active = [True]
    code = bytearray()
    fixups = []
    for number, line in _lines(ASM_DIR / filename):
        where = f"{filename}:{number}"
        if line.startswith("IF "):
            flag = line[3:].strip()
            if params.get(flag) not in (0, 1):
                raise ValueError(f"{where}: undefined or invalid switch {flag}")
            active.append(active[-1] and bool(params[flag]))
            continue
        if line == "ENDIF":
            if len(active) == 1:
                raise ValueError(f"{where}: unexpected ENDIF")
            active.pop()
            continue
        if not active[-1]:
            continue

        pc = origin + len(code)
        if line.endswith(":"):
            label = line[:-1]
            if not re.fullmatch(r"[A-Z_][A-Z_0-9]*", label) or label in symbols or label in REGISTERS:
                raise ValueError(f"{where}: duplicate or invalid label {label}")
            symbols[label] = pc
            continue

        key, operands = _form(line)
        if key not in opcodes:
            raise ValueError(f"{where}: unsupported instruction {line}")
        opcode, kinds = opcodes[key]
        code.append(opcode)
        for kind, operand in zip(kinds, operands):
            fixups.append((len(code), pc, kind, operand, where))
            code.extend(bytes(2 if kind == "U16" else 1))
        if origin + len(code) > 0x10000:
            raise ValueError(f"{where}: code exceeds 16-bit address space")

    if len(active) != 1 or not code:
        raise ValueError(f"{filename}: missing ENDIF or empty program")
    for offset, pc, kind, operand, where in fixups:
        value = _value(operand, pc, symbols, where)
        if not 0 <= value <= (0xFF if kind == "U8" else 0xFFFF):
            raise ValueError(f"{where}: {kind} operand out of range: {operand}")
        if kind == "REL8":
            # Relative displacements are the last byte of the instruction.
            value -= origin + offset + 1
            if not -128 <= value <= 127:
                raise ValueError(f"{where}: branch out of range: {operand}")
            code[offset] = value & 0xFF
        elif kind == "U16":
            code[offset:offset + 2] = value.to_bytes(2, "big")
        else:
            code[offset] = value
    return bytes(code)
