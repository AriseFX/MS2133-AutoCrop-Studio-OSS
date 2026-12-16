using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace MS2133Studio
{
    // Reads the same instruction table and sources as tools/asm8051.py, embedded at build time.
    internal static class Assembler8051
    {
        private sealed class Instruction
        {
            public byte Opcode;
            public List<string> Kinds;
        }

        private sealed class Fixup
        {
            public int Offset, Pc;
            public string Kind, Operand, Location;
        }

        private static readonly Regex Register = new Regex(@"^(A|C|DPTR|@DPTR|R[0-7])$");
        private static readonly Dictionary<string, Instruction> Opcodes = LoadOpcodes();

        private static IEnumerable<string> Lines(string file)
        {
            using (var stream = typeof(Assembler8051).Assembly.GetManifestResourceStream("MS2133.Asm." + file))
            {
                if (stream == null) throw new InvalidDataException("缺少汇编资源 " + file);
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                        yield return line.Split(';')[0].Trim().ToUpperInvariant();
                }
            }
        }

        // Keep register names and immediate markers in the key, in order to distinguish
        // instructions that share a mnemonic but have different addressing modes.
        private static string Form(string line, out List<string> fields)
        {
            string[] parts = line.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            fields = new List<string>();
            string key = parts[0];
            if (parts.Length == 1) return key;
            foreach (string raw in parts[1].Split(','))
            {
                string operand = raw.Trim();
                if (Register.IsMatch(operand))
                    key += "," + operand;
                else
                {
                    bool immediate = operand.StartsWith("#", StringComparison.Ordinal);
                    key += immediate ? ",#?" : ",?";
                    fields.Add(immediate ? operand.Substring(1) : operand);
                }
            }
            return key;
        }

        private static Dictionary<string, Instruction> LoadOpcodes()
        {
            var table = new Dictionary<string, Instruction>();
            foreach (string line in Lines("8051.tbl"))
            {
                if (line.Length == 0) continue;
                string[] parts = line.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
                int opcode = Convert.ToByte(parts[0], 16);
                int count = parts[1].Contains("RN") ? 8 : 1;
                for (int i = 0; i < count; i++)
                {
                    List<string> kinds;
                    string key = Form(parts[1].Replace("RN", "R" + i), out kinds);
                    foreach (string kind in kinds)
                        if (kind != "U8" && kind != "U16" && kind != "REL8")
                            throw new InvalidDataException("8051.tbl 无效字段 " + kind);
                    table.Add(key, new Instruction { Opcode = checked((byte)(opcode + i)), Kinds = kinds });
                }
            }
            return table;
        }

        private static int Resolve(Fixup item, Dictionary<string, int> symbols)
        {
            int value;
            string token = item.Operand;
            if (symbols.TryGetValue(token, out value)) return value;
            if (token.StartsWith("0X", StringComparison.Ordinal) &&
                int.TryParse(token.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                return value;
            if (token.StartsWith("$+", StringComparison.Ordinal) &&
                int.TryParse(token.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out value))
                return checked(item.Pc + value);
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value)) return value;
            throw new InvalidDataException(item.Location + "未知符号或无效操作数 " + token);
        }

        internal static byte[] Assemble(string file, int origin, IDictionary<string, int> parameters = null)
        {
            if (origin < 0 || origin > 0xFFFF) throw new ArgumentOutOfRangeException("origin");
            var symbols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (parameters != null)
                foreach (var pair in parameters) symbols.Add(pair.Key, pair.Value);
            var active = new Stack<bool>();
            active.Push(true);
            var code = new List<byte>();
            var fixups = new List<Fixup>();
            int number = 0;
            foreach (string line in Lines(file))
            {
                number++;
                if (line.Length == 0) continue;
                string location = file + ":" + number + " ";
                if (line.StartsWith("IF ", StringComparison.Ordinal))
                {
                    string flag = line.Substring(3).Trim();
                    int enabled;
                    if (parameters == null || !parameters.TryGetValue(flag, out enabled) || (enabled != 0 && enabled != 1))
                        throw new InvalidDataException(location + "无效开关 " + flag);
                    active.Push(active.Peek() && enabled != 0);
                    continue;
                }
                if (line == "ENDIF")
                {
                    if (active.Count == 1) throw new InvalidDataException(location + "多余的 ENDIF");
                    active.Pop();
                    continue;
                }
                if (!active.Peek()) continue;
                int pc = origin + code.Count;
                if (line.EndsWith(":", StringComparison.Ordinal))
                {
                    string label = line.Substring(0, line.Length - 1);
                    if (!Regex.IsMatch(label, @"^[A-Z_][A-Z0-9_]*$") || Register.IsMatch(label) || symbols.ContainsKey(label))
                        throw new InvalidDataException(location + "重复或无效的标签 " + label);
                    symbols.Add(label, pc);
                    continue;
                }

                List<string> operands;
                Instruction instruction;
                if (!Opcodes.TryGetValue(Form(line, out operands), out instruction))
                    throw new InvalidDataException(location + "不支持的指令 " + line);
                code.Add(instruction.Opcode);
                for (int i = 0; i < operands.Count; i++)
                {
                    string kind = instruction.Kinds[i];
                    fixups.Add(new Fixup { Offset = code.Count, Pc = pc, Kind = kind, Operand = operands[i], Location = location });
                    code.Add(0);
                    if (kind == "U16") code.Add(0);
                }
                if (origin + code.Count > 0x10000) throw new InvalidDataException(location + "超出 16 位地址空间");
            }
            if (active.Count != 1 || code.Count == 0)
                throw new InvalidDataException(file + " 缺少 ENDIF 或没有有效指令");

            foreach (var field in fixups)
            {
                int value = Resolve(field, symbols);
                if (value < 0 || value > (field.Kind == "U8" ? 0xFF : 0xFFFF))
                    throw new InvalidDataException(field.Location + "操作数超出范围 " + field.Operand);
                int offset = field.Offset;
                if (field.Kind == "REL8")
                {
                    value -= origin + offset + 1;
                    if (value < -128 || value > 127)
                        throw new InvalidDataException(field.Location + "相对跳转超出范围 " + field.Operand);
                }
                if (field.Kind == "U16") code[offset++] = (byte)(value >> 8);
                code[offset] = (byte)(value & 0xFF);
            }
            return code.ToArray();
        }
    }
}
