using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MS2133Studio
{
    public sealed class TimingEntry
    {
        public string Source { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int HBlank { get; set; }
        public int VBlank { get; set; }
        public int HFrontPorch { get; set; }
        public int HSyncWidth { get; set; }
        public int HBackPorch { get; set; }
        public int VFrontPorch { get; set; }
        public int VSyncWidth { get; set; }
        public int VBackPorch { get; set; }
        public int WidthMm { get; set; }
        public int HeightMm { get; set; }
        public int BorderH { get; set; }
        public int BorderV { get; set; }
        public byte Flags { get; set; }
        public double RefreshHz { get; set; }
        public double PixelClockMHz { get; set; }
        public double HFreqKHz { get; set; }
        public bool Is4KOrAbove { get { return Width >= 3840 || Height >= 2160; } }
        public override string ToString()
        {
            return string.Format("{0}: {1}×{2} @ {3:0.00} Hz ({4:0.00} MHz, {5}×{6}mm)", Source, Width, Height, RefreshHz, PixelClockMHz, WidthMm, HeightMm);
        }
    }

    public sealed class EdidTimingPreset
    {
        public string Label { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double RefreshHz { get; set; }
        public bool IsCustom { get; set; }
        public bool LateScan { get; set; }
    }

    public sealed class EdidMonitorPreset
    {
        public string Label { get; set; }
        public string Manufacturer { get; set; }
        public string DisplayName { get; set; }
        public ushort ProductCode { get; set; }
        public int ManufactureWeek { get; set; }
        public int ManufactureYear { get; set; }
        public string DefaultSerialString { get; set; }
        public int PhysicalWidthMm { get; set; }
        public int PhysicalHeightMm { get; set; }
        public string ChromaticityHex { get; set; }
    }

    public sealed class EdidTimingCalcInfo
    {
        public bool Valid { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double ActualRefreshHz { get; set; }
        public double PixelClockMHz { get; set; }
        public double HFreqKHz { get; set; }
        public string TimingSource { get; set; }
        public string Error { get; set; }
        public byte[] DtdBytes { get; set; }
    }

    public sealed class EdidInfo
    {
        public bool ValidLength { get; set; }
        public bool Block0ChecksumOk { get; set; }
        public bool Block1ChecksumOk { get; set; }
        public string Manufacturer { get; set; }
        public ushort ProductCode { get; set; }
        public uint SerialNumber { get; set; }
        public string SerialString { get; set; }
        public int ManufactureWeek { get; set; }
        public int ManufactureYear { get; set; }
        public string DisplayName { get; set; }
        public string EdidVersion { get; set; }
        public int EdidMajor { get; set; }
        public int EdidMinor { get; set; }
        public byte VideoInputByte { get; set; }
        public byte FeatureSupportByte { get; set; }
        public int ColorBitDepth { get; set; }
        public string DigitalInterface { get; set; }
        public int BaseWidthCm { get; set; }
        public int BaseHeightCm { get; set; }
        public bool HasRangeLimits { get; set; }
        public byte RangeLimitOffsetFlags { get; set; }
        public byte RangeLimitTimingType { get; set; }
        public int MinVHz { get; set; }
        public int MaxVHz { get; set; }
        public int MinHKHz { get; set; }
        public int MaxHKHz { get; set; }
        public int MaxPclkMHz { get; set; }
        public byte CtaHeaderFlags { get; set; }
        public int Hdmi14MaxTmdsMHz { get; set; }
        public int Hdmi20MaxTmdsMHz { get; set; }
        public int HfVsdbDc420Byte { get; set; }
        public int VcdbByte { get; set; }
        public int VsdbPhysAddrOffset { get; set; }
        public bool HasAudio { get; set; }
        public bool HasSpeakerAllocation { get; set; }
        public List<TimingEntry> Timings { get; set; }
        public List<int> Vics { get; set; }
        public List<int> FourKVics { get; set; }
        public List<string> ComplianceIssues { get; set; }
        public bool IsCompliant { get { return ValidLength && ComplianceIssues.Count == 0; } }
        public bool Has4KRisk { get; set; }
        public bool Has2K { get; set; }
        public int PreferredWidth { get; set; }
        public int PreferredHeight { get; set; }
        public double PreferredRefreshHz { get; set; }
        public double MaxTimingPclkMHz { get; set; }
        public bool PreferredIs1080p240 { get; set; }
        public bool IsSingleModeLocked { get; set; }
        public string PreferredSummary { get; set; }
        public string Sha256 { get; set; }
        public byte[] RawBytes { get; set; }

        public EdidInfo()
        {
            Timings = new List<TimingEntry>();
            Vics = new List<int>();
            FourKVics = new List<int>();
            ComplianceIssues = new List<string>();
            HfVsdbDc420Byte = -1;
            VcdbByte = -1;
        }
    }

    public sealed class ExternalEdidImportResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public bool UseRawBytesDirectly { get; set; }
        public byte[] Raw256Bytes { get; set; }
        public string AdaptReason { get; set; }
        public string Manufacturer { get; set; }
        public string DisplayName { get; set; }
        public ushort ProductCode { get; set; }
        public uint SerialNumber { get; set; }
        public string SerialString { get; set; }
        public int ManufactureWeek { get; set; }
        public int ManufactureYear { get; set; }
        public int PhysicalWidthMm { get; set; }
        public int PhysicalHeightMm { get; set; }
        public byte[] Chromaticity { get; set; }
        public string PreferredSummary { get; set; }
    }

    public sealed class EdidBuildOptions
    {
        public string Manufacturer = "AUS";
        public string DisplayName = "VG259QM";
        public ushort ProductCode = 0x25A8;
        public uint SerialNumber = 0;                 // 0 => auto-derived from SerialString
        public string SerialString = "DEMO21330001";  // Synthetic EDID identifier
        public int ManufactureWeek = 51;              // 1..53 (real VG259QM: 2020 Week 51)
        public int ManufactureYear = 2020;            // 1995..current year
        public int PhysicalWidthMm = 0;               // 0 => auto-resolved from TargetWidth/TargetHeight
        public int PhysicalHeightMm = 0;              // 0 => auto-resolved from TargetWidth/TargetHeight
        public byte[] Chromaticity = null;            // 10 bytes (bytes 25..34); null => calibrated panel default

        // Target primary resolution & refresh rate (BaseDesc[0] Preferred Timing Mode)
        public int TargetWidth = 1920;
        public int TargetHeight = 1080;
        public double TargetRefreshHz = 240.0;

        // True: prefer proven MS2133/exact timing (or CVT-RB v2 compact blanking for custom modes)
        // False: 1080p240 stock 239.96Hz / 1440p144 CVT-RB v2 586.59MHz / custom CVT-RB v1
        public bool PreferProvenOrCompactTiming = true;

        // True: for 1920x1080@240Hz, use 595.20MHz Late-Active timing (HT=2000, VT=1240, VFP=1, VBP=156)
        //       compresses active HDMI scan 3.93ms -> 3.63ms (-0.30ms input scan + -0.11ms ROI tail) within 595.5MHz RX spec
        public bool UltraLowLatency240Timing = false;

        public bool Exact240Hz
        {
            get { return PreferProvenOrCompactTiming; }
            set { PreferProvenOrCompactTiming = value; }
        }

        // Strict single-mode lock: only emit Preferred DTD0 (+ HDMI-mandatory 640x480p60)
        public bool StrictSingleMode = false;

        public bool Include144Hz = false;
        public bool Include120Hz = false;
        public bool Include60HzFallback = true;
        public bool IncludeAudio = true;
    }

    public static class EdidEngine
    {
        public const double MaxMs2133PixelClockMHz = 600.0;

        // Calibrated 10-byte chromaticity tables (EDID bytes 25..34, all D65 white point 0.313, 0.329)
        private const string ChromaAsusVg259qm = "0875a6574ea3260c5054"; // AUO M250HAN01.7 IPS (real VG259QM dump)
        private const string ChromaBenqXl      = "9de1a654549f260d5054"; // AUO 24.5" TN D65 (real ZOWIE XL series)
        private const string ChromaSrgbIps     = "ee91a3544c99260f5054"; // Standard 99% sRGB / BT.709 D65 IPS

        public static readonly EdidMonitorPreset[] MonitorPresets = new[]
        {
            new EdidMonitorPreset
            {
                Label = "华硕 VG259QM (AUS · 0x25A8 · 24.5\")",
                Manufacturer = "AUS",
                DisplayName = "VG259QM",
                ProductCode = 0x25A8,
                ManufactureWeek = 51,
                ManufactureYear = 2020,
                DefaultSerialString = "DEMO21330001",
                PhysicalWidthMm = 544,
                PhysicalHeightMm = 303,
                ChromaticityHex = ChromaAsusVg259qm
            },
            new EdidMonitorPreset
            {
                Label = "卓威 XL2546K (BNQ · 0x7F67 · 24.5\")",
                Manufacturer = "BNQ",
                DisplayName = "ZOWIE XL LCD",
                ProductCode = 0x7F67,
                ManufactureWeek = 38,
                ManufactureYear = 2021,
                DefaultSerialString = "DEMO21330002",
                PhysicalWidthMm = 544,
                PhysicalHeightMm = 303,
                ChromaticityHex = ChromaBenqXl
            },
            new EdidMonitorPreset
            {
                Label = "外星人 AW2521HF (DEL · 0xA160 · 24.5\")",
                Manufacturer = "DEL",
                DisplayName = "AW2521HF",
                ProductCode = 0xA160,
                ManufactureWeek = 24,
                ManufactureYear = 2021,
                DefaultSerialString = "DEMO21330003",
                PhysicalWidthMm = 544,
                PhysicalHeightMm = 303,
                ChromaticityHex = ChromaSrgbIps
            },
            new EdidMonitorPreset
            {
                Label = "华硕 VG27AQ (AUS · 0x278F · 27\" 2K)",
                Manufacturer = "AUS",
                DisplayName = "VG27AQ",
                ProductCode = 0x278F,
                ManufactureWeek = 18,
                ManufactureYear = 2022,
                DefaultSerialString = "DEMO21330004",
                PhysicalWidthMm = 597,
                PhysicalHeightMm = 336,
                ChromaticityHex = ChromaSrgbIps
            },
            new EdidMonitorPreset
            {
                Label = "MS2133 240Hz (ACP · 0x2133 · 24.5\")",
                Manufacturer = "ACP",
                DisplayName = "MS2133 240",
                ProductCode = 0x2133,
                ManufactureWeek = 25,
                ManufactureYear = 2024,
                DefaultSerialString = "DEMO21330005",
                PhysicalWidthMm = 544,
                PhysicalHeightMm = 303,
                ChromaticityHex = ChromaSrgbIps
            }
        };

        public static readonly EdidTimingPreset[] TimingPresets = new[]
        {
            new EdidTimingPreset { Label = "1920×1080 @ 240Hz  (1080p240 标准兼容 · 推荐)", Width = 1920, Height = 1080, RefreshHz = 240 },
            new EdidTimingPreset { Label = "1920×1080 @ 240Hz  (1080p240 极速晚扫 595MHz · -0.3ms)", LateScan = true, Width = 1920, Height = 1080, RefreshHz = 240 },
            new EdidTimingPreset { Label = "2560×1440 @ 144Hz  (2K 144Hz · 物理环出推荐)",  Width = 2560, Height = 1440, RefreshHz = 144 },
            new EdidTimingPreset { Label = "2560×1440 @ 120Hz  (2K 120Hz · 硬件校验时序)",  Width = 2560, Height = 1440, RefreshHz = 120 },
            new EdidTimingPreset { Label = "2560×1440 @ 60Hz   (2K 60Hz · CVT-RB 标准)",    Width = 2560, Height = 1440, RefreshHz = 60 },
            new EdidTimingPreset { Label = "1920×1080 @ 144Hz  (1080p144 · 裁剪兼容)",      Width = 1920, Height = 1080, RefreshHz = 144 },
            new EdidTimingPreset { Label = "1920×1080 @ 120Hz  (1080p120 · 裁剪兼容)",      Width = 1920, Height = 1080, RefreshHz = 120 },
            new EdidTimingPreset { Label = "1920×1080 @ 60Hz   (1080p60 · CTA 标准)",       Width = 1920, Height = 1080, RefreshHz = 60 },
            new EdidTimingPreset { Label = "3840×2160 @ 60Hz   (4K 60Hz · HDMI 2.0 600MHz 原生支持)",     Width = 3840, Height = 2160, RefreshHz = 60 },
            new EdidTimingPreset { Label = "自定义分辨率 / 刷新率组合 (CVT-RB 自动计算)",   Width = 0,    Height = 0,    RefreshHz = 0, IsCustom = true }
        };

        // Hardware-validated 18-byte DTD timings for MS2133 HDMI 2.0 receiver (physical mm bytes 12..14 unified dynamically)
        private static readonly byte[] Dtd1080p240Exact    = HexToBytes("15df80a07038404030403500202f2100001e"); // 571.09 MHz -> 240.00 Hz (HT=2080, VT=1144)
        private static readonly byte[] Dtd1080p240LateScan = HexToBytes("80e880507038a04008201300202f2100001a"); // 595.20 MHz -> 240.00 Hz (HT=2000, VT=1240, VFP=1, VBP=156 -> active 3.63ms, -0.30ms!)
        private static readonly byte[] Dtd1080p240Stock    = HexToBytes("0cdf80a07038404030403500202f2100001e"); // 571.00 MHz -> 239.96 Hz
        private static readonly byte[] Dtd1080p144       = HexToBytes("1c82808870382d4030203500202f2100001a"); // 333.08 MHz -> 144.00 Hz
        private static readonly byte[] Dtd1080p144Stock  = HexToBytes("fc7e80887038124018203500202f2100001e"); // 325.08 MHz -> 144.00 Hz (standard)
        private static readonly byte[] Dtd1080p120       = HexToBytes("8b6f80a07038404030203500202f2100001e"); // 285.55 MHz -> 120.00 Hz
        private static readonly byte[] Dtd1080p60        = HexToBytes("023a801871382d40582c4500202f2100001e"); // 148.50 MHz -> 60.00 Hz
        private static readonly byte[] Dtd1440p144Stock  = HexToBytes("9ee80078a0a067500820980455502100001e"); // 595.50 MHz -> 144.01 Hz (standard)
        private static readonly byte[] Dtd1440p120Stock  = HexToBytes("6fc200a0a0a055503020350055502100001e"); // 497.75 MHz -> 120.00 Hz (standard)
        private static readonly byte[] Dtd2160p60Stock   = HexToBytes("08e80030f2705a80b0588a006d552100001e"); // 594.00 MHz -> 60.00 Hz (standard)

        private static readonly HashSet<int> FourKVicSet = new HashSet<int> { 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107 };

        public static byte[] BuildPure1080p240Edid(EdidBuildOptions opt)
        {
            return BuildEdid(opt);
        }

        public static void ResolvePhysicalSize(EdidBuildOptions opt, out int widthMm, out int heightMm, out int widthCm, out int heightCm)
        {
            int tw = (opt != null && opt.TargetWidth > 0) ? opt.TargetWidth : 1920;
            int th = (opt != null && opt.TargetHeight > 0) ? opt.TargetHeight : 1080;

            if (opt != null && opt.PhysicalWidthMm >= 100 && opt.PhysicalWidthMm <= 2500 &&
                opt.PhysicalHeightMm >= 100 && opt.PhysicalHeightMm <= 2500)
            {
                // Verify caller-supplied physical aspect ratio is compatible with target aspect ratio (within 10%)
                double targetAr = (double)tw / th;
                double physAr = (double)opt.PhysicalWidthMm / opt.PhysicalHeightMm;
                if (Math.Abs(physAr - targetAr) / targetAr <= 0.10)
                {
                    widthMm = opt.PhysicalWidthMm;
                    heightMm = opt.PhysicalHeightMm;
                    widthCm = (int)Math.Round(widthMm / 10.0, MidpointRounding.AwayFromZero);
                    heightCm = (int)Math.Round(heightMm / 10.0, MidpointRounding.AwayFromZero);
                    return;
                }
            }

            if (tw == 1920 && th == 1080) { widthMm = 544; heightMm = 303; }
            else if (tw == 2560 && th == 1440) { widthMm = 597; heightMm = 336; }
            else if (tw == 3840 && th == 2160) { widthMm = 600; heightMm = 338; }
            else if (tw == 2560 && th == 1600) { widthMm = 544; heightMm = 340; }
            else
            {
                heightMm = 336;
                widthMm = Math.Max(200, Math.Min(900, (int)Math.Round(heightMm * ((double)tw / th))));
            }
            widthCm = (int)Math.Round(widthMm / 10.0, MidpointRounding.AwayFromZero);
            heightCm = (int)Math.Round(heightMm / 10.0, MidpointRounding.AwayFromZero);
        }

        public static string GenerateCompliantSerial(string manufacturer, int year, int week, Random rng)
        {
            if (rng == null) rng = new Random();
            string mfg = (manufacturer ?? "AUS").Trim().ToUpperInvariant();
            int y = Math.Max(2018, Math.Min(2025, year));
            int w = Math.Max(1, Math.Min(53, week));
            int month = Math.Max(1, Math.Min(12, ((w - 1) * 12) / 53 + 1));

            if (mfg == "AUS")
            {
                const string yearCodes = "JKLMNPRS";
                char yc = yearCodes[Math.Max(0, Math.Min(yearCodes.Length - 1, y - 2018))];
                char mc = (month <= 9) ? (char)('0' + month) : (char)('A' + (month - 10));
                return string.Format("{0}{1}LMQS{2:D6}", yc, mc, rng.Next(100000, 999999));
            }
            if (mfg == "BNQ")
            {
                const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
                char c1 = letters[rng.Next(letters.Length)];
                return string.Format("K{0}{1}{2:D5}SL0", rng.Next(1, 10), c1, rng.Next(10000, 99999));
            }
            if (mfg == "DEL")
            {
                const string alphaNum = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
                var sb = new StringBuilder("CN0");
                for (int i = 0; i < 7; i++) sb.Append(alphaNum[rng.Next(alphaNum.Length)]);
                return sb.ToString();
            }
            return string.Format("ACP213{0:D6}", rng.Next(100000, 999999));
        }

        public static string GenerateDeterministicAsusSerial(int year, int week, uint cardOrdinal)
        {
            int y = Math.Max(2018, Math.Min(2025, year));
            int w = Math.Max(1, Math.Min(53, week));
            int month = Math.Max(1, Math.Min(12, ((w - 1) * 12) / 53 + 1));
            const string yearCodes = "JKLMNPRS";
            char yc = yearCodes[Math.Max(0, Math.Min(yearCodes.Length - 1, y - 2018))];
            char mc = (month <= 9) ? (char)('0' + month) : (char)('A' + (month - 10));
            uint suffix = 127000u + (cardOrdinal % 800000u);
            return string.Format("{0}{1}LMQS{2:D6}", yc, mc, suffix);
        }

        public static uint DeriveNumericSerial(string manufacturer, string serialString)
        {
            string mfg = (manufacturer ?? "").Trim().ToUpperInvariant();
            string s = SanitizeSerialString(serialString, mfg, 2020, 51);

            if (mfg == "DEL" && s.Length >= 4)
            {
                int start = s.Length - 4;
                uint packed = (uint)s[start] | ((uint)s[start + 1] << 8) | ((uint)s[start + 2] << 16) | ((uint)s[start + 3] << 24);
                if (IsValidNumericSerial(packed)) return packed;
            }

            var digits = new StringBuilder();
            foreach (char ch in s)
            {
                if (ch >= '0' && ch <= '9') digits.Append(ch);
            }
            if (digits.Length > 0)
            {
                string dStr = digits.Length > 8 ? digits.ToString(digits.Length - 8, 8) : digits.ToString();
                uint parsed;
                if (uint.TryParse(dStr, out parsed) && IsValidNumericSerial(parsed))
                    return parsed;
            }

            uint hash = 2166136261u;
            foreach (char ch in s)
            {
                hash ^= (byte)ch;
                hash *= 16777619u;
            }
            uint res = 100000u + (hash % 89000000u);
            return IsValidNumericSerial(res) ? res : 127093u;
        }

        private static bool IsValidNumericSerial(uint sn)
        {
            if (sn == 0u || sn == 0x01010101u || sn == 0xFFFFFFFFu) return false;
            if (sn == 240u || sn == 1440u || sn == 1600u || sn < 1000u) return false;
            return true;
        }

        public static EdidTimingCalcInfo CalculateTiming(int width, int height, double refreshHz, bool preferProvenOrCompact)
        {
            return CalculateTiming(width, height, refreshHz, preferProvenOrCompact, false);
        }

        public static EdidTimingCalcInfo CalculateTiming(int width, int height, double refreshHz, bool preferProvenOrCompact, bool ultraLowLatency240)
        {
            var res = new EdidTimingCalcInfo { Width = width, Height = height };
            if (width < 640 || width > 4094 || (width % 2) != 0)
            {
                res.Error = "宽度必须为 640~4094 之间的偶数（如 1920、2560）。";
                return res;
            }
            if (height < 480 || height > 2160 || (height % 2) != 0)
            {
                res.Error = "高度必须为 480~2160 之间的偶数（如 1080、1440）。";
                return res;
            }
            if (double.IsNaN(refreshHz) || double.IsInfinity(refreshHz) || refreshHz < 23.9 || refreshHz > 255.0)
            {
                res.Error = "刷新率必须在 24~255 Hz 之间（EDID 与芯片单字节帧率上限 255Hz）。";
                return res;
            }

            string source;
            byte[] dtd = ResolveDtd(width, height, refreshHz, preferProvenOrCompact, ultraLowLatency240, out source);
            if (dtd == null)
            {
                res.Error = "无法为该分辨率/刷新率生成合法的 EDID 1.4 DTD 时序。";
                return res;
            }

            var parsed = ParseDtd(dtd, 0, source);
            res.DtdBytes = dtd;
            res.TimingSource = source;
            res.ActualRefreshHz = parsed.RefreshHz;
            res.PixelClockMHz = parsed.PixelClockMHz;
            res.HFreqKHz = parsed.HFreqKHz;

            if (parsed.PixelClockMHz > MaxMs2133PixelClockMHz + 0.01)
            {
                res.Valid = false;
                res.Error = string.Format("像素时钟 {0:0.00} MHz 超出 HDMI 2.0 硬件上限 (600.00 MHz)，硬件无法锁定！", parsed.PixelClockMHz);
                return res;
            }

            res.Valid = true;
            return res;
        }

        public static byte[] BuildEdid(EdidBuildOptions opt)
        {
            if (opt == null) opt = new EdidBuildOptions();

            var primaryCalc = CalculateTiming(opt.TargetWidth, opt.TargetHeight, opt.TargetRefreshHz, opt.PreferProvenOrCompactTiming, opt.UltraLowLatency240Timing);
            if (!primaryCalc.Valid)
                throw new ArgumentException(primaryCalc.Error);

            int wMm, hMm, wCm, hCm;
            ResolvePhysicalSize(opt, out wMm, out hMm, out wCm, out hCm);

            int mfrYear = opt.ManufactureYear;
            if (mfrYear < 1995 || mfrYear > DateTime.Now.Year) mfrYear = 2020;
            int mfrWeek = opt.ManufactureWeek;
            if (mfrWeek < 1 || mfrWeek > 53) mfrWeek = 51;

            string mfgClean = NormalizeManufacturer(opt.Manufacturer);
            string serialStr = SanitizeSerialString(opt.SerialString, mfgClean, mfrYear, mfrWeek);
            uint numericSn = IsValidNumericSerial(opt.SerialNumber) ? opt.SerialNumber : DeriveNumericSerial(mfgClean, serialStr);

            byte[] edid = new byte[256];
            byte[] primaryDtd = PatchDtdPhysicalSize(primaryCalc.DtdBytes, wMm, hMm);

            var allDtds = new List<TimingEntry>();
            allDtds.Add(ParseDtd(primaryDtd, 0, "首选 DTD0"));

            // Optional extension DTDs (60Hz fallback + 144Hz + 120Hz) — placed cleanly in Block 1 so Block 0 always keeps 0xFF Serial!
            var extDtdBytes = new List<byte[]>();
            bool emit60Fallback = !opt.StrictSingleMode && opt.Include60HzFallback && opt.TargetRefreshHz > 61.0;
            if (emit60Fallback)
            {
                var calc60 = CalculateTiming(opt.TargetWidth, opt.TargetHeight, 60.0, true);
                if (calc60.Valid)
                {
                    byte[] d60 = PatchDtdPhysicalSize(calc60.DtdBytes, wMm, hMm);
                    extDtdBytes.Add(d60);
                    allDtds.Add(ParseDtd(d60, 0, "扩展 DTD"));
                }
                else
                {
                    emit60Fallback = false;
                }
            }

            bool emit144 = !opt.StrictSingleMode && opt.Include144Hz && opt.TargetRefreshHz > 145.0;
            if (emit144)
            {
                var c144 = CalculateTiming(opt.TargetWidth, opt.TargetHeight, 144.0, true);
                if (c144.Valid)
                {
                    byte[] d144 = PatchDtdPhysicalSize(c144.DtdBytes, wMm, hMm);
                    extDtdBytes.Add(d144);
                    allDtds.Add(ParseDtd(d144, 0, "扩展 DTD"));
                }
            }

            bool emit120 = !opt.StrictSingleMode && opt.Include120Hz && opt.TargetRefreshHz > 121.0;
            if (emit120)
            {
                var c120 = CalculateTiming(opt.TargetWidth, opt.TargetHeight, 120.0, true);
                if (c120.Valid)
                {
                    byte[] d120 = PatchDtdPhysicalSize(c120.DtdBytes, wMm, hMm);
                    extDtdBytes.Add(d120);
                    allDtds.Add(ParseDtd(d120, 0, "扩展 DTD"));
                }
            }

            // === Block 0 (128 bytes, VESA E-EDID 1.4) ===
            byte[] hdr = HexToBytes("00ffffffffffff00");
            Buffer.BlockCopy(hdr, 0, edid, 0, 8);

            ushort mfgPacked = EncodeManufacturer(mfgClean);
            edid[8] = (byte)((mfgPacked >> 8) & 0xff);
            edid[9] = (byte)(mfgPacked & 0xff);
            edid[10] = (byte)(opt.ProductCode & 0xff);
            edid[11] = (byte)((opt.ProductCode >> 8) & 0xff);
            BitConverter.GetBytes(numericSn).CopyTo(edid, 12);
            edid[16] = (byte)mfrWeek;
            edid[17] = (byte)(mfrYear - 1990);

            // VESA E-EDID 1.4 (required for >255 kHz H-rate range offset & HDMI-a digital input metadata)
            edid[18] = 1;
            edid[19] = 4;

            // Basic Display Parameters — 100% synchronized with DTD physical mm & CTA-861 color formats
            edid[20] = 0xA2;         // Digital, 8 bits per primary color, HDMI-a interface
            edid[21] = (byte)wCm;    // Horizontal Screen Size in cm (matches DTD wMm within <=5mm)
            edid[22] = (byte)hCm;    // Vertical Screen Size in cm (matches DTD hMm within <=5mm)
            edid[23] = 0x78;         // Gamma = 2.20
            edid[24] = 0x3A;         // Active-Off + RGB 4:4:4 & YCrCb 4:4:4 & YCrCb 4:2:2 + Preferred Timing Mode (non-continuous)

            byte[] chroma = ResolveChromaticity(opt, mfgClean);
            Buffer.BlockCopy(chroma, 0, edid, 25, 10);

            // Established timings: only HDMI-mandatory 640x480@60 safe fallback
            edid[35] = 0x20;
            edid[36] = 0x00;
            edid[37] = 0x00;

            // Standard timings: all unused (0x01 0x01) -> no unwanted extra modes
            for (int i = 38; i < 54; i++) edid[i] = 0x01;

            // Canonical Factory Block 0 Descriptor Layout:
            //   BaseDesc[0] (54..71)  : Preferred Timing Mode DTD
            //   BaseDesc[1] (72..89)  : Display Range Limits (0xFD, EDID 1.4 Range Limits Only)
            //   BaseDesc[2] (90..107) : Display Product Name (0xFC)
            //   BaseDesc[3] (108..125): Display Product Serial Number (0xFF)
            Buffer.BlockCopy(primaryDtd, 0, edid, 54, 18);
            byte[] rangeLimits = BuildRangeLimitsDescriptor(allDtds);
            Buffer.BlockCopy(rangeLimits, 0, edid, 72, 18);
            string safeName = SanitizeDisplayName(opt.DisplayName, opt.TargetHeight);
            WriteAsciiDescriptor(edid, 90, 0xfc, safeName);
            WriteAsciiDescriptor(edid, 108, 0xff, serialStr);

            // Extension flag = 1
            edid[126] = 1;
            edid[127] = ComputeChecksum(edid, 0, 127);

            // === Block 1 (CTA-861 Rev 3) ===
            var cta = new List<byte>();

            // Tag 2: Video Data Block — ONLY add standard VICs matching the chosen resolution!
            var vics = new List<byte>();
            if (opt.TargetWidth == 1920 && opt.TargetHeight == 1080)
            {
                if (Math.Abs(opt.TargetRefreshHz - 60.0) < 0.5 || emit60Fallback) vics.Add(16); // 1080p60
                if (Math.Abs(opt.TargetRefreshHz - 120.0) < 0.5 || emit120) vics.Add(63);       // 1080p120
            }
            else if (opt.TargetWidth == 3840 && opt.TargetHeight == 2160)
            {
                if (Math.Abs(opt.TargetRefreshHz - 60.0) < 0.5 || emit60Fallback) vics.Add(97); // 4K60
            }
            else if (opt.TargetWidth == 1280 && opt.TargetHeight == 720)
            {
                if (Math.Abs(opt.TargetRefreshHz - 60.0) < 0.5 || emit60Fallback) vics.Add(4);  // 720p60
            }
            // HDMI mandatory fallback VIC 1 (640x480p60)
            vics.Add(1);
            cta.Add((byte)((2 << 5) | vics.Count));
            cta.AddRange(vics);

            // Tag 1 & Tag 4: Audio + Speaker Allocation
            if (opt.IncludeAudio)
            {
                cta.Add((byte)((1 << 5) | 3));
                cta.AddRange(new byte[] { 0x09, 0x07, 0x07 }); // LPCM 2ch 32/44.1/48kHz 16/20/24-bit
                cta.Add((byte)((4 << 5) | 3));
                cta.AddRange(new byte[] { 0x01, 0x00, 0x00 }); // FL/FR stereo
            }

            // Tag 3: HDMI 1.4b VSDB (OUI 00-0C-03) — Byte 6 = 0x00 (8bpc matching Byte 20 = 0xA2), MaxTMDS = 340 MHz
            cta.Add((byte)((3 << 5) | 7));
            cta.AddRange(new byte[] { 0x03, 0x0c, 0x00, 0x10, 0x00, 0x00, 0x44 });

            // Tag 3: HDMI 2.0 HF-VSDB (OUI C4-5D-D8) — MaxTMDS = 600 MHz, SCDC=1, Byte 7 = 0x00 (no 4:2:0 deep color)
            cta.Add((byte)((3 << 5) | 7));
            cta.AddRange(new byte[] { 0xd8, 0x5d, 0xc4, 0x01, 0x78, 0x80, 0x00 });

            // Tag 7, Extended Tag 0x00: Video Capability Data Block (VCDB)
            // 0xCA = QY(1) | QS(1) | S_PT(00: follows IT/CE) | S_IT(10: Always Underscanned) | S_CE(10: Always Underscanned)
            cta.Add((byte)((7 << 5) | 2));
            cta.AddRange(new byte[] { 0x00, 0xca });

            int dtdStart = 4 + cta.Count;
            edid[128] = 0x02;
            edid[129] = 0x03;
            edid[130] = (byte)dtdStart;
            edid[131] = (byte)(opt.IncludeAudio ? 0xf1 : 0xb1); // Underscan + Audio + YCbCr444/422 + 1 native DTD
            Buffer.BlockCopy(cta.ToArray(), 0, edid, 132, cta.Count);

            int dtdPos = 128 + dtdStart;
            foreach (var extDtd in extDtdBytes)
            {
                if (dtdPos + 18 <= 255)
                {
                    Buffer.BlockCopy(extDtd, 0, edid, dtdPos, 18);
                    dtdPos += 18;
                }
            }

            edid[255] = ComputeChecksum(edid, 128, 127);
            return edid;
        }

        private static byte[] ResolveChromaticity(EdidBuildOptions opt, string mfgClean)
        {
            if (opt != null && opt.Chromaticity != null && opt.Chromaticity.Length == 10)
            {
                bool nonZero = false;
                for (int i = 0; i < 10; i++) if (opt.Chromaticity[i] != 0) { nonZero = true; break; }
                if (nonZero) return opt.Chromaticity;
            }
            if (mfgClean == "AUS" && opt != null &&
                string.Equals((opt.DisplayName ?? "").Trim(), "VG259QM", StringComparison.OrdinalIgnoreCase))
                return HexToBytes(ChromaAsusVg259qm);
            if (mfgClean == "BNQ")
                return HexToBytes(ChromaBenqXl);
            return HexToBytes(ChromaSrgbIps);
        }

        private static byte[] PatchDtdPhysicalSize(byte[] dtd, int hSizeMm, int vSizeMm)
        {
            byte[] copy = (byte[])dtd.Clone();
            copy[12] = (byte)(hSizeMm & 0xff);
            copy[13] = (byte)(vSizeMm & 0xff);
            copy[14] = (byte)(((hSizeMm >> 4) & 0xf0) | ((vSizeMm >> 8) & 0x0f));
            return copy;
        }

        private static byte[] ResolveDtd(int width, int height, double refreshHz, bool preferProvenOrCompact, bool ultraLowLatency240, out string source)
        {
            // Match known hardware-validated MS2133 timings first
            if (width == 1920 && height == 1080)
            {
                if (Math.Abs(refreshHz - 240.0) < 0.15)
                {
                    if (ultraLowLatency240)
                    {
                        source = "MS2133 240.00Hz 极速晚扫 (595.2MHz)";
                        return Dtd1080p240LateScan;
                    }
                    source = preferProvenOrCompact ? "MS2133 精确 240.00Hz" : "标准 239.96Hz";
                    return preferProvenOrCompact ? Dtd1080p240Exact : Dtd1080p240Stock;
                }
                if (Math.Abs(refreshHz - 144.0) < 0.15)
                {
                    source = preferProvenOrCompact ? "MS2133 校验 144Hz" : "标准 144Hz";
                    return preferProvenOrCompact ? Dtd1080p144 : Dtd1080p144Stock;
                }
                if (Math.Abs(refreshHz - 120.0) < 0.15 && preferProvenOrCompact)
                {
                    source = "MS2133 校验 120Hz";
                    return Dtd1080p120;
                }
                if (Math.Abs(refreshHz - 60.0) < 0.15 && preferProvenOrCompact)
                {
                    source = "CTA 标准 1080p60";
                    return Dtd1080p60;
                }
            }
            else if (width == 2560 && height == 1440)
            {
                if (Math.Abs(refreshHz - 144.0) < 0.15)
                {
                    if (preferProvenOrCompact)
                    {
                        source = "内置 2K144 校验";
                        return Dtd1440p144Stock;
                    }
                    source = "CVT-RB v2 紧凑";
                    return BuildCvtRbDtd(width, height, refreshHz, true);
                }
                if (Math.Abs(refreshHz - 120.0) < 0.15 && preferProvenOrCompact)
                {
                    source = "内置 2K120 校验";
                    return Dtd1440p120Stock;
                }
                if (Math.Abs(refreshHz - 60.0) < 0.15 && preferProvenOrCompact)
                {
                    source = "CVT-RB v1 标准";
                    return BuildCvtRbDtd(width, height, 60.0, false);
                }
            }
            else if (width == 3840 && height == 2160)
            {
                if (Math.Abs(refreshHz - 60.0) < 0.15 && preferProvenOrCompact)
                {
                    source = "内置 4K60 校验";
                    return Dtd2160p60Stock;
                }
            }

            // Arbitrary custom resolution & refresh rate: VESA CVT 1.2 Reduced Blanking
            if (preferProvenOrCompact)
            {
                source = "CVT-RB v2 紧凑";
                return BuildCvtRbDtd(width, height, refreshHz, true);
            }
            else
            {
                byte[] rb1 = BuildCvtRbDtd(width, height, refreshHz, false);
                if (rb1 != null)
                {
                    var p = ParseDtd(rb1, 0, "CVT-RB v1");
                    if (p.PixelClockMHz <= MaxMs2133PixelClockMHz)
                    {
                        source = "CVT-RB v1 标准";
                        return rb1;
                    }
                }
                byte[] rb2 = BuildCvtRbDtd(width, height, refreshHz, true);
                if (rb2 != null)
                {
                    var p2 = ParseDtd(rb2, 0, "CVT-RB v2");
                    if (p2.PixelClockMHz <= MaxMs2133PixelClockMHz)
                    {
                        source = "CVT-RB v2 自动降带宽";
                        return rb2;
                    }
                }
                source = "CVT-RB v1 标准";
                return rb1 ?? rb2;
            }
        }

        private static byte[] BuildCvtRbDtd(int width, int height, double refreshHz, bool rbV2)
        {
            const double minVBlankUs = 460.0;
            int hBlank = rbV2 ? 80 : 160;
            int hSync = 32;
            int hFp = rbV2 ? 8 : 48;

            int vSync;
            int vFp;
            int minVbp = 6;
            if (rbV2)
            {
                vSync = 8;
                vFp = 1;
            }
            else
            {
                vFp = 3;
                double ratio = (double)width / height;
                if (Math.Abs(ratio - 4.0 / 3.0) < 0.02) vSync = 4;
                else if (Math.Abs(ratio - 16.0 / 9.0) < 0.02) vSync = 5;
                else if (Math.Abs(ratio - 16.0 / 10.0) < 0.02) vSync = 6;
                else if (Math.Abs(ratio - 5.0 / 4.0) < 0.02) vSync = 7;
                else vSync = 5;
            }

            int hTot = width + hBlank;
            double hPeriodEst = ((1000000.0 / refreshHz) - minVBlankUs) / height;
            if (hPeriodEst <= 0) return null;

            int vbiLines = (int)Math.Floor(minVBlankUs / hPeriodEst) + 1;
            int minVbi = (rbV2 ? 1 : vFp) + vSync + minVbp;
            int vBlank = Math.Max(vbiLines, minVbi);
            if (rbV2)
            {
                vFp = Math.Max(1, vBlank - vSync - minVbp);
                if (vFp > 63) vFp = 63;
            }

            int vTot = height + vBlank;
            long pclk10 = (long)Math.Round((refreshHz * hTot * vTot) / 10000.0);
            if (pclk10 <= 0 || pclk10 > 65535) return null;
            if (width > 4095 || hBlank > 4095 || height > 4095 || vBlank > 4095) return null;
            if (hFp > 1023 || hSync > 1023 || vFp > 63 || vSync > 63) return null;

            int hMm, vMm;
            if (width == 2560 && height == 1440) { hMm = 597; vMm = 336; }
            else if (width == 3840 && height == 2160) { hMm = 600; vMm = 338; }
            else if (width == 1920 && height == 1080) { hMm = 544; vMm = 303; }
            else
            {
                vMm = 336;
                hMm = Math.Max(200, Math.Min(900, (int)Math.Round(vMm * ((double)width / height))));
            }

            byte[] d = new byte[18];
            d[0] = (byte)(pclk10 & 0xff);
            d[1] = (byte)((pclk10 >> 8) & 0xff);
            d[2] = (byte)(width & 0xff);
            d[3] = (byte)(hBlank & 0xff);
            d[4] = (byte)(((width >> 4) & 0xf0) | ((hBlank >> 8) & 0x0f));
            d[5] = (byte)(height & 0xff);
            d[6] = (byte)(vBlank & 0xff);
            d[7] = (byte)(((height >> 4) & 0xf0) | ((vBlank >> 8) & 0x0f));
            d[8] = (byte)(hFp & 0xff);
            d[9] = (byte)(hSync & 0xff);
            d[10] = (byte)(((vFp & 0x0f) << 4) | (vSync & 0x0f));
            d[11] = (byte)(((hFp >> 2) & 0xc0) | ((hSync >> 4) & 0x30) | ((vFp >> 2) & 0x0c) | ((vSync >> 4) & 0x03));
            d[12] = (byte)(hMm & 0xff);
            d[13] = (byte)(vMm & 0xff);
            d[14] = (byte)(((hMm >> 4) & 0xf0) | ((vMm >> 8) & 0x0f));
            d[15] = 0x00;
            d[16] = 0x00;
            d[17] = 0x1a;
            return d;
        }

        private static byte[] BuildRangeLimitsDescriptor(List<TimingEntry> timings)
        {
            double minHz = 48.0, maxHz = 60.0, minHFreq = 30.0, maxHFreq = 140.0, maxPclk = 148.5;
            if (timings != null && timings.Count > 0)
            {
                minHz = Math.Min(48.0, timings.Min(t => t.RefreshHz));
                maxHz = Math.Max(60.0, timings.Max(t => t.RefreshHz));
                minHFreq = Math.Min(30.0, timings.Min(t => t.HFreqKHz));
                maxHFreq = Math.Max(140.0, timings.Max(t => t.HFreqKHz));
                maxPclk = Math.Max(148.5, timings.Max(t => t.PixelClockMHz));
            }

            int minV = Math.Max(23, Math.Min(48, (int)Math.Floor(minHz)));
            int maxV = (int)Math.Round(maxHz, MidpointRounding.AwayFromZero);
            if (maxV < 60) maxV = 60;
            if (maxHz > maxV + 0.45) maxV = (int)Math.Ceiling(maxHz);
            if (maxV > 255) maxV = 255;

            int minH = Math.Max(15, Math.Min(30, (int)Math.Floor(minHFreq)));
            int maxH;
            if (maxHFreq > 255.0)
                maxH = Math.Max(280, ((int)Math.Ceiling(maxHFreq / 5.0)) * 5);
            else
                maxH = Math.Min(255, Math.Max(140, ((int)Math.Ceiling((maxHFreq + 4.0) / 5.0)) * 5));

            int maxPclk10MHz = Math.Max(60, (int)Math.Ceiling(maxPclk / 10.0));
            if (maxPclk10MHz > 255) maxPclk10MHz = 255;

            byte flags = 0x00;
            byte maxHByte;
            if (maxH > 255)
            {
                flags |= 0x08; // +255 kHz max H-rate offset (100% legal in EDID 1.4!)
                maxHByte = (byte)Math.Min(255, maxH - 255);
            }
            else
            {
                maxHByte = (byte)maxH;
            }

            // EDID 1.4 Range Limits Only (byte 10 = 0x01, bytes 11..17 = 0A 20 20 20 20 20 20)
            return new byte[]
            {
                0x00, 0x00, 0x00, 0xfd, flags,
                (byte)minV, (byte)maxV, (byte)minH, maxHByte,
                (byte)maxPclk10MHz,
                0x01,
                0x0a, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20
            };
        }

        public static EdidInfo Parse(byte[] b)
        {
            var info = new EdidInfo { RawBytes = b };
            if (b == null || b.Length != 256)
            {
                info.ValidLength = false;
                info.DisplayName = "无效 EDID";
                info.PreferredSummary = "长度不是 256 字节";
                info.ComplianceIssues.Add("EDID 长度不是 256 字节。");
                return info;
            }

            info.ValidLength = true;
            info.Sha256 = ComputeSha256(b);
            info.Block0ChecksumOk = SumMod256(b, 0, 128) == 0;
            info.Block1ChecksumOk = SumMod256(b, 128, 128) == 0;

            int mfg = (b[8] << 8) | b[9];
            info.Manufacturer = new string(new[]
            {
                (char)(((mfg >> 10) & 31) + 64),
                (char)(((mfg >> 5) & 31) + 64),
                (char)((mfg & 31) + 64)
            });
            info.ProductCode = BitConverter.ToUInt16(b, 10);
            info.SerialNumber = BitConverter.ToUInt32(b, 12);
            info.ManufactureWeek = b[16];
            info.ManufactureYear = 1990 + b[17];
            info.EdidMajor = b[18];
            info.EdidMinor = b[19];
            info.EdidVersion = string.Format("{0}.{1}", b[18], b[19]);
            info.VideoInputByte = b[20];
            info.BaseWidthCm = b[21];
            info.BaseHeightCm = b[22];
            info.FeatureSupportByte = b[24];
            info.DisplayName = "(未命名)";
            info.SerialString = "";

            if ((b[20] & 0x80) != 0 && b[18] == 1 && b[19] >= 4)
            {
                int depthCode = (b[20] >> 4) & 0x07;
                if (depthCode >= 1 && depthCode <= 6) info.ColorBitDepth = 4 + depthCode * 2;
                switch (b[20] & 0x0f)
                {
                    case 1: info.DigitalInterface = "DVI"; break;
                    case 2: info.DigitalInterface = "HDMI-a"; break;
                    case 3: info.DigitalInterface = "HDMI-b"; break;
                    case 4: info.DigitalInterface = "MDDI"; break;
                    case 5: info.DigitalInterface = "DisplayPort"; break;
                    default: info.DigitalInterface = "Digital"; break;
                }
            }
            else
            {
                info.DigitalInterface = ((b[20] & 0x80) != 0) ? "Digital" : "Analog";
            }

            // Base descriptors (54..125)
            for (int i = 0; i < 4; i++)
            {
                int off = 54 + i * 18;
                int pclk10 = BitConverter.ToUInt16(b, off);
                if (pclk10 == 0)
                {
                    byte tag = b[off + 3];
                    if (tag == 0xfc)
                    {
                        info.DisplayName = ReadDescriptorAscii(b, off + 5, 13);
                    }
                    else if (tag == 0xff)
                    {
                        info.SerialString = ReadDescriptorAscii(b, off + 5, 13);
                    }
                    else if (tag == 0xfd)
                    {
                        info.HasRangeLimits = true;
                        byte flags = b[off + 4];
                        info.RangeLimitOffsetFlags = flags;
                        info.RangeLimitTimingType = b[off + 10];
                        info.MinVHz = b[off + 5] + ((flags & 0x01) != 0 ? 255 : 0);
                        info.MaxVHz = b[off + 6] + ((flags & 0x02) != 0 ? 255 : 0);
                        info.MinHKHz = b[off + 7] + ((flags & 0x04) != 0 ? 255 : 0);
                        info.MaxHKHz = b[off + 8] + ((flags & 0x08) != 0 ? 255 : 0);
                        info.MaxPclkMHz = b[off + 9] * 10;
                    }
                }
                else
                {
                    var t = ParseDtd(b, off, i == 0 ? "首选 DTD0" : "基础 DTD" + i);
                    info.Timings.Add(t);
                    if (i == 0)
                    {
                        info.PreferredWidth = t.Width;
                        info.PreferredHeight = t.Height;
                        info.PreferredRefreshHz = t.RefreshHz;
                        info.PreferredSummary = string.Format("{0}×{1} @ {2:0.00} Hz", t.Width, t.Height, t.RefreshHz);
                        info.PreferredIs1080p240 = (t.Width == 1920 && t.Height == 1080 && t.RefreshHz >= 239.0 && t.RefreshHz <= 241.0);
                    }
                }
            }

            // CTA-861 Extension Block (128..255)
            if (b[128] == 0x02 && b[129] == 0x03)
            {
                int dtdStart = b[130];
                info.CtaHeaderFlags = b[131];
                int pos = 132;
                int end = Math.Min(255, 128 + dtdStart);
                while (pos < end)
                {
                    byte hdr = b[pos];
                    int tag = (hdr >> 5) & 7;
                    int len = hdr & 0x1f;
                    if (pos + 1 + len > end) break;

                    if (tag == 2)
                    {
                        for (int j = 0; j < len; j++)
                        {
                            int vic = b[pos + 1 + j] & 0x7f;
                            info.Vics.Add(vic);
                            if (FourKVicSet.Contains(vic)) info.FourKVics.Add(vic);
                        }
                    }
                    else if (tag == 1 && len >= 3)
                    {
                        info.HasAudio = true;
                    }
                    else if (tag == 4 && len >= 3)
                    {
                        info.HasSpeakerAllocation = true;
                    }
                    else if (tag == 3 && len >= 5)
                    {
                        byte o0 = b[pos + 1], o1 = b[pos + 2], o2 = b[pos + 3];
                        if (o0 == 0x03 && o1 == 0x0c && o2 == 0x00)
                        {
                            info.VsdbPhysAddrOffset = pos + 4;
                            if (len >= 7) info.Hdmi14MaxTmdsMHz = b[pos + 7] * 5;
                        }
                        else if (o0 == 0xd8 && o1 == 0x5d && o2 == 0xc4)
                        {
                            info.Hdmi20MaxTmdsMHz = b[pos + 5] * 5;
                            if (len >= 7) info.HfVsdbDc420Byte = b[pos + 7];
                        }
                    }
                    else if (tag == 7 && len >= 2 && b[pos + 1] == 0x00)
                    {
                        info.VcdbByte = b[pos + 2];
                    }
                    pos += 1 + len;
                }

                int extIdx = 0;
                for (int off = 128 + dtdStart; off + 18 <= 255; off += 18)
                {
                    if (b[off] == 0 && b[off + 1] == 0) break;
                    info.Timings.Add(ParseDtd(b, off, "扩展 DTD" + extIdx));
                    extIdx++;
                }
            }

            if (string.IsNullOrEmpty(info.PreferredSummary))
            {
                if (info.Timings.Count > 0)
                {
                    var t0 = info.Timings[0];
                    info.PreferredWidth = t0.Width;
                    info.PreferredHeight = t0.Height;
                    info.PreferredRefreshHz = t0.RefreshHz;
                    info.PreferredSummary = string.Format("{0}×{1} @ {2:0.00} Hz", t0.Width, t0.Height, t0.RefreshHz);
                }
                else
                {
                    info.PreferredSummary = "未解析到首选时序";
                }
            }

            info.MaxTimingPclkMHz = info.Timings.Count > 0 ? info.Timings.Max(t => t.PixelClockMHz) : 0;
            info.Has4KRisk = info.FourKVics.Count > 0 || info.Timings.Any(t => t.Is4KOrAbove);
            info.Has2K = info.Timings.Any(t => t.Width == 2560 && t.Height == 1440);
            info.IsSingleModeLocked = info.Timings.Count == 1 &&
                info.Vics.All(v => v == 1 || VicMatchesTiming(v, info.PreferredWidth, info.PreferredHeight, info.PreferredRefreshHz));
            PopulateComplianceIssues(b, info);
            return info;
        }

        private static void PopulateComplianceIssues(byte[] b, EdidInfo info)
        {
            byte[] expectedHdr = { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 };
            for (int i = 0; i < 8; i++)
            {
                if (b[i] != expectedHdr[i])
                {
                    info.ComplianceIssues.Add("Block 0 固定 8 字节头不合法。");
                    break;
                }
            }
            if (!info.Block0ChecksumOk) info.ComplianceIssues.Add("Block 0 校验和错误。");
            if (!info.Block1ChecksumOk) info.ComplianceIssues.Add("Block 1 校验和错误。");

            if ((b[8] & 0x80) != 0 || string.IsNullOrEmpty(info.Manufacturer) || info.Manufacturer.Any(c => c < 'A' || c > 'Z'))
                info.ComplianceIssues.Add("厂商 PnP ID 不合法。");

            if (info.ManufactureWeek != 0xFF && (info.ManufactureWeek < 1 || info.ManufactureWeek > 53))
                info.ComplianceIssues.Add(string.Format("生产周 ({0}) 超出 1..53 合法范围。", info.ManufactureWeek));
            if (info.ManufactureYear < 1995 || info.ManufactureYear > DateTime.Now.Year)
                info.ComplianceIssues.Add(string.Format("生产年份 ({0}) 异常。", info.ManufactureYear));

            if (string.IsNullOrWhiteSpace(info.SerialString))
                info.ComplianceIssues.Add("缺少 0xFF 序列号描述符（Windows WMI 将退回原始整数序列号）。");
            if (info.SerialNumber == 240u || info.SerialNumber == 1440u || info.SerialNumber == 1600u)
                info.ComplianceIssues.Add(string.Format("32 位序列号为占位值 {0} (0x{0:X})。", info.SerialNumber));

            if (info.BaseWidthCm == 0 || info.BaseHeightCm == 0)
            {
                info.ComplianceIssues.Add("基础显示物理尺寸 (Bytes 21..22) 为 0。");
            }
            else if (info.Timings.Count > 0)
            {
                int refW = info.Timings[0].WidthMm;
                int refH = info.Timings[0].HeightMm;
                foreach (var t in info.Timings)
                {
                    if (Math.Abs(t.WidthMm - info.BaseWidthCm * 10) > 5 || Math.Abs(t.HeightMm - info.BaseHeightCm * 10) > 5)
                    {
                        info.ComplianceIssues.Add(string.Format("物理尺寸冲突：基础 {0}×{1}cm 与 {2} ({3}×{4}mm) 不一致。",
                            info.BaseWidthCm, info.BaseHeightCm, t.Source, t.WidthMm, t.HeightMm));
                        break;
                    }
                    if (t.WidthMm != refW || t.HeightMm != refH)
                    {
                        info.ComplianceIssues.Add(string.Format("不同 DTD 物理尺寸不一致：{0}×{1}mm vs {2}×{3}mm。",
                            refW, refH, t.WidthMm, t.HeightMm));
                        break;
                    }
                }
            }

            foreach (var t in info.Timings)
            {
                if (t.HFrontPorch <= 0 || t.HSyncWidth <= 0 || t.HBackPorch <= 0 ||
                    t.VFrontPorch <= 0 || t.VSyncWidth <= 0 || t.VBackPorch <= 0)
                {
                    info.ComplianceIssues.Add(string.Format("{0} 同步/消隐参数不合法。", t.Source));
                }
                if (info.HasRangeLimits)
                {
                    if (t.RefreshHz < info.MinVHz - 0.5 || t.RefreshHz > info.MaxVHz + 0.5)
                        info.ComplianceIssues.Add(string.Format("{0} 刷新率 ({1:0.00}Hz) 超出 0xFD 范围 ({2}-{3}Hz)。", t.Source, t.RefreshHz, info.MinVHz, info.MaxVHz));
                    if (t.HFreqKHz < info.MinHKHz - 0.5 || t.HFreqKHz > info.MaxHKHz + 0.5)
                        info.ComplianceIssues.Add(string.Format("{0} 行频 ({1:0.00}kHz) 超出 0xFD 范围 ({2}-{3}kHz)。", t.Source, t.HFreqKHz, info.MinHKHz, info.MaxHKHz));
                    if (t.PixelClockMHz > info.MaxPclkMHz + 0.5)
                        info.ComplianceIssues.Add(string.Format("{0} 像素时钟 ({1:0.00}MHz) 超出 0xFD 上限 ({2}MHz)。", t.Source, t.PixelClockMHz, info.MaxPclkMHz));
                }
            }

            if (info.HasRangeLimits)
            {
                if (info.EdidMajor == 1 && info.EdidMinor == 3)
                {
                    if (info.RangeLimitOffsetFlags != 0x00)
                        info.ComplianceIssues.Add(string.Format("EDID 1.3 不允许 0xFD 偏移标志 0x{0:X2}（需升级为 EDID 1.4）。", info.RangeLimitOffsetFlags));
                    if (info.RangeLimitTimingType == 0x01)
                        info.ComplianceIssues.Add("EDID 1.3 不允许 0xFD Range Limits Only (0x01)。");
                }
                else if (info.EdidMajor == 1 && info.EdidMinor >= 4)
                {
                    bool continuous = (info.FeatureSupportByte & 0x01) != 0;
                    if (!continuous && info.RangeLimitTimingType != 0x01)
                        info.ComplianceIssues.Add("EDID 1.4 非连续频率显示器的 0xFD 字节 10 必须为 0x01 (Range Limits Only)。");
                    if ((info.RangeLimitOffsetFlags & 0x08) != 0 && info.MaxHKHz <= 255)
                        info.ComplianceIssues.Add("0xFD 不应在最大行频 ≤255kHz 时设置 +255kHz 偏移位。");
                }
            }

            if (info.EdidMajor == 1 && info.EdidMinor >= 4 && b[128] == 0x02 && b[129] == 0x03)
            {
                bool ctaY444 = (info.CtaHeaderFlags & 0x20) != 0;
                bool ctaY422 = (info.CtaHeaderFlags & 0x10) != 0;
                int baseColorBits = (info.FeatureSupportByte >> 3) & 0x03;
                if (ctaY444 && (baseColorBits & 0x01) == 0)
                    info.ComplianceIssues.Add("CTA-861 声明了 YCbCr 4:4:4，但 EDID 1.4 基础块未声明。");
                if (ctaY422 && (baseColorBits & 0x02) == 0)
                    info.ComplianceIssues.Add("CTA-861 声明了 YCbCr 4:2:2，但 EDID 1.4 基础块未声明。");
            }

            if (b[128] == 0x02 && b[129] == 0x03)
            {
                bool ctaBasicAudio = (info.CtaHeaderFlags & 0x40) != 0;
                if (ctaBasicAudio != info.HasAudio)
                    info.ComplianceIssues.Add("CTA-861 头音频位与 Audio Data Block 不一致。");
                if (info.HasAudio && !info.HasSpeakerAllocation)
                    info.ComplianceIssues.Add("声明了 LPCM 音频但缺少 Speaker Allocation Data Block。");

                if (info.VcdbByte >= 0)
                {
                    int sPt = (info.VcdbByte >> 4) & 0x03;
                    int sIt = (info.VcdbByte >> 2) & 0x03;
                    int sCe = info.VcdbByte & 0x03;
                    bool ctaUnderscan = (info.CtaHeaderFlags & 0x80) != 0;
                    if (sIt == 2 && !ctaUnderscan)
                        info.ComplianceIssues.Add("VCDB 声明 IT 总是欠扫描，但 CTA 头未置 Underscan 位。");
                    if (sPt != 0 && sPt == sIt && sPt == sCe)
                        info.ComplianceIssues.Add("VCDB 中 S_PT 与 S_IT/S_CE 相同，按 CTA-861 规范 S_PT 应设为 0。");
                }

                if (info.HfVsdbDc420Byte > 0 && info.FourKVics.Count == 0)
                    info.ComplianceIssues.Add("HF-VSDB 声明了 YCbCr 4:2:0 深色位，但未声明任何 4:2:0 视频模式。");
            }
        }

        private static bool VicMatchesTiming(int vic, int w, int h, double hz)
        {
            switch (vic)
            {
                case 4:  return w == 1280 && h == 720 && Math.Abs(hz - 60.0) < 1.0;
                case 16: return w == 1920 && h == 1080 && Math.Abs(hz - 60.0) < 1.0;
                case 63: return w == 1920 && h == 1080 && Math.Abs(hz - 120.0) < 1.0;
                case 97: return w == 3840 && h == 2160 && Math.Abs(hz - 60.0) < 1.0;
                default: return false;
            }
        }

        public static string ValidateForMs2133(byte[] edid)
        {
            return ValidateForMs2133(edid, false);
        }

        public static string ValidateForMs2133(byte[] edid, bool requireStrictCompliance)
        {
            if (edid == null || edid.Length != 256) return "EDID 文件大小必须严格为 256 字节。";
            var info = Parse(edid);
            if (!info.Block0ChecksumOk || !info.Block1ChecksumOk) return "EDID Block 0 或 Block 1 校验和不合法。";
            if (info.VsdbPhysAddrOffset == 0) return "缺少 CTA-861 HDMI 1.4 VSDB (00-0C-03)，芯片无法解析。";
            if (info.MaxTimingPclkMHz > MaxMs2133PixelClockMHz + 0.5)
                return string.Format("包含超出 HDMI 2.0 带宽上限的时序 ({0:0.00} MHz > 600 MHz)。", info.MaxTimingPclkMHz);
            if (info.MaxTimingPclkMHz > 340.0)
            {
                int needed = Math.Min(600, (int)Math.Ceiling(info.MaxTimingPclkMHz));
                if (info.Hdmi20MaxTmdsMHz < needed)
                    return string.Format("HDMI 2.0 HF-VSDB 带宽过低 ({0} MHz)，当前高刷/高分时序需要至少 {1} MHz（推荐 600 MHz）。", info.Hdmi20MaxTmdsMHz, needed);
            }
            if (requireStrictCompliance && info.ComplianceIssues.Count > 0)
                return "EDID 规范合规检查未通过：" + info.ComplianceIssues[0];
            return null;
        }

        /// <summary>
        /// Imports an external EDID .bin/.edid/.dat (128B, 256B, 384B, or 512B from CRU / MonInfo / capture cards).
        /// Valid 256B HDMI-compatible EDIDs are used verbatim; 128B/384B/512B or DP-only/>600MHz dumps have their
        /// authentic Manufacturer, DisplayName, ProductCode, Serial, ManufactureDate, PhysicalSize and Chromaticity
        /// extracted so they can be wrapped into a fully compliant 256B EDID 1.4 HDMI 2.0 timing automatically.
        /// </summary>
        public static ExternalEdidImportResult ImportExternalEdid(byte[] raw)
        {
            var r = new ExternalEdidImportResult();
            if (raw == null || raw.Length < 128 || raw.Length > 512 || (raw.Length % 128) != 0)
            {
                r.Error = "EDID 文件大小须为标准 128 / 256 / 384 / 512 字节（如 CRU 导出的 .bin）。";
                return r;
            }
            byte[] magic = HexToBytes("00ffffffffffff00");
            for (int i = 0; i < 8; i++)
            {
                if (raw[i] != magic[i])
                {
                    r.Error = "不是有效的 EDID 文件（缺少标准 00 FF..FF 00 文件头）。";
                    return r;
                }
            }
            if (SumMod256(raw, 0, 128) != 0)
            {
                r.Error = "EDID 基础块校验和不合法，请确认文件完整未损坏。";
                return r;
            }

            int mfgBits = (raw[8] << 8) | raw[9];
            char c0 = (char)(((mfgBits >> 10) & 31) + 64);
            char c1 = (char)(((mfgBits >> 5) & 31) + 64);
            char c2 = (char)((mfgBits & 31) + 64);
            string mfg = (c0 >= 'A' && c0 <= 'Z' && c1 >= 'A' && c1 <= 'Z' && c2 >= 'A' && c2 <= 'Z')
                ? new string(new[] { c0, c1, c2 })
                : "ACP";

            ushort prodId = BitConverter.ToUInt16(raw, 10);
            uint serial = BitConverter.ToUInt32(raw, 12);
            int mfrWeek = raw[16];
            int mfrYear = 1990 + raw[17];
            if (mfrWeek < 1 || mfrWeek > 53) mfrWeek = 51;
            if (mfrYear < 1995 || mfrYear > DateTime.Now.Year) mfrYear = 2021;

            int baseWcm = raw[21];
            int baseHcm = raw[22];
            int physWmm = baseWcm * 10;
            int physHmm = baseHcm * 10;

            byte[] chroma = new byte[10];
            Buffer.BlockCopy(raw, 25, chroma, 0, 10);

            string dispName = null;
            string serialStr = null;
            string prefSummary = null;

            for (int i = 0; i < 4; i++)
            {
                int off = 54 + i * 18;
                int pclk10 = BitConverter.ToUInt16(raw, off);
                if (pclk10 == 0)
                {
                    byte tag = raw[off + 3];
                    if (tag == 0xfc)
                        dispName = ReadDescriptorAscii(raw, off + 5, 13);
                    else if (tag == 0xff)
                        serialStr = ReadDescriptorAscii(raw, off + 5, 13);
                }
                else if (prefSummary == null)
                {
                    var dtd = ParseDtd(raw, off, "首选 DTD0");
                    prefSummary = string.Format("{0}×{1} @ {2:0.00} Hz", dtd.Width, dtd.Height, dtd.RefreshHz);
                    if (dtd.WidthMm >= 100 && dtd.HeightMm >= 100)
                    {
                        physWmm = dtd.WidthMm;
                        physHmm = dtd.HeightMm;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(dispName))
                dispName = string.Format("{0}-{1:X4}", mfg, prodId);
            if (dispName.Length > 12)
                dispName = dispName.Substring(0, 12).Trim();

            if (string.IsNullOrWhiteSpace(serialStr))
                serialStr = GenerateCompliantSerial(mfg, mfrYear, mfrWeek, new Random());

            r.Success = true;
            r.Manufacturer = mfg;
            r.DisplayName = dispName;
            r.ProductCode = prodId;
            r.SerialNumber = IsValidNumericSerial(serial) ? serial : DeriveNumericSerial(mfg, serialStr);
            r.SerialString = serialStr;
            r.ManufactureWeek = mfrWeek;
            r.ManufactureYear = mfrYear;
            r.PhysicalWidthMm = physWmm;
            r.PhysicalHeightMm = physHmm;
            r.Chromaticity = chroma;
            r.PreferredSummary = prefSummary ?? "未知分辨率";

            if (raw.Length == 256)
            {
                byte[] normalized = (byte[])raw.Clone();
                // Truncated 256B dumps from 384B/512B monitors (e.g. DisplayID Block 2 omitted) still advertise
                // Extension Count > 1 at byte 0x7E; clamp to 1 and refresh Block 0 checksum for 256B MS2133 SRAM!
                if (normalized[126] != 1)
                {
                    normalized[126] = 1;
                    normalized[127] = ComputeChecksum(normalized, 0, 127);
                }
                string valErr = ValidateForMs2133(normalized, false);
                if (valErr == null)
                {
                    r.UseRawBytesDirectly = true;
                    r.Raw256Bytes = normalized;
                }
                else
                {
                    r.UseRawBytesDirectly = false;
                    r.AdaptReason = valErr;
                }
            }
            else
            {
                r.UseRawBytesDirectly = false;
                r.AdaptReason = string.Format("该文件为 {0} 字节格式（如 DP/DisplayID 导出）", raw.Length);
            }

            return r;
        }

        public static string FormatVicDescription(int vic)
        {
            switch (vic)
            {
                case 1:  return "1 (640×480p60)";
                case 4:  return "4 (720p60)";
                case 16: return "16 (1080p60)";
                case 31: return "31 (1080p50)";
                case 63: return "63 (1080p120)";
                case 93: return "93 [4K24]";
                case 94: return "94 [4K25]";
                case 95: return "95 [4K30]";
                case 96: return "96 [4K50]";
                case 97: return "97 [4K60]";
                default: return vic.ToString();
            }
        }

        private static TimingEntry ParseDtd(byte[] b, int off, string source)
        {
            int pclkKHz = BitConverter.ToUInt16(b, off) * 10;
            int hA = b[off + 2] | ((b[off + 4] & 0xf0) << 4);
            int hB = b[off + 3] | ((b[off + 4] & 0x0f) << 8);
            int vA = b[off + 5] | ((b[off + 7] & 0xf0) << 4);
            int vB = b[off + 6] | ((b[off + 7] & 0x0f) << 8);
            int hfp = b[off + 8] | (((b[off + 11] >> 6) & 0x03) << 8);
            int hsw = b[off + 9] | (((b[off + 11] >> 4) & 0x03) << 8);
            int vfp = ((b[off + 10] >> 4) & 0x0f) | (((b[off + 11] >> 2) & 0x03) << 4);
            int vsw = (b[off + 10] & 0x0f) | ((b[off + 11] & 0x03) << 4);
            int wMm = b[off + 12] | ((b[off + 14] & 0xf0) << 4);
            int hMm = b[off + 13] | ((b[off + 14] & 0x0f) << 8);
            int hTot = hA + hB;
            int vTot = vA + vB;
            double hz = (hTot > 0 && vTot > 0) ? (pclkKHz * 1000.0) / ((double)hTot * vTot) : 0;
            double hkhz = hTot > 0 ? (double)pclkKHz / hTot : 0;
            return new TimingEntry
            {
                Source = source,
                Width = hA,
                Height = vA,
                HBlank = hB,
                VBlank = vB,
                HFrontPorch = hfp,
                HSyncWidth = hsw,
                HBackPorch = hB - hfp - hsw,
                VFrontPorch = vfp,
                VSyncWidth = vsw,
                VBackPorch = vB - vfp - vsw,
                WidthMm = wMm,
                HeightMm = hMm,
                BorderH = b[off + 15],
                BorderV = b[off + 16],
                Flags = b[off + 17],
                RefreshHz = hz,
                PixelClockMHz = pclkKHz / 1000.0,
                HFreqKHz = hkhz
            };
        }

        private static string NormalizeManufacturer(string raw)
        {
            string s = (raw ?? "").Trim().ToUpperInvariant();
            var sb = new StringBuilder(3);
            foreach (char ch in s)
            {
                if (ch >= 'A' && ch <= 'Z')
                {
                    sb.Append(ch);
                    if (sb.Length == 3) break;
                }
            }
            return sb.Length == 3 ? sb.ToString() : "ACP";
        }

        public static ushort EncodeManufacturer(string raw)
        {
            string c = NormalizeManufacturer(raw);
            return (ushort)(((c[0] - 64) << 10) | ((c[1] - 64) << 5) | (c[2] - 64));
        }

        private static string SanitizeDisplayName(string raw, int targetHeight)
        {
            string fallback = string.Format("MS2133 {0}P", targetHeight);
            if (string.IsNullOrWhiteSpace(raw)) raw = fallback;
            var sb = new StringBuilder();
            foreach (char c in raw.Trim())
            {
                if (c >= 0x20 && c <= 0x7e) sb.Append(c);
                if (sb.Length >= 12) break;
            }
            if (sb.Length == 0) sb.Append(fallback);
            return sb.ToString();
        }

        private static string SanitizeSerialString(string raw, string mfg, int year, int week)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (char c in raw.Trim())
                {
                    if (c >= 0x20 && c <= 0x7e) sb.Append(c);
                    if (sb.Length >= 12) break;
                }
            }
            if (sb.Length == 0)
            {
                if (mfg == "AUS") return "DEMO21330001";
                if (mfg == "BNQ") return "DEMO21330002";
                if (mfg == "DEL") return "DEMO21330003";
                return string.Format("ACP213{0:D2}{1:D2}12", year % 100, week);
            }
            return sb.ToString();
        }

        private static void WriteAsciiDescriptor(byte[] edid, int off, byte tag, string text)
        {
            edid[off] = 0; edid[off + 1] = 0; edid[off + 2] = 0; edid[off + 3] = tag; edid[off + 4] = 0;
            byte[] ascii = Encoding.ASCII.GetBytes(text);
            int len = Math.Min(13, ascii.Length);
            Buffer.BlockCopy(ascii, 0, edid, off + 5, len);
            if (len < 13)
            {
                edid[off + 5 + len] = 0x0a;
                for (int i = len + 1; i < 13; i++) edid[off + 5 + i] = 0x20;
            }
        }

        private static string ReadDescriptorAscii(byte[] b, int off, int len)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < len; i++)
            {
                byte ch = b[off + i];
                if (ch == 0x0a || ch == 0x00) break;
                if (ch >= 0x20 && ch <= 0x7e) sb.Append((char)ch);
            }
            return sb.ToString().Trim();
        }

        private static byte ComputeChecksum(byte[] b, int off, int len)
        {
            int sum = 0;
            for (int i = 0; i < len; i++) sum = (sum + b[off + i]) & 0xff;
            return (byte)((256 - sum) & 0xff);
        }

        private static int SumMod256(byte[] b, int off, int len)
        {
            int sum = 0;
            for (int i = 0; i < len; i++) sum = (sum + b[off + i]) & 0xff;
            return sum;
        }

        public static string FormatHexDump(byte[] b)
        {
            if (b == null || b.Length == 0) return "(空)";
            var sb = new StringBuilder();
            for (int blk = 0; blk * 128 < b.Length; blk++)
            {
                int baseOff = blk * 128;
                int len = Math.Min(128, b.Length - baseOff);
                bool ok = (len == 128) && (SumMod256(b, baseOff, 128) == 0);
                sb.AppendLine(string.Format("=== Block {0} (0x{1:X2}..0x{2:X2})  Checksum=0x{3:X2} [{4}] ===",
                    blk, baseOff, baseOff + len - 1, b[baseOff + len - 1], ok ? "OK" : "FAIL"));
                for (int row = 0; row < len; row += 16)
                {
                    sb.AppendFormat("{0:X2}: ", baseOff + row);
                    for (int col = 0; col < 16 && row + col < len; col++)
                    {
                        sb.AppendFormat("{0:X2}", b[baseOff + row + col]);
                        sb.Append(col == 7 ? "  " : " ");
                    }
                    sb.AppendLine();
                }
                if (blk == 0 && b.Length > 128) sb.AppendLine();
            }
            return sb.ToString();
        }

        public static string FormatPreviewSummary(EdidBuildOptions opt)
        {
            try
            {
                var calc = CalculateTiming(opt.TargetWidth, opt.TargetHeight, opt.TargetRefreshHz, opt.PreferProvenOrCompactTiming, opt.UltraLowLatency240Timing);
                if (!calc.Valid) return "时序超限：" + calc.Error;

                byte[] raw = BuildEdid(opt);
                string err = ValidateForMs2133(raw, true);
                var info = Parse(raw);
                if (err != null) return "校验警告：" + err;

                var modes = new List<string>();
                foreach (var t in info.Timings)
                    modes.Add(string.Format("{0}×{1}@{2:0}Hz", t.Width, t.Height, Math.Round(t.RefreshHz)));

                string lockTag = info.IsSingleModeLocked ? " · 单档锁死" : "";
                string riskTag = info.Has4KRisk ? " · 4K 模式" : " · 无 4K";
                return string.Format("即将写入：{0} ({1} 0x{2:X4} · SN:{3} · {4}W{5:D2}) · {6}×{7}cm · [{8}] ({9:0.0}MHz{10}) · v{11} 合规{12} ✓",
                    info.DisplayName, info.Manufacturer, info.ProductCode, info.SerialString,
                    info.ManufactureYear, info.ManufactureWeek, info.BaseWidthCm, info.BaseHeightCm,
                    string.Join("/", modes.Distinct()),
                    calc.PixelClockMHz, lockTag, info.EdidVersion, riskTag);
            }
            catch (Exception ex)
            {
                return "配置无效：" + ex.Message;
            }
        }

        public static string ComputeSha256(byte[] b)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
            }
        }

        public static byte[] HexToBytes(string hex)
        {
            byte[] res = new byte[hex.Length / 2];
            for (int i = 0; i < res.Length; i++)
                res[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return res;
        }
    }
}
