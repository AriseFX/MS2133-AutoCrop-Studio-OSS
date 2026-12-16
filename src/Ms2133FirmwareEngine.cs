using System;
using System.Collections.Generic;
using System.Text;

namespace MS2133Studio
{
    public enum Ms2133FirmwareMode
    {
        Esports = 0,
        Standard = 1
    }
    public sealed class UsbStringEntry
    {
        public int FileOffset { get; set; }
        public int DescriptorLength { get; set; }
        public int MaxChars { get { return Math.Max(0, (DescriptorLength - 2) / 2); } }
        public string Value { get; set; }

        public override string ToString()
        {
            return string.Format("0x{0:X5} ({1} chars): \"{2}\"", FileOffset, MaxChars, Value);
        }
    }

    public sealed class UvcFrameEntry
    {
        public int FileOffset { get; set; }
        public string FormatType { get; set; } // "MJPEG" / "UNCOMP"
        public byte FrameIndex { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double DefaultFps { get; set; }

        public override string ToString()
        {
            return string.Format("0x{0:X5} [{1,-6}] idx={2}  {3}×{4} @ {5:0.##} fps",
                FileOffset, FormatType, FrameIndex, Width, Height, DefaultFps);
        }
    }

    public sealed class Ms2133PatchOptions
    {
        public bool FixMjpeg240Clocks { get; set; }
        public bool DisableSharpening { get; set; }
        public bool InjectNv12SquareRoi240 { get; set; }
        public bool PureRoiDescriptors { get; set; }
        public bool FastScanout { get; set; }
        public bool LockLoopoutEdid { get; set; }
        public byte[] ReplacementEdid256 { get; set; }
        public string DynamicProductName { get; set; }

        public Ms2133PatchOptions()
        {
            FixMjpeg240Clocks = true;
            DisableSharpening = true;
            InjectNv12SquareRoi240 = true;
            PureRoiDescriptors = true;
            FastScanout = true;
            LockLoopoutEdid = true;
            DynamicProductName = Ms2133FirmwareEngine.DefaultEsportsUsbName;
        }
    }

    public sealed class Ms2133PatchResult
    {
        public byte[] PatchedBytes { get; set; }
        public Ms2133FirmwareReport Report { get; set; }
        public List<string> Logs { get; set; }
        public int ChangedByteCount { get; set; }
        public List<int> ChangedSectors { get; set; }

        public Ms2133PatchResult()
        {
            Logs = new List<string>();
            ChangedSectors = new List<int>();
        }
    }

    public sealed class Ms2133FirmwareReport
    {
        public int FileLength { get; set; }
        public bool IsValidContainer { get; set; }
        public string ValidationSummary { get; set; }
        public string ContainerSha256 { get; set; }
        public string FullSha256 { get; set; }
        public bool MagicOk { get; set; }
        public string VariantHex { get; set; }
        public string HeaderDynamicName { get; set; }
        public ushort StoredHeaderSum { get; set; }
        public ushort ComputedHeaderSum { get; set; }
        public ushort StoredBodySum { get; set; }
        public ushort ComputedBodySum { get; set; }
        public bool HasSecondaryImage { get; set; }
        public int SecondaryImageOffset { get; set; }
        public int[] BankCaveBytes { get; set; }
        public int[] BankCaveFileOffsets { get; set; }
        public int EmbeddedEdidOffset { get; set; }
        public EdidInfo EmbeddedEdid { get; set; }
        public bool SupportsAutoPatch { get; set; }
        public bool HasMjpg240Patch { get; set; }
        public bool HasNv12SquareRoiPatch { get; set; }
        public bool IsPureRoiDescriptors { get; set; }
        public bool HasFastScanoutTiming { get; set; }
        public bool HasUltraFastScanoutV5 { get; set; }
        public bool HasUltraFastScanoutV6 { get; set; }
        public bool HasLoopoutEdidLockPatch { get; set; }
        public List<UsbStringEntry> UsbStrings { get; set; }
        public List<UvcFrameEntry> UvcFrames { get; set; }

        public Ms2133FirmwareReport()
        {
            BankCaveBytes = new int[3];
            BankCaveFileOffsets = new int[3];
            EmbeddedEdidOffset = -1;
            UsbStrings = new List<UsbStringEntry>();
            UvcFrames = new List<UvcFrameEntry>();
        }
    }

    public static class Ms2133FirmwareEngine
    {
        public const int HeaderSize = 0x30;
        public const int BodySize = 0x18000;
        public const int ContainerSize = 0x18034; // 98,356 bytes
        public const int Bank2FileBase = 0x10030;
        public const int Bank2CodeBase = 0x8000;
        public const string DefaultEsportsUsbName = "AutoCap";

        private static readonly string[] ForbiddenStockUsbNames = new string[]
        {
            "USB3 Video",
            "USB2 Video",
            "USB Video",
            "USB3 Digital Audio",
            "USB2 Digital Audio",
            "MACROSILICON",
            "MS2133",
            "MS2133 Video",
            "MS2133 Audio",
            "U4 4K60"
        };

        private static readonly uint[] ForbiddenReservedHashes = new uint[]
        {
            0x380E6C12u,
            0x1825002Bu
        };

        private static uint ComputeAsciiLowerFnv1a(string s)
        {
            uint h = 0x811C9DC5u;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch >= 'A' && ch <= 'Z') ch = (char)(ch + 32);
                h ^= (byte)(ch & 0xFF);
                h *= 0x01000193u;
            }
            return h;
        }

        public static bool IsForbiddenStockUsbName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string clean = name.Trim();
            for (int i = 0; i < ForbiddenStockUsbNames.Length; i++)
            {
                if (string.Equals(clean, ForbiddenStockUsbNames[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            uint hash = ComputeAsciiLowerFnv1a(clean);
            for (int i = 0; i < ForbiddenReservedHashes.Length; i++)
            {
                if (hash == ForbiddenReservedHashes[i])
                    return true;
            }
            return false;
        }

        public static string NormalizeEsportsUsbName(string name)
        {
            string clean = string.IsNullOrWhiteSpace(name) ? DefaultEsportsUsbName : name.Trim();
            if (clean.Length < 1 || clean.Length > 15)
                throw new ArgumentException("USB 设备名称须为 1~15 位英文、数字或符号。");
            for (int i = 0; i < clean.Length; i++)
                if (clean[i] < 0x20 || clean[i] > 0x7E)
                    throw new ArgumentException("USB 设备名称仅支持英文、数字和常规 ASCII 字符。");
            if (IsForbiddenStockUsbName(clean))
                throw new ArgumentException("该设备名称为系统保留名，请使用默认 " + DefaultEsportsUsbName + " 或自定义名称。");
            return clean;
        }

        private static readonly byte[] HeaderPrefix = new byte[]
        {
            0x3C, 0xC3, 0x80, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x80, 0x00, 0x00, 0x02
        };

        private static readonly byte[] EdidHeaderMagic = new byte[]
        {
            0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00
        };

        private static readonly byte[] SigModeEnable = new byte[]
        {
            0x90, 0xF0, 0x4C, 0xE0, 0x44, 0x01, 0xF0, 0xE5, 0x30, 0xB4, 0x03, 0x0A, 0x90, 0x1C, 0xBA
        };

        private static readonly byte[] SigMjpgStubPrefix = new byte[]
        {
            0xC0, 0xE0, 0x90, 0xF0, 0x4C, 0xE0, 0x44, 0x04, 0xF0
        };

        private static readonly byte[] SigUsb3CfgHdr = new byte[]
        {
            0x09, 0x02, 0xEE, 0x05, 0x05, 0x01, 0x00, 0x80, 0x40, 0x08, 0x0B, 0x00, 0x02, 0x0E, 0x03, 0x00, 0x02
        };

        // Back-to-back USB3 + USB2 26-byte default VS_PROBE/COMMIT templates
        private static readonly byte[] SigUsb3ProbeDef = new byte[]
        {
            0x00, 0x00, 0x01, 0x01, 0x15, 0x16, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x48, 0x3F, 0x00, 0x00, 0x40, 0x00, 0x00,
            0x00, 0x00, 0x01, 0x01, 0x15, 0x16, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x48, 0x3F, 0x00, 0x00, 0x40, 0x00, 0x00
        };

        private static readonly byte[] GuidNv12 = new byte[]
        {
            (byte)'N', (byte)'V', (byte)'1', (byte)'2', 0x00, 0x00, 0x10, 0x00,
            0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71
        };

        private static readonly byte[] SigLut5Be = new byte[]
        {
            0x07, 0x80, 0x04, 0x38, // 1920x1080
            0x05, 0x00, 0x02, 0xD0, // 1280x720
            0x02, 0xD0, 0x02, 0x40, // 720x576
            0x02, 0xD0, 0x01, 0xE0, // 720x480
            0x02, 0x80, 0x01, 0xE0  // 640x480
        };

        private static readonly byte[] SigLut7Be = new byte[]
        {
            0x07, 0x80, 0x04, 0x38, // 1920x1080
            0x05, 0x00, 0x02, 0xD0, // 1280x720
            0x02, 0xD0, 0x02, 0x40, // 720x576
            0x02, 0xD0, 0x01, 0xE0, // 720x480
            0x02, 0x80, 0x01, 0xE0, // 640x480
            0x0F, 0x00, 0x08, 0x70, // 3840x2160
            0x0A, 0x00, 0x05, 0xA0  // 2560x1440
        };

        private static readonly int[,] DefaultRoiModes = new int[,]
        {
            { 640, 640 },
            { 416, 416 },
            { 320, 320 }
        };

        private static readonly int[,] PureRoiModes = new int[,]
        {
            { 640, 640 },
            { 512, 512 },
            { 416, 416 },
            { 320, 320 },
            { 256, 256 }
        };

        private static readonly uint[] DefaultRoiIntervals = new uint[]
        {
            41666u,  // 240 fps
            69444u,  // 144 fps
            83333u,  // 120 fps
            166666u  // 60 fps
        };

        private static uint[] GetRoiIntervalsForMode(int w, int h)
        {
            return DefaultRoiIntervals;
        }

        // 3 unused 21-byte Output Video Timing Table entries (1600x1200, 1360x768, 1280x1024 @ file 0x03066)
        private static readonly byte[] SigUnusedTiming3 = new byte[]
        {
            0x07, 0x08, 0x70, 0x04, 0xE2, 0x06, 0x40, 0x04, 0xB0, 0x3F, 0x48, 0x17, 0x70, 0x00, 0xF8, 0x00, 0x14, 0x00, 0xC0, 0x00, 0x03,
            0x07, 0x07, 0x00, 0x03, 0x1B, 0x05, 0x50, 0x03, 0x00, 0x21, 0x66, 0x17, 0x72, 0x00, 0xB8, 0x00, 0x0D, 0x00, 0x70, 0x00, 0x06,
            0x07, 0x06, 0x98, 0x04, 0x2A, 0x05, 0x00, 0x04, 0x00, 0x2A, 0x30, 0x17, 0x72, 0x00, 0xB4, 0x00, 0x14, 0x00, 0x70, 0x00, 0x03
        };

        private static readonly ushort[,] DefaultRoiTimingRecords = new ushort[,]
        {
            // slot_rel, ht, vt, w, h, pclk_10khz_at_60hz, hz_x100, hde_s, vde_s, hsw, vsw (Hblank>=160 -> zero left-edge underrun!)
            { 0, 800, 668, 640, 640, 3206, 6000, 96, 20, 32, 5 },
            { 1, 576, 456, 416, 416, 1576, 6000, 64, 20, 32, 5 },
            { 2, 560, 360, 320, 320, 1210, 6000, 64, 20, 32, 5 }
        };

        // Pure-ROI v3 timing records: replaces slots [4,5,6,7,9] (skips [8] 1280x720 & [11..13] USB2 SD!), all Hblank>=160
        private static readonly ushort[,] PureRoiTimingRecords = new ushort[,]
        {
            { 0, 800, 668, 640, 640, 3206, 6000, 96, 20, 32, 5 },
            { 1, 672, 552, 512, 512, 2226, 6000, 80, 20, 32, 5 },
            { 2, 576, 456, 416, 416, 1576, 6000, 64, 20, 32, 5 },
            { 3, 560, 360, 320, 320, 1210, 6000, 64, 20, 32, 5 },
            { 5, 640, 320, 256, 256, 1229, 6000, 64, 20, 32, 5 }
        };

        // v6.0 Zero-Streak DMA-Quantum + Narrow-Hblank Ultra-Fast Scanout timing records:
        //   Breakthrough empirically verified on live MS2133 silicon (600~1200 frames, 0 extra UV rows, 240.0fps locked):
        //     0) DMA Arbiter Quantum (ModeCommit stub): 0xF583 = 0x03, 0xFE83 = 0x03 (stock 0x0A caused Ch0 Luma
        //        bursts to starve Ch1 Chroma whenever Hblank < 0.90us; 0x03 slashes Ch1 floor to <= 0.47us!)
        //     1) Ch1 Chroma SDRAM prefetch window (w/ F583=0x03): Hblank_time = (HT-W)/PCLK >= 0.47 us (0.47~0.56 us used)
        //     2) Peak FIFO burst BW (W/HT)*PCLK <= 285 MB/s (all 221.4~282.0 MB/s!)
        //     3) Single-pixel output VTG clock  <= 380 MHz  (all 373.2~374.5 MHz!)
        //     4) PLL3 VCO dead zone avoided     (312.5..348 MHz skipped across 240/144/120/60fps!)
        //     5) VTG 12-bit NV12_VT <= 4090, VDE_Start = 8, HDE_Start = 128 (HFP >= 48px), HSW = 32, VSW = 5
        //   640x640 @ 240fps: HT=848 (Hb=208, 0.557us), VT=1516 (NV12=1836) -> 373.66 MHz (pk=282.0MB/s, scan 2.18ms, FC90 2.60ms, -0.33~0.40ms vs v5.1)
        //   512x512 @ 240fps: HT=688 (Hb=176, 0.472us), VT=2004 (NV12=2260) -> 373.17 MHz (pk=277.7MB/s, scan 1.42ms, FC90 1.82ms, -0.39ms vs v5.1)
        //   416x416 @ 240fps: HT=592 (Hb=176, 0.470us), VT=2428 (NV12=2636) -> 374.52 MHz (pk=263.2MB/s, scan 0.99ms, FC90 1.43ms, -0.26ms vs v5.1)
        //   320x320 @ 240fps: HT=496 (Hb=176, 0.470us), VT=2984 (NV12=3144) -> 374.26 MHz (pk=241.5MB/s, scan 0.64ms, FC90 1.10ms, -0.20ms vs v5.1)
        //   256x256 @ 240fps: HT=432 (Hb=176, 0.471us), VT=3476 (NV12=3604) -> 373.66 MHz (pk=221.4MB/s, scan 0.44ms, FC90 0.88ms, -0.16ms vs v5.1)
        private static readonly ushort[,] DefaultRoiFastScanoutTimingRecords = new ushort[,]
        {
            { 0, 848, 1516, 640, 640, 7713, 6000, 128, 8, 32, 5 },
            { 1, 592, 2428, 416, 416, 8624, 6000, 128, 8, 32, 5 },
            { 2, 496, 2984, 320, 320, 8880, 6000, 128, 8, 32, 5 }
        };

        private static readonly ushort[,] PureRoiFastScanoutTimingRecords = new ushort[,]
        {
            { 0, 848, 1516, 640, 640, 7713, 6000, 128, 8, 32, 5 },
            { 1, 688, 2004, 512, 512, 8273, 6000, 128, 8, 32, 5 },
            { 2, 592, 2428, 416, 416, 8624, 6000, 128, 8, 32, 5 },
            { 3, 496, 2984, 320, 320, 8880, 6000, 128, 8, 32, 5 },
            { 5, 432, 3476, 256, 256, 9010, 6000, 128, 8, 32, 5 }
        };

        // Anchor: Output Timing Table slot [3] (1920x1080p60, never overwritten; slot [4] 640x640 immediately follows at +21)
        private static readonly byte[] SigTiming1080Anchor = new byte[]
        {
            0x07, 0x08, 0x98, 0x04, 0x65, 0x07, 0x80, 0x04, 0x38, 0x3A, 0x02, 0x17, 0x70
        };

        // Header Sum16 = sum(data[2..11]) + sum(data[16..47]) & 0xFFFF
        // (Bytes 0x00..0x01 magic 3C C3 and 0x0C..0x0F variant are excluded!)
        public static ushort ComputeHeaderSum(byte[] data)
        {
            uint sum = 0;
            for (int i = 2; i < HeaderSize; i++)
            {
                if (i >= 0x0C && i <= 0x0F) continue;
                sum += data[i];
            }
            return (ushort)(sum & 0xFFFF);
        }

        public static ushort ComputeBodySum(byte[] data)
        {
            uint sum = 0;
            int end = HeaderSize + BodySize;
            for (int i = HeaderSize; i < end; i++)
                sum += data[i];
            return (ushort)(sum & 0xFFFF);
        }

        public static void FixChecksums(byte[] data)
        {
            if (data == null || data.Length < ContainerSize)
                throw new ArgumentException("固件镜像长度不足 0x18034 (98356 字节)。");
            ushort hsum = ComputeHeaderSum(data);
            ushort bsum = ComputeBodySum(data);
            data[0x18030] = (byte)(hsum >> 8);
            data[0x18031] = (byte)(hsum & 0xFF);
            data[0x18032] = (byte)(bsum >> 8);
            data[0x18033] = (byte)(bsum & 0xFF);
        }

        public static string ReadHeaderDynamicName(byte[] data)
        {
            if (data == null || data.Length < HeaderSize) return "";
            byte len = data[0x10];
            if (len < 2 || len > 16) return "";
            var sb = new StringBuilder();
            for (int i = 1; i < len && (0x10 + i) < 0x20; i++)
            {
                byte b = data[0x10 + i];
                if (b >= 0x20 && b <= 0x7E) sb.Append((char)b);
                else break;
            }
            return sb.ToString().Trim();
        }

        public static void WriteHeaderDynamicName(byte[] data, string name)
        {
            if (data == null || data.Length < ContainerSize)
                throw new ArgumentException("固件镜像长度不足。");
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("设备名称不能为空。");
            string clean = name.Trim();
            if (clean.Length < 1 || clean.Length > 15)
                throw new ArgumentException("动态 USB 显示名称长度须为 1~15 个英文字符。");
            for (int i = 0; i < clean.Length; i++)
                if (clean[i] < 0x20 || clean[i] > 0x7E)
                    throw new ArgumentException("动态 USB 显示名称仅支持 ASCII 英文与数字字符。");

            for (int slot = 0; slot < 2; slot++)
            {
                int baseOff = 0x10 + slot * 0x10;
                data[baseOff] = (byte)(clean.Length + 1);
                for (int i = 0; i < 15; i++)
                    data[baseOff + 1 + i] = i < clean.Length ? (byte)clean[i] : (byte)0xFF;
            }
        }

        public static Ms2133FirmwareReport Inspect(byte[] data)
        {
            var r = new Ms2133FirmwareReport();
            if (data == null || data.Length < ContainerSize)
            {
                r.FileLength = data == null ? 0 : data.Length;
                r.IsValidContainer = false;
                r.ValidationSummary = string.Format("文件长度不足 0x18034 字节（当前 {0} 字节）。", r.FileLength);
                return r;
            }

            r.FileLength = data.Length;
            r.FullSha256 = Ms2133HidBackend.ComputeSha256Hex(data);
            var container = new byte[ContainerSize];
            Buffer.BlockCopy(data, 0, container, 0, ContainerSize);
            r.ContainerSha256 = Ms2133HidBackend.ComputeSha256Hex(container);
            r.VariantHex = string.Format("{0:X2}{1:X2}{2:X2}{3:X2}", data[12], data[13], data[14], data[15]);
            r.HeaderDynamicName = ReadHeaderDynamicName(data);

            // 1. Magic check
            bool magicOk = true;
            for (int i = 0; i < HeaderPrefix.Length; i++)
            {
                if (data[i] != HeaderPrefix[i]) { magicOk = false; break; }
            }
            r.MagicOk = magicOk;

            // 2. Checksums
            r.StoredHeaderSum = (ushort)((data[0x18030] << 8) | data[0x18031]);
            r.ComputedHeaderSum = ComputeHeaderSum(data);
            r.StoredBodySum = (ushort)((data[0x18032] << 8) | data[0x18033]);
            r.ComputedBodySum = ComputeBodySum(data);

            var errs = new List<string>();
            if (!magicOk) errs.Add("头部 3C C3 80 00 魔数不匹配");
            if (r.StoredHeaderSum != r.ComputedHeaderSum)
                errs.Add(string.Format("Header Sum16 异常 (存储=0x{0:X4}, 计算=0x{1:X4})", r.StoredHeaderSum, r.ComputedHeaderSum));
            if (r.StoredBodySum != r.ComputedBodySum)
                errs.Add(string.Format("Body Sum16 异常 (存储=0x{0:X4}, 计算=0x{1:X4})", r.StoredBodySum, r.ComputedBodySum));

            r.IsValidContainer = errs.Count == 0;
            r.ValidationSummary = r.IsValidContainer
                ? string.Format("合法 MS2133 固件容器 (Hdr=0x{0:X4}, Body=0x{1:X4})", r.StoredHeaderSum, r.StoredBodySum)
                : string.Join("；", errs.ToArray());

            // 3. Secondary 3C C3 image detection
            if (data.Length > ContainerSize + 16 && data[ContainerSize] == 0x3C && data[ContainerSize + 1] == 0xC3)
            {
                r.HasSecondaryImage = true;
                r.SecondaryImageOffset = ContainerSize;
            }

            // 4. Bank 0/1/2 trailing 0xFF code caves
            for (int b = 0; b < 3; b++)
            {
                int bStart = HeaderSize + b * 0x8000;
                int bEnd = bStart + 0x8000;
                int p = bEnd - 1;
                while (p >= bStart && data[p] == 0xFF) p--;
                int caveStart = p + 1;
                r.BankCaveFileOffsets[b] = caveStart;
                r.BankCaveBytes[b] = bEnd - caveStart;
            }

            // 5. Embedded 256-byte EDID search (within Bank 0)
            for (int i = HeaderSize; i < HeaderSize + 0x8000 - 256; i++)
            {
                bool match = true;
                for (int k = 0; k < EdidHeaderMagic.Length; k++)
                {
                    if (data[i + k] != EdidHeaderMagic[k]) { match = false; break; }
                }
                if (match)
                {
                    var edidBytes = new byte[256];
                    Buffer.BlockCopy(data, i, edidBytes, 0, 256);
                    EdidInfo parsed = EdidEngine.Parse(edidBytes);
                    if (parsed != null && parsed.Block0ChecksumOk)
                    {
                        r.EmbeddedEdidOffset = i;
                        r.EmbeddedEdid = parsed;
                        break;
                    }
                }
            }

            // 6. UTF-16LE USB String Descriptors (Bank 0 first 16 KiB)
            for (int i = HeaderSize; i < HeaderSize + 0x4000; i++)
            {
                int dlen = data[i];
                if (dlen >= 6 && dlen <= 64 && (dlen % 2) == 0 && data[i + 1] == 0x03 && i + dlen <= HeaderSize + 0x8000)
                {
                    bool ok = true;
                    var sb = new StringBuilder();
                    for (int k = 2; k < dlen; k += 2)
                    {
                        byte lo = data[i + k];
                        byte hi = data[i + k + 1];
                        if (hi != 0x00 || lo < 0x20 || lo > 0x7E) { ok = false; break; }
                        sb.Append((char)lo);
                    }
                    if (ok && sb.Length >= 2)
                    {
                        r.UsbStrings.Add(new UsbStringEntry
                        {
                            FileOffset = i,
                            DescriptorLength = dlen,
                            Value = sb.ToString()
                        });
                        i += dlen - 1;
                    }
                }
            }

            // 7. UVC VS_FRAME descriptors (Bank 0)
            for (int i = HeaderSize; i < HeaderSize + 0x8000 - 26; i++)
            {
                int ln = data[i];
                if (ln >= 26 && ln <= 64 && data[i + 1] == 0x24 && (data[i + 2] == 0x05 || data[i + 2] == 0x07))
                {
                    int w = data[i + 5] | (data[i + 6] << 8);
                    int h = data[i + 7] | (data[i + 8] << 8);
                    if (w >= 64 && w <= 4096 && h >= 64 && h <= 4096 && (w % 8) == 0 && (h % 8) == 0)
                    {
                        uint fi = (uint)(data[i + 21] | (data[i + 22] << 8) | (data[i + 23] << 16) | (data[i + 24] << 24));
                        double fps = fi > 0 ? (10000000.0 / fi) : 0;
                        r.UvcFrames.Add(new UvcFrameEntry
                        {
                            FileOffset = i,
                            FormatType = data[i + 2] == 0x07 ? "MJPEG" : "UNCOMP",
                            FrameIndex = data[i + 3],
                            Width = w,
                            Height = h,
                            DefaultFps = fps
                        });
                        i += ln - 1;
                    }
                }
            }

            // 8. Signature check for auto-patch capability & existing patches (supports 1A07170E & 1A0B1C0B)
            int mjpgSigOff, mjpgCallOff;
            ushort mjpgDptr, mjpgTarget;
            bool mjpgFound = TryFindMjpgCallSite(data, out mjpgSigOff, out mjpgCallOff, out mjpgDptr, out mjpgTarget);
            int modeStock = IndexOfPattern(data, SigModeEnable, Bank2FileBase, Bank2FileBase + 0x8000);
            int usb3CfgOff = FindUsb3ConfigDescOffset(data);
            r.HasMjpg240Patch = mjpgFound && IsMjpgClockFixApplied(data, mjpgTarget);
            int edidPlugOff, edidUnplugOff;
            bool edidLockApplied;
            r.HasLoopoutEdidLockPatch = TryFindLoopoutEdidMergeSites(data, out edidPlugOff, out edidUnplugOff, out edidLockApplied) && edidLockApplied;
            r.SupportsAutoPatch = r.IsValidContainer && mjpgFound && modeStock >= 0 && usb3CfgOff >= HeaderSize;

            for (int i = 0; i < r.UvcFrames.Count; i++)
            {
                var f = r.UvcFrames[i];
                if (f.FormatType == "UNCOMP" && f.Width == 640 && f.Height == 640 && f.DefaultFps >= 235)
                {
                    r.HasNv12SquareRoiPatch = true;
                    break;
                }
            }
            if (usb3CfgOff >= HeaderSize && r.HasNv12SquareRoiPatch)
            {
                int cfgTot = data[usb3CfgOff + 2] | (data[usb3CfgOff + 3] << 8);
                int cfgEnd = usb3CfgOff + cfgTot;
                if (cfgTot > 200 && cfgTot < 800 && cfgEnd <= data.Length)
                {
                    int pos = usb3CfgOff;
                    int curIf = -1;
                    while (pos + 2 <= cfgEnd)
                    {
                        int ln = data[pos];
                        if (ln < 2 || pos + ln > cfgEnd) break;
                        byte dt = data[pos + 1];
                        if (dt == 0x04 && ln >= 3) curIf = data[pos + 2];
                        else if (dt == 0x24 && curIf == 1 && data[pos + 2] == 0x01 &&
                                 ((ln == 14 && data[pos + 3] == 1) || (ln == 15 && data[pos + 3] == 2)))
                        {
                            r.IsPureRoiDescriptors = true;
                            break;
                        }
                        pos += ln;
                    }
                }
                int anchor1080 = IndexOfPattern(data, SigTiming1080Anchor, HeaderSize, HeaderSize + 0x8000);
                if (anchor1080 >= HeaderSize && anchor1080 + 42 <= HeaderSize + 0x8000)
                {
                    int s4 = anchor1080 + 21;
                    int ht = (data[s4 + 1] << 8) | data[s4 + 2];
                    int vt = (data[s4 + 3] << 8) | data[s4 + 4];
                    int w = (data[s4 + 5] << 8) | data[s4 + 6];
                    int h = (data[s4 + 7] << 8) | data[s4 + 8];
                    if (w == 640 && h == 640)
                    {
                        double pclk240 = (double)ht * (vt + h / 2) * 240.0 / 1e6;
                        if (vt >= 1000 || pclk240 >= 250.0)
                            r.HasFastScanoutTiming = true;
                        if (pclk240 >= 340.0)
                        {
                            r.HasUltraFastScanoutV5 = true;
                            if (ht <= 880 && IndexOfPattern(data, new byte[] { 0x90, 0xF5, 0x83, 0x74, 0x03, 0xF0 }, Bank2FileBase, Bank2FileBase + 0x8000) >= 0)
                                r.HasUltraFastScanoutV6 = true;
                        }
                    }
                }
            }

            return r;
        }

        // =========================================================================
        // Signature-Based 8051 Patcher (Byte-for-Byte Identical to tools/patch_ms2133_roi.py)
        // =========================================================================
        private sealed class Asm8051
        {
            private readonly int _origin;
            private readonly List<byte> _buf = new List<byte>();
            private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
            private readonly List<Tuple<int, string, string>> _fixups = new List<Tuple<int, string, string>>();

            public Asm8051(int origin) { _origin = origin; }
            public int Pc { get { return _origin + _buf.Count; } }
            public void Label(string name) { _labels[name] = Pc; }
            public void Emit(params int[] bs) { for (int i = 0; i < bs.Length; i++) _buf.Add((byte)(bs[i] & 0xFF)); }

            public void Ret() { Emit(0x22); }
            public void ClrA() { Emit(0xE4); }
            public void ClrC() { Emit(0xC3); }
            public void RrcA() { Emit(0x13); }
            public void IncDptr() { Emit(0xA3); }
            public void MovxADptr() { Emit(0xE0); }
            public void MovxDptrA() { Emit(0xF0); }
            public void MovDptr(int v) { Emit(0x90, (v >> 8) & 0xFF, v & 0xFF); }
            public void MovAImm(int v) { Emit(0x74, v); }
            public void MovADir(int d) { Emit(0xE5, d); }
            public void MovAR(int r) { Emit(0xE8 + r); }
            public void MovRA(int r) { Emit(0xF8 + r); }
            public void Push(int d) { Emit(0xC0, d); }
            public void Pop(int d) { Emit(0xD0, d); }
            public void OrlAImm(int v) { Emit(0x44, v); }
            public void OrlAR(int r) { Emit(0x48 + r); }
            public void AnlAImm(int v) { Emit(0x54, v); }
            public void SubbAR(int r) { Emit(0x98 + r); }
            public void LjmpAbs(int a) { Emit(0x02, (a >> 8) & 0xFF, a & 0xFF); }
            public void LcallAbs(int a) { Emit(0x12, (a >> 8) & 0xFF, a & 0xFF); }

            private void Rel(int op, string target)
            {
                Emit(op);
                _fixups.Add(Tuple.Create(_buf.Count, target, "rel8"));
                Emit(0x00);
            }
            public void Jz(string t) { Rel(0x60, t); }
            public void Jnz(string t) { Rel(0x70, t); }
            public void Jnc(string t) { Rel(0x50, t); }
            public void Sjmp(string t) { Rel(0x80, t); }

            public void CjneAImm(int v, string t)
            {
                Emit(0xB4, v);
                _fixups.Add(Tuple.Create(_buf.Count, t, "rel8"));
                Emit(0x00);
            }
            public void CjneADir(int d, string t)
            {
                Emit(0xB5, d);
                _fixups.Add(Tuple.Create(_buf.Count, t, "rel8"));
                Emit(0x00);
            }
            public void CjneRImm(int r, int v, string t)
            {
                Emit(0xB8 + r, v);
                _fixups.Add(Tuple.Create(_buf.Count, t, "rel8"));
                Emit(0x00);
            }
            public void Ljmp(string t)
            {
                Emit(0x02);
                _fixups.Add(Tuple.Create(_buf.Count, t, "abs16"));
                Emit(0x00, 0x00);
            }

            public void XdataOr(int addr, int mask) { MovDptr(addr); MovxADptr(); OrlAImm(mask); MovxDptrA(); }
            public void XdataAnd(int addr, int mask) { MovDptr(addr); MovxADptr(); AnlAImm(mask); MovxDptrA(); }
            public void XdataAndOr(int addr, int am, int om) { MovDptr(addr); MovxADptr(); AnlAImm(am); OrlAImm(om); MovxDptrA(); }

            public void LoadBe16(int addr, int rHi, int rLo)
            {
                MovDptr(addr); MovxADptr(); MovRA(rHi);
                IncDptr(); MovxADptr(); MovRA(rLo);
            }
            public void StoreLe16(int addr, int rHi, int rLo)
            {
                MovDptr(addr); MovAR(rLo); MovxDptrA();
                IncDptr(); MovAR(rHi); MovxDptrA();
            }
            public void Shr1Pair(int rHi, int rLo)
            {
                ClrC(); MovAR(rHi); RrcA(); MovRA(rHi);
                MovAR(rLo); RrcA(); MovRA(rLo);
            }

            public byte[] Build()
            {
                byte[] res = _buf.ToArray();
                foreach (var fx in _fixups)
                {
                    int off = fx.Item1;
                    int tAddr = _labels[fx.Item2];
                    if (fx.Item3 == "rel8")
                    {
                        int delta = tAddr - (_origin + off + 1);
                        if (delta < -128 || delta > 127)
                            throw new InvalidOperationException("8051 rel8 branch out of range to " + fx.Item2);
                        res[off] = (byte)(delta & 0xFF);
                    }
                    else
                    {
                        res[off] = (byte)((tAddr >> 8) & 0xFF);
                        res[off + 1] = (byte)(tAddr & 0xFF);
                    }
                }
                return res;
            }
        }

        private static bool TryFindMjpgCallSite(byte[] buf, out int sigOff, out int callOff, out ushort dptrAddr, out ushort targetAddr)
        {
            sigOff = -1;
            callOff = -1;
            dptrAddr = 0;
            targetAddr = 0;
            if (buf == null || buf.Length < Bank2FileBase + 0x8000) return false;

            int end = Bank2FileBase + 0x8000 - 15;
            int found = -1;
            for (int i = Bank2FileBase; i <= end; i++)
            {
                if (buf[i] == 0xE5 && buf[i + 1] == 0x30 &&
                    buf[i + 2] == 0xB4 && buf[i + 3] == 0x01 &&
                    buf[i + 4] >= 0x08 && buf[i + 4] <= 0x18 &&
                    buf[i + 5] == 0xA2 && buf[i + 6] == 0xAF &&
                    buf[i + 7] == 0xE4 && buf[i + 8] == 0x33 &&
                    buf[i + 9] == 0x90 && buf[i + 12] == 0x12)
                {
                    if (found >= 0) return false; // non-unique
                    found = i;
                }
            }
            if (found < 0) return false;
            sigOff = found;
            callOff = found + 12;
            dptrAddr = (ushort)((buf[found + 10] << 8) | buf[found + 11]);
            targetAddr = (ushort)((buf[found + 13] << 8) | buf[found + 14]);
            return true;
        }

        private static bool IsMjpgClockFixApplied(byte[] buf, ushort targetAddr)
        {
            if (buf == null || targetAddr < 0xEA00) return false;
            int stubFile = Bank2FileBase + (targetAddr - Bank2CodeBase);
            return MatchSlice(buf, stubFile, SigMjpgStubPrefix);
        }

        // Locates Bank 2 HDMI TX loop-out HPD EDID-merger overlay calls (`LCALL 0x2C7B` at plug-in + unplug).
        // Stock MS2133 overlay (`0x18034` SEC:8F08) hardcodes HJW Block 0 slots (0..2=DTD, 3=0xFD) and corrupts
        // custom/imported EDIDs (overwriting 0x5A and smashing 0x71..0x75 inside 0xFC Monitor Name / 0xFF Serial!).
        private static bool TryFindLoopoutEdidMergeSites(byte[] buf, out int plugCallOff, out int unplugCallOff, out bool alreadyLocked)
        {
            plugCallOff = -1;
            unplugCallOff = -1;
            alreadyLocked = false;
            if (buf == null || buf.Length < Bank2FileBase + 0x8000) return false;

            int b2End = Bank2FileBase + 0x8000;
            int found = -1;
            ushort overlayFn = 0;
            bool foundLocked = false;
            for (int i = Bank2FileBase; i <= b2End - 23; i++)
            {
                bool isStockCall = (buf[i] == 0x12);
                bool isLockedJump = (buf[i] == 0x80 && buf[i + 1] == 0x15 && buf[i + 2] == 0x00);
                if (!isStockCall && !isLockedJump) continue;

                if (buf[i + 3] == 0x90 && buf[i + 4] == 0x3F && buf[i + 5] == 0x04 &&
                    buf[i + 6] == 0xE0 && buf[i + 7] == 0xB4 && buf[i + 8] == 0xFF && buf[i + 9] == 0x0D &&
                    buf[i + 10] == 0xA3 && buf[i + 11] == 0xE0 && buf[i + 12] == 0xB4 && buf[i + 13] == 0xFF && buf[i + 14] == 0x08 &&
                    buf[i + 15] == 0x7F && buf[i + 16] == 0xC8 && buf[i + 17] == 0x12 &&
                    buf[i + 20] == 0x12)
                {
                    ushort retryFn = (ushort)((buf[i + 21] << 8) | buf[i + 22]);
                    if (isStockCall && (((buf[i + 1] << 8) | buf[i + 2]) != retryFn))
                        continue;
                    if (found >= 0) return false; // non-unique
                    found = i;
                    overlayFn = retryFn;
                    foundLocked = isLockedJump;
                }
            }
            if (found < 0) return false;

            int scanEnd = Math.Min(b2End - 5, found + 220);
            int unplugFound = -1;
            byte fnHi = (byte)((overlayFn >> 8) & 0xFF);
            byte fnLo = (byte)(overlayFn & 0xFF);
            for (int j = found + 23; j <= scanEnd; j++)
            {
                if (buf[j - 2] == 0xEF && buf[j - 1] == 0xF0 && buf[j + 3] == 0x80)
                {
                    bool uStock = (buf[j] == 0x12 && buf[j + 1] == fnHi && buf[j + 2] == fnLo);
                    bool uNop = (buf[j] == 0x00 && buf[j + 1] == 0x00 && buf[j + 2] == 0x00);
                    if (uStock || uNop)
                    {
                        if (unplugFound >= 0) return false;
                        unplugFound = j;
                    }
                }
            }
            if (unplugFound < 0) return false;

            plugCallOff = found;
            unplugCallOff = unplugFound;
            alreadyLocked = foundLocked && buf[unplugFound] == 0x00 && buf[unplugFound + 1] == 0x00 && buf[unplugFound + 2] == 0x00;
            return true;
        }

        private static void FindUvcFmtCommitSite(byte[] buf, out int hookOff, out ushort fmtXdataAddr, out ushort fnHandle, out ushort fnSpeed)
        {
            hookOff = -1;
            fmtXdataAddr = 0;
            fnHandle = 0;
            fnSpeed = 0;
            int b2End = Bank2FileBase + 0x8000;
            int found = -1;
            for (int i = Bank2FileBase; i <= b2End - 17; i++)
            {
                if (buf[i] == 0x90 && buf[i + 1] == 0x13 && buf[i + 2] == 0x0A && buf[i + 3] == 0xE0 &&
                    buf[i + 4] == 0x90 && buf[i + 7] == 0xF0 &&
                    buf[i + 8] == 0x90 && buf[i + 9] == 0x13 && buf[i + 10] == 0x0B && buf[i + 11] == 0xE0 &&
                    buf[i + 12] == 0x90 && buf[i + 15] == 0xF0 && buf[i + 16] == 0x12)
                {
                    ushort a1 = (ushort)((buf[i + 5] << 8) | buf[i + 6]);
                    ushort a2 = (ushort)((buf[i + 13] << 8) | buf[i + 14]);
                    if (a2 == (ushort)(a1 + 1))
                    {
                        if (found >= 0)
                            throw new InvalidOperationException("UVC SET_CUR bFormatIndex 钩子点命中多处，已中止。");
                        found = i;
                        fmtXdataAddr = a1;
                    }
                }
            }
            if (found < 0)
                throw new InvalidOperationException("未在基础固件中找到 UVC SET_CUR bFormatIndex 钩子点。");
            hookOff = found;

            int scanEnd = Math.Min(b2End - 8, found + 96);
            for (int j = found + 18; j <= scanEnd; j++)
            {
                if (buf[j] == 0x12 && buf[j + 3] == 0x12 && buf[j + 6] == 0xB4 && buf[j + 7] == 0x03)
                {
                    fnHandle = (ushort)((buf[j + 1] << 8) | buf[j + 2]);
                    fnSpeed = (ushort)((buf[j + 4] << 8) | buf[j + 5]);
                    return;
                }
            }

            // Verified fallback for 1A0B1C0B layout
            if (fmtXdataAddr == 0x22D5)
            {
                fnHandle = 0x33A8;
                fnSpeed = 0x37EA;
                return;
            }
            throw new InvalidOperationException("未能从基础固件自动定位 USB 速率查询函数。");
        }

        private static byte[] BuildFmtRemapStub(int origin, ushort fmtXdataAddr, ushort fnHandle, ushort fnSpeed)
        {
            var a = new Asm8051(origin);
            a.LcallAbs(fnHandle);
            a.LcallAbs(fnSpeed);
            a.MovRA(7);
            a.MovDptr(0x130A);
            a.MovxADptr();
            a.CjneRImm(7, 0x05, "store_fmt");
            a.CjneAImm(0x01, "store_fmt");
            a.MovAImm(0x03);
            a.Label("store_fmt");
            a.MovDptr(fmtXdataAddr);
            a.MovxDptrA();
            a.Ret();
            return a.Build();
        }

        private static byte[] BuildMjpgClockFixStub(int origin, ushort dptrAddr, ushort origTarget)
        {
            var a = new Asm8051(origin);
            a.Push(0xE0);
            a.XdataOr(0xF04C, 0x04);
            a.XdataOr(0xF004, 0x10);
            a.XdataOr(0xF00C, 0x04);
            a.XdataOr(0xF008, 0x04);
            a.Pop(0xE0);
            a.MovDptr(dptrAddr);
            a.LjmpAbs(origTarget);
            return a.Build();
        }

        private static byte[] BuildModeCommitStub(int origin, bool disableSharp, bool nv12Roi, bool fastScanout)
        {
            var a = new Asm8051(origin);
            a.XdataOr(0xF04C, 0x01);
            if (disableSharp)
            {
                a.XdataAnd(0xFC8E, 0xEE);
                a.XdataAnd(0xFC8F, 0xFE);
            }
            if (!nv12Roi)
            {
                a.Ret();
                return a.Build();
            }

            a.MovADir(0x30);
            a.CjneAImm(0x03, "clear_xy_fast");
            a.MovDptr(0xF5BF);
            a.MovxADptr();
            a.CjneAImm(0x07, "clear_xy_fast");
            a.MovDptr(0x1CBA);
            a.MovxADptr();
            a.Jnz("enter_roi");

            a.Label("clear_xy_fast");
            a.ClrA();
            int[] clearRegs = new int[] { 0xF59C, 0xF59D, 0xF59E, 0xF59F, 0xFE9C, 0xFE9D, 0xFE9E, 0xFE9F };
            for (int i = 0; i < clearRegs.Length; i++) { a.MovDptr(clearRegs[i]); a.MovxDptrA(); }
            if (fastScanout)
            {
                a.MovDptr(0xF583); a.MovAImm(0x0A); a.MovxDptrA();
                a.MovDptr(0xFE83); a.MovxDptrA();
            }
            a.Ret();

            a.Label("enter_roi");
            a.Push(0xD0);
            for (int r = 0; r < 8; r++) a.Push(r);

            a.LoadBe16(0x1DBD, 6, 7);
            a.LoadBe16(0x1DBF, 0, 1);

            a.MovAR(6); a.OrlAR(7); a.Jnz("out_nz"); a.Ljmp("clear_and_restore");

            a.Label("out_nz");
            a.MovAR(6); a.CjneADir(0x00, "not_square");
            a.MovAR(7); a.CjneADir(0x01, "not_square");
            a.Sjmp("is_square");
            a.Label("not_square");
            a.Ljmp("clear_and_restore");

            a.Label("is_square");
            a.LoadBe16(0x1DA8, 4, 5);
            a.ClrC(); a.MovAR(5); a.SubbAR(7); a.MovRA(3);
            a.MovAR(4); a.SubbAR(6); a.MovRA(2);
            a.Jnc("inw_ok"); a.Ljmp("clear_and_restore");

            a.Label("inw_ok");
            a.LoadBe16(0x1DAA, 0, 1);
            a.ClrC(); a.MovAR(1); a.SubbAR(7); a.MovRA(1);
            a.MovAR(0); a.SubbAR(6); a.MovRA(0);
            a.Jnc("inh_ok"); a.Ljmp("clear_and_restore");

            a.Label("inh_ok");
            a.Shr1Pair(0, 1);
            a.MovAR(1); a.AnlAImm(0xFE); a.MovRA(1);
            a.StoreLe16(0xF59C, 0, 1);
            a.Shr1Pair(0, 1);
            a.StoreLe16(0xFE9C, 0, 1);

            a.Shr1Pair(2, 3);
            a.MovAR(3); a.AnlAImm(0xFC); a.MovRA(3);

            a.MovDptr(0x1DE1); a.MovxADptr(); a.Jz("full_width");

            a.Shr1Pair(4, 5);
            a.Shr1Pair(6, 7);
            a.Shr1Pair(2, 3);
            a.MovDptr(0xF632); a.MovAImm(0x80); a.MovxDptrA();
            a.XdataOr(0xF635, 0x01);
            a.Sjmp("apply_regs");

            a.Label("full_width");
            a.MovDptr(0xF632); a.MovAImm(0x82); a.MovxDptrA();
            a.XdataAnd(0xF635, 0xFE);

            a.Label("apply_regs");
            a.MovDptr(0xF633); a.MovAImm(0x82); a.MovxDptrA();

            a.XdataAndOr(0xF604, 0xC3, 0x04);
            a.XdataAndOr(0xF605, 0x0F, 0x30);
            a.StoreLe16(0xF614, 4, 5);
            a.StoreLe16(0xF61D, 4, 5);
            a.StoreLe16(0xF11C, 4, 5);
            a.LoadBe16(0x1DAA, 0, 1);
            a.StoreLe16(0xF616, 0, 1);

            a.StoreLe16(0xF622, 6, 7);
            a.LoadBe16(0x1DBD, 0, 1);
            a.StoreLe16(0xF624, 0, 1);
            a.StoreLe16(0xF626, 0, 1);
            a.StoreLe16(0xF628, 0, 1);

            a.Shr1Pair(4, 5); a.Shr1Pair(4, 5);
            a.StoreLe16(0xF597, 4, 5); a.StoreLe16(0xFE97, 4, 5);

            a.Shr1Pair(6, 7); a.Shr1Pair(6, 7);
            a.StoreLe16(0xF599, 6, 7); a.StoreLe16(0xFE99, 6, 7);

            a.Shr1Pair(2, 3); a.Shr1Pair(2, 3);
            a.StoreLe16(0xF59E, 2, 3); a.StoreLe16(0xFE9E, 2, 3);

            if (fastScanout)
            {
                // v6.0 DMA Arbiter Quantum: 0x0A -> 0x03 unlocks narrow-Hblank (0.47~0.56us) zero-streak scanout
                a.MovDptr(0xF583); a.MovAImm(0x03); a.MovxDptrA();
                a.MovDptr(0xFE83); a.MovxDptrA();
            }

            a.MovDptr(0xF65E); a.ClrA(); a.MovxDptrA();
            a.XdataOr(0xF600, 0x01);
            a.XdataOr(0xF620, 0x01);
            a.Sjmp("restore_ret");

            a.Label("clear_and_restore");
            a.ClrA();
            for (int i = 0; i < clearRegs.Length; i++) { a.MovDptr(clearRegs[i]); a.MovxDptrA(); }
            a.MovDptr(0xF65E); a.MovxDptrA();
            if (fastScanout)
            {
                a.MovDptr(0xF583); a.MovAImm(0x0A); a.MovxDptrA();
                a.MovDptr(0xFE83); a.MovxDptrA();
            }
            a.XdataOr(0xF600, 0x01);

            a.Label("restore_ret");
            for (int r = 7; r >= 0; r--) a.Pop(r);
            a.Pop(0xD0);

            a.Label("fast_ret");
            a.Ret();
            return a.Build();
        }

        private static int FindUsb3ConfigDescOffset(byte[] buf)
        {
            if (buf == null || buf.Length < HeaderSize + 0x8000) return -1;
            int tailLen = SigUsb3CfgHdr.Length - 4;
            int end = Math.Min(HeaderSize + 0x8000, buf.Length) - tailLen;
            int found = -1;
            for (int i = HeaderSize + 4; i <= end; i++)
            {
                if (buf[i - 4] != 0x09 || buf[i - 3] != 0x02) continue;
                bool ok = true;
                for (int k = 0; k < tailLen; k++)
                {
                    if (buf[i + k] != SigUsb3CfgHdr[4 + k]) { ok = false; break; }
                }
                if (ok)
                {
                    if (found >= 0) return -1;
                    found = i - 4;
                }
            }
            return found;
        }

        private static int IndexOfPattern(byte[] buf, byte[] pat, int start, int end)
        {
            int limit = Math.Min(end, buf.Length) - pat.Length;
            for (int i = start; i <= limit; i++)
            {
                bool ok = true;
                for (int k = 0; k < pat.Length; k++)
                    if (buf[i + k] != pat[k]) { ok = false; break; }
                if (ok) return i;
            }
            return -1;
        }

        private static int FindUniquePattern(byte[] buf, byte[] pat, int start, int end, string label)
        {
            int first = IndexOfPattern(buf, pat, start, end);
            if (first < 0)
                throw new InvalidOperationException("未在基础固件中找到特征码：" + label + "（请确认基础固件兼容且完整）。");
            int second = IndexOfPattern(buf, pat, first + 1, end);
            if (second >= 0)
                throw new InvalidOperationException("特征码命中多处（" + label + "），已中止以防误改。");
            return first;
        }

        private static void WriteU16Le(byte[] buf, int off, ushort v)
        {
            buf[off] = (byte)(v & 0xFF);
            buf[off + 1] = (byte)((v >> 8) & 0xFF);
        }

        private static void WriteU16Be(byte[] buf, int off, ushort v)
        {
            buf[off] = (byte)((v >> 8) & 0xFF);
            buf[off + 1] = (byte)(v & 0xFF);
        }

        private static void WriteU32Le(byte[] buf, int off, uint v)
        {
            buf[off] = (byte)(v & 0xFF);
            buf[off + 1] = (byte)((v >> 8) & 0xFF);
            buf[off + 2] = (byte)((v >> 16) & 0xFF);
            buf[off + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static bool MatchSlice(byte[] buf, int off, byte[] pat)
        {
            if (off < 0 || off + pat.Length > buf.Length) return false;
            for (int i = 0; i < pat.Length; i++)
                if (buf[off + i] != pat[i]) return false;
            return true;
        }

        private static byte[] BuildVsFrameUncomp(byte frameIdx, int w, int h, uint[] intervals)
        {
            byte[] f = new byte[42];
            uint maxFb = (uint)((w * h * 3) / 2);
            uint minIv = intervals[0];
            uint maxIv = intervals[0];
            for (int k = 1; k < intervals.Length; k++)
            {
                if (intervals[k] < minIv) minIv = intervals[k];
                if (intervals[k] > maxIv) maxIv = intervals[k];
            }
            uint minFps = (uint)Math.Round(10000000.0 / maxIv);
            uint maxFps = (uint)Math.Round(10000000.0 / minIv);
            uint minBr = (uint)((ulong)maxFb * 8UL * minFps);
            uint maxBr = (uint)((ulong)maxFb * 8UL * maxFps);
            f[0] = 42; f[1] = 0x24; f[2] = 0x05; f[3] = frameIdx; f[4] = 0x00;
            WriteU16Le(f, 5, (ushort)w);
            WriteU16Le(f, 7, (ushort)h);
            WriteU32Le(f, 9, minBr);
            WriteU32Le(f, 13, maxBr);
            WriteU32Le(f, 17, maxFb);
            WriteU32Le(f, 21, intervals[0]);
            f[25] = 4;
            for (int k = 0; k < 4; k++)
                WriteU32Le(f, 26 + k * 4, intervals[k]);
            return f;
        }

        private static byte[] BuildVsFrameMjpegFromStock(byte[] stock1080, byte frameIdx, uint[] intervals)
        {
            byte[] f = new byte[42];
            Buffer.BlockCopy(stock1080, 0, f, 0, 26);
            f[0] = 42;
            f[3] = frameIdx;
            WriteU32Le(f, 21, intervals[0]);
            f[25] = 4;
            for (int k = 0; k < 4; k++)
                WriteU32Le(f, 26 + k * 4, intervals[k]);
            return f;
        }

        private static int LocateUsb3Nv12Lut(byte[] buf)
        {
            int fnWFile, fnHFile;
            return LocateUsb3Nv12LutWithHelpers(buf, out fnWFile, out fnHFile);
        }

        private static int LocateUsb3Nv12LutWithHelpers(byte[] buf, out int fnWFile, out int fnHFile)
        {
            fnWFile = -1;
            fnHFile = -1;
            // Method 1: Authoritative Bank 2 NV12 (DATA[0x30]==0x03) USB3 (speed==5) LUT lookup extraction
            int b2End = Bank2FileBase + 0x8000;
            for (int i = Bank2FileBase; i <= b2End - 30; i++)
            {
                if (buf[i] == 0xE5 && buf[i + 1] == 0x30 &&
                    buf[i + 2] == 0x64 && buf[i + 3] == 0x03 &&
                    buf[i + 4] == 0x70 &&
                    buf[i + 6] == 0x12 && buf[i + 9] == 0x12 &&
                    buf[i + 12] == 0x75 && buf[i + 13] == 0xF0 && buf[i + 14] == 0x04 &&
                    buf[i + 15] == 0xB4 && buf[i + 16] == 0x05 &&
                    buf[i + 18] == 0xE5 && buf[i + 19] == 0x31 && buf[i + 20] == 0xA4 && buf[i + 21] == 0x12)
                {
                    ushort fnAddr = (ushort)((buf[i + 22] << 8) | buf[i + 23]);
                    if (fnAddr >= Bank2CodeBase)
                    {
                        int fnFile = Bank2FileBase + (fnAddr - Bank2CodeBase);
                        if (fnFile + 9 <= b2End &&
                            buf[fnFile] == 0x24 && buf[fnFile + 2] == 0xF5 && buf[fnFile + 3] == 0x82 &&
                            buf[fnFile + 4] == 0xE5 && buf[fnFile + 5] == 0xF0 && buf[fnFile + 6] == 0x34 && buf[fnFile + 8] == 0x22)
                        {
                            int baseCode = (buf[fnFile + 7] << 8) | buf[fnFile + 1];
                            int entry1File = HeaderSize + baseCode + 4;
                            if (MatchSlice(buf, entry1File, SigLut5Be))
                            {
                                fnWFile = fnFile;
                                if (buf[i + 24] == 0x12 && buf[i + 27] == 0x12)
                                {
                                    ushort hAddr = (ushort)((buf[i + 28] << 8) | buf[i + 29]);
                                    if (hAddr >= Bank2CodeBase)
                                    {
                                        int hFile = Bank2FileBase + (hAddr - Bank2CodeBase);
                                        if (hFile + 9 <= b2End &&
                                            buf[hFile] == 0x24 && buf[hFile + 2] == 0xF5 && buf[hFile + 3] == 0x82 &&
                                            buf[hFile + 4] == 0xE5 && buf[hFile + 5] == 0xF0 && buf[hFile + 6] == 0x34 && buf[hFile + 8] == 0x22)
                                        {
                                            int baseHCode = (buf[hFile + 7] << 8) | buf[hFile + 1];
                                            if (baseHCode == ((baseCode + 2) & 0xFFFF))
                                                fnHFile = hFile;
                                        }
                                    }
                                }
                                return entry1File;
                            }
                        }
                    }
                }
            }

            // Method 2: 1A0B1C0B layout (two back-to-back 7-entry BE16 LUTs: YUY2 + NV12)
            int yuy2Lut = IndexOfPattern(buf, SigLut7Be, HeaderSize, HeaderSize + 0x8000);
            int nv12Lut = yuy2Lut >= 0 ? IndexOfPattern(buf, SigLut7Be, yuy2Lut + 1, HeaderSize + 0x8000) : -1;
            if (yuy2Lut >= 0 && nv12Lut >= 0 && (nv12Lut - yuy2Lut) == 28)
                return nv12Lut;

            // Method 3: General Bank 0 5-mode prefix fallback (YUY2 then NV12 separated by 20..36 bytes)
            int yuy2Lut5 = IndexOfPattern(buf, SigLut5Be, HeaderSize, HeaderSize + 0x8000);
            int nv12Lut5 = yuy2Lut5 >= 0 ? IndexOfPattern(buf, SigLut5Be, yuy2Lut5 + 20, HeaderSize + 0x8000) : -1;
            if (yuy2Lut5 >= 0 && nv12Lut5 >= 0 && (nv12Lut5 - yuy2Lut5) >= 20 && (nv12Lut5 - yuy2Lut5) <= 36)
                return nv12Lut5;

            throw new InvalidOperationException("未找到内部 USB3 NV12 分辨率查表。");
        }

        private static int FindUsb3Nv12VsFormatOffset(byte[] buf)
        {
            int cfgOff = FindUsb3ConfigDescOffset(buf);
            if (cfgOff < HeaderSize)
                throw new InvalidOperationException("未找到 USB 3.0 ConfigDesc 头。");
            int wTot = buf[cfgOff + 2] | (buf[cfgOff + 3] << 8);
            int cfgEnd = cfgOff + wTot;
            int pos = cfgOff;
            int curIf = -1;
            while (pos + 2 <= cfgEnd && pos + buf[pos] <= cfgEnd)
            {
                int ln = buf[pos];
                if (ln < 2) break;
                byte dt = buf[pos + 1];
                if (dt == 0x04 && ln >= 3) curIf = buf[pos + 2];
                else if (dt == 0x24 && curIf == 1 && ln == 0x1B && buf[pos + 2] == 0x04 && buf[pos + 3] == 0x03 && MatchSlice(buf, pos + 5, GuidNv12))
                    return pos;
                pos += ln;
            }
            throw new InvalidOperationException("未找到 USB 3.0 NV12 格式描述符。");
        }

        private static void PatchTimingSlots(byte[] buf, ushort[,] records, bool fastScanout, List<string> logs)
        {
            int timOff = FindUniquePattern(buf, SigUnusedTiming3, HeaderSize, HeaderSize + 0x8000, "输出时序表空槽 (1600x1200/1360x768/1280x1024)");
            int count = records.GetLength(0);
            for (int i = 0; i < count; i++)
            {
                int slotRel = records[i, 0];
                int ht = records[i, 1];
                int vt = records[i, 2];
                int w = records[i, 3];
                int h = records[i, 4];
                int hdeStart = records[i, 7];
                if (ht - w < 160)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} HT={2} 违反 Hblank>=160 安全护栏。", w, h, ht));
                if (hdeStart + w + 16 > ht)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} HDE_Start={2} + W 超出 HT={3} 前廊安全裕度。", w, h, hdeStart, ht));
                if (vt + h / 2 > 4090)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} NV12_VT={2} 超出 12-bit VTG 安全上限 4090。", w, h, vt + h / 2));
                uint[] modeIntervals = GetRoiIntervalsForMode(w, h);
                double maxFps = Math.Round(10000000.0 / modeIntervals[0]);
                double pclkMaxMhz = (double)ht * (vt + h / 2) * maxFps / 1e6;
                if (pclkMaxMhz > 380.0)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} 真实 NV12@{2:0}Hz={3:0.00} MHz 超出 380 MHz 单像素时钟上限。", w, h, maxFps, pclkMaxMhz));
                for (int k = 0; k < modeIntervals.Length; k++)
                {
                    double fps = Math.Round(10000000.0 / modeIntervals[k]);
                    double pclkFpsMhz = (double)ht * (vt + h / 2) * fps / 1e6;
                    if (pclkFpsMhz > 312.5 && pclkFpsMhz < 348.0)
                        throw new InvalidOperationException(string.Format("输出时序 {0}×{1} 真实 NV12@{2:0}Hz={3:0.00} MHz 落入 PLL3 VCO 盲区 (312.5~348 MHz)。", w, h, fps, pclkFpsMhz));
                }
                double peakMBs = ((double)w / ht) * pclkMaxMhz;
                if (peakMBs > 285.0)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} 峰值突发带宽 {2:0.0} MB/s 超出 285 MB/s 硬件 FIFO 上限。", w, h, peakMBs));
                double hblankUs = (ht - w) / pclkMaxMhz;
                double minHblankUs = fastScanout ? 0.45 : 0.90;
                if ((fastScanout || pclkMaxMhz > 250.0) && hblankUs < minHblankUs)
                    throw new InvalidOperationException(string.Format("输出时序 {0}×{1} 行消隐时长 {2:0.000} µs 低于 {3:0.00} µs Chroma 防横线底线。", w, h, hblankUs, minHblankUs));

                int off = timOff + slotRel * 21;
                if (off < HeaderSize || off + 21 > HeaderSize + 0x8000 || buf[off] != 0x07)
                    throw new InvalidOperationException(string.Format("输出时序表槽位 [+{0}] @ 0x{1:X5} 无效或超出表尾。", slotRel, off));
                buf[off] = 0x07;
                for (int f = 0; f < 10; f++)
                    WriteU16Be(buf, off + 1 + f * 2, records[i, f + 1]);
            }
            if (fastScanout)
                logs.Add(string.Format("✓ 注入 v6.0 无横线极限突发扫出时序 @ 0x{0:X5}（{1} 档方形裁剪 · 373~375MHz · F583=0x03 窄消隐 0.47~0.56µs · 扫出再降 0.16~0.39ms）", timOff, count));
            else
                logs.Add(string.Format("✓ 注入 v3 稳态输出时序表 @ 0x{0:X5}（{1} 档方形裁剪均锁定在 PLL 稳定窗内）", timOff, count));
        }

        private static void PatchPureRoiUsb3(byte[] buf, bool fastScanout, List<string> logs)
        {
            int cfgOff = FindUsb3ConfigDescOffset(buf);
            if (cfgOff < HeaderSize)
                throw new InvalidOperationException("未在基础固件中找到唯一的 USB 3.0 ConfigDesc 头。");
            int oldTotal = buf[cfgOff + 2] | (buf[cfgOff + 3] << 8);
            int cfgEnd = cfgOff + oldTotal;

            int pos = cfgOff;
            int vsHdrOff = -1;
            int tailOff = -1;
            int curIf = -1;
            byte[] nv12Fmt = null;
            byte[] colorDesc = null;

            while (pos < cfgEnd)
            {
                int ln = buf[pos];
                byte dt = buf[pos + 1];
                byte sub = ln > 2 ? buf[pos + 2] : (byte)0;
                if (ln == 0 || pos + ln > cfgEnd)
                    throw new InvalidOperationException("基础固件 USB3 描述符结构异常 @ 0x" + pos.ToString("X5"));
                if (dt == 0x04) curIf = buf[pos + 2];
                else if (dt == 0x24 && curIf == 1 && sub == 0x01 && vsHdrOff < 0) vsHdrOff = pos;
                else if (dt == 0x24 && curIf == 1 && sub == 0x04 && MatchSlice(buf, pos + 5, GuidNv12))
                {
                    nv12Fmt = new byte[ln]; Buffer.BlockCopy(buf, pos, nv12Fmt, 0, ln);
                }
                else if (dt == 0x24 && curIf == 1 && sub == 0x0D && colorDesc == null)
                {
                    colorDesc = new byte[ln]; Buffer.BlockCopy(buf, pos, colorDesc, 0, ln);
                }
                else if (dt == 0x05 && curIf == 1 && buf[pos + 2] == 0x83 && tailOff < 0) tailOff = pos;
                pos += ln;
            }

            if (vsHdrOff < 0 || tailOff < 0 || nv12Fmt == null || colorDesc == null)
                throw new InvalidOperationException("无法定位基础固件 USB 3.0 ConfigDesc 必要区块。");

            int tailLen = cfgEnd - tailOff;
            if (tailLen < 22 || buf[cfgEnd - 22] != 9 || buf[cfgEnd - 21] != 0x21)
                throw new InvalidOperationException("USB 3.0 描述符尾部缺少标准 22B HID 区块，已中止保护 HID 通道。");

            int stockNv12Frames = nv12Fmt[4];
            int modeCount = PureRoiModes.GetLength(0);

            nv12Fmt[3] = 1; // bFormatIndex=1 (only USB3 format; remapped -> 3 internally by Bank 2 hook)
            nv12Fmt[4] = (byte)modeCount;
            nv12Fmt[22] = 1;
            var nv12Block = new List<byte>(nv12Fmt);
            for (int i = 0; i < modeCount; i++)
            {
                int mw = PureRoiModes[i, 0];
                int mh = PureRoiModes[i, 1];
                nv12Block.AddRange(BuildVsFrameUncomp((byte)(i + 1), mw, mh, GetRoiIntervalsForMode(mw, mh)));
            }
            nv12Block.AddRange(colorDesc);

            byte[] vsHdr = new byte[14];
            Buffer.BlockCopy(buf, vsHdrOff, vsHdr, 0, 13);
            vsHdr[0] = 14;
            vsHdr[3] = 1; // bNumFormats = 1 (pure NV12 only)
            vsHdr[13] = 0x00;
            int vsTotal = vsHdr.Length + nv12Block.Count;
            WriteU16Le(vsHdr, 4, (ushort)vsTotal);

            var newCfg = new List<byte>(oldTotal);
            for (int i = cfgOff; i < vsHdrOff; i++) newCfg.Add(buf[i]);
            newCfg.AddRange(vsHdr);
            newCfg.AddRange(nv12Block);
            for (int i = tailOff; i < cfgEnd; i++) newCfg.Add(buf[i]);

            if (newCfg.Count > oldTotal)
                throw new InvalidOperationException("精简后 USB3 描述符超出原始容量。");

            byte[] cfgBytes = newCfg.ToArray();
            WriteU16Le(cfgBytes, 2, (ushort)cfgBytes.Length);
            Buffer.BlockCopy(cfgBytes, 0, buf, cfgOff, cfgBytes.Length);
            for (int z = cfgOff + cfgBytes.Length; z < cfgEnd; z++) buf[z] = 0x00;

            logs.Add(string.Format("✓ 精简 USB 3.0 描述符 @ 0x{0:X5}：{1} B -> {2} B（仅 5 档纯净方形 NV12：640/512/416/320/256 @ 240fps，音频与 HID 完整保留）",
                cfgOff, oldTotal, cfgBytes.Length));

            int probeOff = FindUniquePattern(buf, SigUsb3ProbeDef, HeaderSize, HeaderSize + 0x8000, "USB3 默认 VS_PROBE 模板");
            WriteU32Le(buf, probeOff + 4, DefaultRoiIntervals[0]);
            uint defNv12FrameBytes = (uint)((PureRoiModes[0, 0] * PureRoiModes[0, 1] * 3) / 2);
            WriteU32Le(buf, probeOff + 18, defNv12FrameBytes);
            logs.Add(string.Format("✓ 更新 USB3 默认 VS_PROBE 模板 @ 0x{0:X5}：fmt=1(NV12) · 640×640 @ 240fps · {1} B", probeOff, defNv12FrameBytes));

            int fnWFile, fnHFile;
            int nv12Lut = LocateUsb3Nv12LutWithHelpers(buf, out fnWFile, out fnHFile);
            if (stockNv12Frames >= modeCount)
            {
                for (int i = 0; i < modeCount; i++)
                {
                    int off = nv12Lut + i * 4;
                    WriteU16Be(buf, off, (ushort)PureRoiModes[i, 0]);
                    WriteU16Be(buf, off + 2, (ushort)PureRoiModes[i, 1]);
                }
                logs.Add(string.Format("✓ 同步更新内部 USB3 NV12 LUT[0..{0}] @ 0x{1:X5} (640/512/416/320/256)", modeCount - 1, nv12Lut));
            }
            else
            {
                if (fnWFile < Bank2FileBase || fnHFile < Bank2FileBase)
                    throw new InvalidOperationException(string.Format("基础固件 USB3 NV12 帧表仅有 {0} 档且未找到可重定位查表指针，无法写入 {1} 档方形裁剪。", stockNv12Frames, modeCount));

                int b0End = HeaderSize + 0x8000;
                int p0 = b0End - 1;
                while (p0 >= HeaderSize && buf[p0] == 0xFF) p0--;
                int cave0File = ((p0 + 1) + 15) & ~15;
                int needBytes = 4 + modeCount * 4;
                if (cave0File + needBytes > b0End)
                    throw new InvalidOperationException("Bank 0 空洞空间不足，无法重定位 USB3 NV12 分辨率查表。");

                buf[cave0File] = 0; buf[cave0File + 1] = 0; buf[cave0File + 2] = 0; buf[cave0File + 3] = 0;
                for (int i = 0; i < modeCount; i++)
                {
                    int off = cave0File + 4 + i * 4;
                    WriteU16Be(buf, off, (ushort)PureRoiModes[i, 0]);
                    WriteU16Be(buf, off + 2, (ushort)PureRoiModes[i, 1]);
                }
                int newBaseCode = cave0File - HeaderSize;
                int newBaseHCode = newBaseCode + 2;
                buf[fnWFile + 1] = (byte)(newBaseCode & 0xFF);
                buf[fnWFile + 7] = (byte)((newBaseCode >> 8) & 0xFF);
                buf[fnHFile + 1] = (byte)(newBaseHCode & 0xFF);
                buf[fnHFile + 7] = (byte)((newBaseHCode >> 8) & 0xFF);

                logs.Add(string.Format("✓ 重定位 USB3 NV12 LUT[0..{0}] 至 Bank 0 空洞 @ 0x{1:X5} (CODE 0x{2:X4} · 640/512/416/320/256)",
                    modeCount - 1, cave0File + 4, newBaseCode + 4));
            }

            PatchTimingSlots(buf, fastScanout ? PureRoiFastScanoutTimingRecords : PureRoiTimingRecords, fastScanout, logs);
        }

        public static Ms2133PatchResult ApplyCustomPatch(byte[] stockBytes, Ms2133PatchOptions opt)
        {
            if (opt == null) throw new ArgumentNullException("opt");
            bool pureRoi = opt.PureRoiDescriptors;
            bool nv12Roi = opt.InjectNv12SquareRoi240 || pureRoi;

            var baseReport = Inspect(stockBytes);
            if (!baseReport.IsValidContainer)
                throw new InvalidOperationException("基础固件校验失败：" + baseReport.ValidationSummary);

            byte[] buf = (byte[])stockBytes.Clone();
            var res = new Ms2133PatchResult();

            int b2End = Bank2FileBase + 0x8000;
            int pCave = b2End - 1;
            while (pCave >= Bank2FileBase && buf[pCave] == 0xFF) pCave--;
            int caveFile = ((pCave + 1) + 15) & ~15;
            int caveFree = b2End - caveFile;
            int cavePc = Bank2CodeBase + (caveFile - Bank2FileBase);

            bool isStandardMode = !pureRoi && !nv12Roi && !opt.DisableSharpening;
            if (isStandardMode)
                res.Logs.Add("✓ 模式：普通采集卡模式（保留完整标准分辨率列表 + 永久修复原厂 MJPEG 时钟门控 Bug）");
            else
                res.Logs.Add(string.Format("Bank 2 代码空洞：file 0x{0:X5} (B2:0x{1:X4})，可用 {2} B", caveFile, cavePc, caveFree));

            if (opt.FixMjpeg240Clocks)
            {
                int sigOff, callOff;
                ushort dptrAddr, targetAddr;
                if (!TryFindMjpgCallSite(buf, out sigOff, out callOff, out dptrAddr, out targetAddr))
                    throw new InvalidOperationException("未在基础固件中找到 MJPEG 初始化调用点。");
                int callPc = Bank2CodeBase + (callOff - Bank2FileBase);
                if (IsMjpgClockFixApplied(buf, targetAddr))
                {
                    res.Logs.Add(string.Format("✓ 已内置 1080p240 / 2K144 MJPEG 时钟门控 Bug 修复：B2:0x{0:X4} -> B2:0x{1:X4}（冷启动直出不黑屏）", callPc, targetAddr));
                }
                else
                {
                    byte[] stub = BuildMjpgClockFixStub(cavePc, dptrAddr, targetAddr);
                    if (stub.Length > caveFree) throw new InvalidOperationException("Bank 2 空洞空间不足。");
                    Buffer.BlockCopy(stub, 0, buf, caveFile, stub.Length);
                    buf[callOff] = 0x12;
                    buf[callOff + 1] = (byte)((cavePc >> 8) & 0xFF);
                    buf[callOff + 2] = (byte)(cavePc & 0xFF);
                    res.Logs.Add(string.Format("✓ 注入 1080p240 / 2K144 MJPEG 时钟解锁修复：B2:0x{0:X4} -> B2:0x{1:X4} ({2} B · DPTR=0x{3:X4} -> 0x{4:X4})",
                        callPc, cavePc, stub.Length, dptrAddr, targetAddr));
                    int adv = (stub.Length + 15) & ~15;
                    caveFile += adv; cavePc += adv; caveFree -= adv;
                }
            }

            if (pureRoi)
            {
                int fmtHookOff;
                ushort fmtXdataAddr, fnHandle, fnSpeed;
                FindUvcFmtCommitSite(buf, out fmtHookOff, out fmtXdataAddr, out fnHandle, out fnSpeed);
                int fmtHookPc = Bank2CodeBase + (fmtHookOff - Bank2FileBase);
                byte[] stub = BuildFmtRemapStub(cavePc, fmtXdataAddr, fnHandle, fnSpeed);
                if (stub.Length > caveFree) throw new InvalidOperationException("Bank 2 空洞空间不足。");
                Buffer.BlockCopy(stub, 0, buf, caveFile, stub.Length);
                buf[fmtHookOff] = 0x12;
                buf[fmtHookOff + 1] = (byte)((cavePc >> 8) & 0xFF);
                buf[fmtHookOff + 2] = (byte)(cavePc & 0xFF);
                for (int k = 3; k < 8; k++) buf[fmtHookOff + k] = 0x00;
                res.Logs.Add(string.Format("✓ 注入纯净模式格式重映射钩子：B2:0x{0:X4} -> B2:0x{1:X4} ({2} B · XDATA=0x{3:X4} · USB3 NV12 1→3)",
                    fmtHookPc, cavePc, stub.Length, fmtXdataAddr));
                int adv = (stub.Length + 15) & ~15;
                caveFile += adv; cavePc += adv; caveFree -= adv;
            }

            if (opt.DisableSharpening || nv12Roi)
            {
                int hookOff = FindUniquePattern(buf, SigModeEnable, Bank2FileBase, b2End, "Mode Commit 0xF04C 钩子点");
                int hookPc = Bank2CodeBase + (hookOff - Bank2FileBase);
                byte[] stub = BuildModeCommitStub(cavePc, opt.DisableSharpening, nv12Roi, opt.FastScanout);
                if (stub.Length > caveFree) throw new InvalidOperationException("Bank 2 空洞空间不足。");
                Buffer.BlockCopy(stub, 0, buf, caveFile, stub.Length);
                buf[hookOff] = 0x12;
                buf[hookOff + 1] = (byte)((cavePc >> 8) & 0xFF);
                buf[hookOff + 2] = (byte)(cavePc & 0xFF);
                buf[hookOff + 3] = 0x00; buf[hookOff + 4] = 0x00; buf[hookOff + 5] = 0x00; buf[hookOff + 6] = 0x00;
                res.Logs.Add(string.Format("✓ 注入视频管线提交钩子：B2:0x{0:X4} -> B2:0x{1:X4} ({2} B · 去锐化={3} · 方形ROI={4} · v6 DMA仲裁={5})",
                    hookPc, cavePc, stub.Length, opt.DisableSharpening ? "开" : "否", nv12Roi ? "开" : "否", opt.FastScanout ? "0x03" : "默认"));
                int adv = (stub.Length + 15) & ~15;
                caveFile += adv; cavePc += adv; caveFree -= adv;
            }

            if (pureRoi)
            {
                PatchPureRoiUsb3(buf, opt.FastScanout, res.Logs);
            }
            else if (nv12Roi)
            {
                int fmtOff = FindUsb3Nv12VsFormatOffset(buf);
                int numFrames = buf[fmtOff + 4];
                if (numFrames < 5)
                    throw new InvalidOperationException("USB3 NV12 帧数不足 5 档，无法原位替换。");
                int p = fmtOff + buf[fmtOff];
                for (int fIdx = 1; fIdx <= numFrames; fIdx++)
                {
                    int ln = buf[p];
                    if (buf[p + 1] != 0x24 || buf[p + 2] != 0x05 || buf[p + 3] != fIdx)
                        throw new InvalidOperationException("解析 NV12 VS_FRAME 列表异常 @ 0x" + p.ToString("X5"));
                    if (fIdx >= 3 && fIdx <= 5)
                    {
                        if (ln != 42 || buf[p + 25] != 4)
                            throw new InvalidOperationException("NV12 Frame#" + fIdx + " 长度非 42 字节，无法原位替换。");
                        int w = DefaultRoiModes[fIdx - 3, 0];
                        int h = DefaultRoiModes[fIdx - 3, 1];
                        byte[] frame = BuildVsFrameUncomp((byte)fIdx, w, h, DefaultRoiIntervals);
                        Buffer.BlockCopy(frame, 0, buf, p, 42);
                        res.Logs.Add(string.Format("✓ 替换 USB3 NV12 Frame#{0} @ 0x{1:X5} -> {2}×{3} @ 240/144/120/60fps", fIdx, p, w, h));
                    }
                    p += ln;
                }

                int nv12Lut = LocateUsb3Nv12Lut(buf);
                for (int i = 0; i < 3; i++)
                {
                    int off = nv12Lut + (2 + i) * 4;
                    WriteU16Be(buf, off, (ushort)DefaultRoiModes[i, 0]);
                    WriteU16Be(buf, off + 2, (ushort)DefaultRoiModes[i, 1]);
                }
                res.Logs.Add(string.Format("✓ 同步更新内部 USB3 NV12 分辨率表 @ 0x{0:X5} (640×640 / 416×416 / 320×320)", nv12Lut));

                PatchTimingSlots(buf, opt.FastScanout ? DefaultRoiFastScanoutTimingRecords : DefaultRoiTimingRecords, opt.FastScanout, res.Logs);
            }

            if (opt.ReplacementEdid256 != null)
            {
                if (opt.ReplacementEdid256.Length != 256)
                    throw new ArgumentException("替换 EDID 必须为 256 字节。");
                if (baseReport.EmbeddedEdidOffset < HeaderSize)
                    throw new InvalidOperationException("原固件中未找到 256 字节内置 EDID 槽位。");
                Buffer.BlockCopy(opt.ReplacementEdid256, 0, buf, baseReport.EmbeddedEdidOffset, 256);
                res.Logs.Add(string.Format("✓ 替换内置 256B EDID @ 0x{0:X5}", baseReport.EmbeddedEdidOffset));
            }

            if (opt.LockLoopoutEdid)
            {
                int edidPlugOff, edidUnplugOff;
                bool edidAlreadyLocked;
                if (!TryFindLoopoutEdidMergeSites(buf, out edidPlugOff, out edidUnplugOff, out edidAlreadyLocked))
                    throw new InvalidOperationException("未在基础固件中找到环出 EDID 合并调用点，无法启用环出 EDID 锁定保护。");
                int plugPc = Bank2CodeBase + (edidPlugOff - Bank2FileBase);
                int unplugPc = Bank2CodeBase + (edidUnplugOff - Bank2FileBase);
                if (edidAlreadyLocked)
                {
                    res.Logs.Add(string.Format("✓ 已内置环出 EDID 锁定保护：B2:0x{0:X4} / B2:0x{1:X4}（走环出不篡改内置 EDID）", plugPc, unplugPc));
                }
                else
                {
                    // Replace plug-in `LCALL 0x2C7B` + retry with `SJMP +0x15; NOP` (jumps straight to HDMI 2.0 SCDC setup),
                    // and replace unplug `LCALL 0x2C7B` with `3x NOP` so flashed EDID stays locked in HDMI RX SRAM 100% intact.
                    buf[edidPlugOff] = 0x80;
                    buf[edidPlugOff + 1] = 0x15;
                    buf[edidPlugOff + 2] = 0x00;
                    buf[edidUnplugOff] = 0x00;
                    buf[edidUnplugOff + 1] = 0x00;
                    buf[edidUnplugOff + 2] = 0x00;
                    res.Logs.Add(string.Format("✓ 注入环出 EDID 锁定保护：B2:0x{0:X4} (SJMP +0x15) / B2:0x{1:X4} (3×NOP)（阻断原厂合并器踩坏自定义 EDID，保留 HDMI 2.0 环出 SCDC 握手）",
                        plugPc, unplugPc));
                }
            }

            string finalUsbName = NormalizeEsportsUsbName(opt.DynamicProductName);
            WriteHeaderDynamicName(buf, finalUsbName);
            res.Logs.Add("✓ 写入专属 USB 设备名称 -> \"" + finalUsbName + "\"");

            string modeKey = pureRoi
                ? (opt.FastScanout ? "E60" : "ESP6")
                : (nv12Roi ? (opt.FastScanout ? "H60" : "HYB3") : (opt.DisableSharpening ? "TUN" : "STD"));
            char s3Digit = pureRoi ? '2' : (nv12Roi ? '4' : (opt.DisableSharpening ? '6' : '0'));
            char s2Digit = pureRoi ? '3' : (nv12Roi ? '5' : (opt.DisableSharpening ? '7' : '1'));
            PatchUsbBrandAndSerials(buf, baseReport.UsbStrings, modeKey, s3Digit, s2Digit, finalUsbName, res.Logs);

            FixChecksums(buf);

            // Verify tail >= 0x18034 completely untouched
            for (int i = ContainerSize; i < buf.Length; i++)
                if (buf[i] != stockBytes[i])
                    throw new InvalidOperationException("内部安全校验失败：检测到 0x18034 尾区被修改！");

            var sectorSet = new SortedSet<int>();
            int changed = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                if (buf[i] != stockBytes[i])
                {
                    changed++;
                    sectorSet.Add((i / 4096) * 4096);
                }
            }

            res.PatchedBytes = buf;
            res.Report = Inspect(buf);
            res.ChangedByteCount = changed;
            res.ChangedSectors = new List<int>(sectorSet);
            if (!res.Report.IsValidContainer)
                throw new InvalidOperationException("生成后容器校验未通过：" + res.Report.ValidationSummary);

            res.Logs.Add(string.Format("✓ 双校验和通过：Hdr=0x{0:X4}, Body=0x{1:X4} | 共改动 {2} B（涉及 {3} 个 4KiB 扇区，0x18034+ 尾区完全未动）",
                res.Report.StoredHeaderSum, res.Report.StoredBodySum, changed, res.ChangedSectors.Count));
            return res;
        }

        private static bool IsUsbSerialString(string val)
        {
            if (string.IsNullOrEmpty(val) || val.Length != 8) return false;
            // Also recognize serial numbers on legacy backups when changing modes.
            if (val.StartsWith("ACP", StringComparison.OrdinalIgnoreCase) ||
                val.StartsWith("ZTK", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < val.Length; i++)
                if (val[i] < '0' || val[i] > '9') return false;
            return true;
        }

        private static void WriteUsbStringAt(byte[] buf, int fileOffset, int origDescLen, string newValue)
        {
            int maxChars = Math.Max(0, (origDescLen - 2) / 2);
            if (newValue.Length > maxChars) return;
            buf[fileOffset] = (byte)(2 + newValue.Length * 2);
            buf[fileOffset + 1] = 0x03;
            for (int i = 0; i < maxChars; i++)
            {
                if (i < newValue.Length)
                {
                    buf[fileOffset + 2 + i * 2] = (byte)(newValue[i] & 0x7F);
                    buf[fileOffset + 2 + i * 2 + 1] = 0x00;
                }
                else
                {
                    buf[fileOffset + 2 + i * 2] = 0x00;
                    buf[fileOffset + 2 + i * 2 + 1] = 0x00;
                }
            }
        }

        private static void PatchUsbBrandAndSerials(
            byte[] buf,
            List<UsbStringEntry> strings,
            string modeKey,
            char usb3Digit,
            char usb2Digit,
            string usbName,
            List<string> logs)
        {
            if (strings == null || strings.Count == 0) return;

            // 1. Scrub any leftover stock manufacturer/product strings in static table
            for (int i = 0; i < strings.Count; i++)
            {
                var e = strings[i];
                if (string.Equals(e.Value, "MACROSILICON", StringComparison.OrdinalIgnoreCase))
                {
                    WriteUsbStringAt(buf, e.FileOffset, e.DescriptorLength, DefaultEsportsUsbName);
                }
                else if (string.Equals(e.Value, "U4 4K60", StringComparison.OrdinalIgnoreCase) ||
                         IsForbiddenStockUsbName(e.Value))
                {
                    string repl = usbName.Length <= e.MaxChars ? usbName : DefaultEsportsUsbName;
                    if (repl.Length <= e.MaxChars)
                        WriteUsbStringAt(buf, e.FileOffset, e.DescriptorLength, repl);
                }
            }

            // 2. Assign deterministic 8-char MS2133 USB3/USB2 Serial Numbers keyed by (mode + usbName)
            //    so Windows PnP NEVER reuses stale registry FriendlyName caches (e.g. "U4 4K60" from stock serial 20260620)!
            uint h = ComputeAsciiLowerFnv1a(modeKey + "|" + usbName);
            ushort h16 = (ushort)((h ^ (h >> 16)) & 0xFFFF);
            string sn3 = string.Format("ACP{0}{1:X4}", usb3Digit, h16);
            string sn2 = string.Format("ACP{0}{1:X4}", usb2Digit, h16);

            int snCount = 0;
            for (int i = 0; i < strings.Count; i++)
            {
                var e = strings[i];
                if (e.MaxChars == 8 && IsUsbSerialString(e.Value))
                {
                    string targetSn = (snCount == 0) ? sn3 : sn2;
                    WriteUsbStringAt(buf, e.FileOffset, e.DescriptorLength, targetSn);
                    snCount++;
                    if (snCount >= 2) break;
                }
            }
            if (snCount > 0)
            {
                logs.Add(string.Format("✓ 更新专属 USB 序列号 -> {0} / {1}（自动清除 Windows 原厂名称缓存，即插即显 \"{2}\"）",
                    sn3, sn2, usbName));
            }
        }

        public static byte[] PatchEmbeddedEdid(byte[] firmwareImage, byte[] newEdid256)
        {
            if (newEdid256 == null || newEdid256.Length != 256)
                throw new ArgumentException("EDID 必须为 256 字节。");
            Ms2133FirmwareReport rep = Inspect(firmwareImage);
            if (!rep.IsValidContainer)
                throw new InvalidOperationException("原固件校验未通过：" + rep.ValidationSummary);
            if (rep.EmbeddedEdidOffset < HeaderSize)
                throw new InvalidOperationException("未在当前固件 Bank 0 中找到内置 256 字节 EDID 块。");

            var patched = (byte[])firmwareImage.Clone();
            Buffer.BlockCopy(newEdid256, 0, patched, rep.EmbeddedEdidOffset, 256);
            FixChecksums(patched);
            return patched;
        }

        public static byte[] PatchUsbStringInPlace(byte[] firmwareImage, UsbStringEntry entry, string newValue)
        {
            if (entry == null) throw new ArgumentNullException("entry");
            if (string.IsNullOrEmpty(newValue)) throw new ArgumentException("新字符串不能为空。");
            if (newValue.Length > entry.MaxChars)
                throw new ArgumentException(string.Format("原位替换不能超过原始长度上限 {0} 字符（当前 {1} 字符）。", entry.MaxChars, newValue.Length));

            var patched = (byte[])firmwareImage.Clone();
            for (int i = 0; i < entry.MaxChars; i++)
            {
                char ch = i < newValue.Length ? newValue[i] : ' ';
                patched[entry.FileOffset + 2 + i * 2] = (byte)(ch & 0x7F);
                patched[entry.FileOffset + 2 + i * 2 + 1] = 0x00;
            }
            FixChecksums(patched);
            return patched;
        }

        public static string FormatReportText(Ms2133FirmwareReport r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== MS2133 固件校验报告 ===");
            sb.AppendLine(string.Format("镜像大小   : {0:0.0} KiB ({1} B)", r.FileLength / 1024.0, r.FileLength));
            sb.AppendLine(string.Format("校验状态   : {0}", r.IsValidContainer ? "校验通过 ✓" : r.ValidationSummary));
            sb.AppendLine(string.Format("USB 设备名 : {0}", string.IsNullOrEmpty(r.HeaderDynamicName) ? "(默认)" : r.HeaderDynamicName));
            if (!r.IsValidContainer) return sb.ToString();
            sb.AppendLine(string.Format("固件模式   : {0}",
                r.IsPureRoiDescriptors
                    ? "MS2133 电竞低延迟模式 (640/512/416/320/256 NV12 @ 240Hz 中心裁剪) ✓"
                    : (r.HasNv12SquareRoiPatch
                        ? "MS2133 电竞全能模式 (含 240Hz 中心裁剪) ✓"
                        : "MS2133 普通采集卡模式 (全分辨率标准输出) ✓")));
            sb.AppendLine(string.Format("SHA-256    : {0}", r.FullSha256 ?? "-"));
            sb.AppendLine(string.Format("双校验和   : Hdr=0x{0:X4} ({1}) · Body=0x{2:X4} ({3})",
                r.StoredHeaderSum, r.StoredHeaderSum == r.ComputedHeaderSum ? "OK" : "FAIL",
                r.StoredBodySum, r.StoredBodySum == r.ComputedBodySum ? "OK" : "FAIL"));

            if (r.EmbeddedEdidOffset >= 0 && r.EmbeddedEdid != null)
            {
                sb.AppendLine(string.Format("内置 EDID  : {0} ({1}) · 首选 {2} · {3}",
                    r.EmbeddedEdid.DisplayName, r.EmbeddedEdid.Manufacturer,
                    r.EmbeddedEdid.PreferredSummary, r.EmbeddedEdid.Has4KRisk ? "含4K" : "纯净无4K ✓"));
            }
            else
            {
                sb.AppendLine("内置 EDID  : 未识别");
            }
            sb.AppendLine(string.Format("环出 EDID  : {0}",
                r.HasLoopoutEdidLockPatch ? "已锁定内置 EDID（走环出不篡改） ✓" : "原厂自动合并（走环出时按显示器重算）"));

            if (r.IsPureRoiDescriptors)
                sb.AppendLine("USB 3.0    : NV12 正方形裁剪。下表还包含 USB 2.0 兼容格式。");
            sb.AppendLine(string.Format("固件内视频描述符 ({0} 个)", r.UvcFrames.Count));
            int limit = Math.Min(r.UvcFrames.Count, 36);
            for (int i = 0; i < limit; i++)
                sb.AppendLine("  " + r.UvcFrames[i].ToString());
            if (r.UvcFrames.Count > limit)
                sb.AppendLine(string.Format("  ... 其余 {0} 项省略", r.UvcFrames.Count - limit));

            return sb.ToString();
        }
    }
}
