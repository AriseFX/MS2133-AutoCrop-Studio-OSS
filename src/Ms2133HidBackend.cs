using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MS2133Studio
{
    public sealed class Ms2133HidDeviceInfo
    {
        public string DevicePath { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public string ProductString { get; set; }
        public string ManufacturerString { get; set; }
        public int FeatureReportByteLength { get; set; }

        public bool IsU3RomMode { get { return ProductId == 0x0001; } }

        public override string ToString()
        {
            string tag = IsU3RomMode ? "U3 Rescue" : (FeatureReportByteLength == 265 ? "ROI HID" : "Stock HID");
            string name = string.IsNullOrEmpty(ProductString) ? "MS2133 HID" : ProductString;
            return string.Format("{0}  (VID:{1:X4} PID:{2:X4} · Feat={3}B · {4})",
                name, VendorId, ProductId, FeatureReportByteLength, tag);
        }
    }

    public sealed class Ms2133ProbeResult
    {
        public bool Success { get; set; }
        public string Mode { get; set; } // "stock", "u3-rom", "roi", "error"
        public string Summary { get; set; }
        public int FeatureReportByteLength { get; set; }
        public bool IncludesReportId { get; set; }
        public bool StreamingActive { get; set; }
        public byte RegF01F { get; set; }
        public byte SfrA0 { get; set; }
        public byte RegF58A { get; set; }
        public byte RegFE8A { get; set; }
        public byte RegFC8E { get; set; }
        public byte RegFC8F { get; set; }
        public bool SharpeningDisabled { get { return (RegFC8E & 0x11) == 0; } }
        public byte[] JedecId { get; set; }
        public int FlashCapacityBytes { get; set; }
        public string JedecText
        {
            get
            {
                if (JedecId == null || JedecId.Length < 3) return "未读取（请停止预览后点击体检）";
                return string.Format("{0:X2} {1:X2} {2:X2}  ({3} KiB)",
                    JedecId[0], JedecId[1], JedecId[2], FlashCapacityBytes / 1024);
            }
        }
        public Ms2133VideoState VideoState { get; set; }
    }

    public sealed class Ms2133VideoState
    {
        public bool StreamingActive { get; set; }
        public int HdmiInW { get; set; }
        public int HdmiInH { get; set; }
        public double HdmiRefreshHz { get; set; }
        public double HdmiPclkMhz { get; set; }
        public bool HalfWidthMode { get; set; }
        public int UvcOutW { get; set; }
        public int UvcOutH { get; set; }
        public bool MjpegClocksUnlocked { get; set; }
        public bool DmaRwEnabled { get; set; }
        public int DmaCh0FetchW { get; set; }
        public int DmaCh0StrideW { get; set; }
        public int DmaCh0XStart { get; set; }
        public int DmaCh0YStart { get; set; }
        public int DmaCh1YStart { get; set; }
        public int DmaCh1XStart { get; set; }
        public byte DmaEnableF5BF { get; set; }
        public int ActiveInW { get; set; }
        public int ActiveInH { get; set; }
        public int ActivePostW { get; set; }
        public int ActivePostH { get; set; }
        public int ScalerSrcW { get; set; }
        public int ScalerSrcH { get; set; }
        public int ScalerDstW { get; set; }
        public int ScalerDstH { get; set; }
        public bool HScalerBypass { get; set; }
        public bool VScalerBypass { get; set; }
        public int OutHTotal { get; set; }
        public int OutVTotal { get; set; }
        public int FineCropHStart { get; set; }
        public int FineCropHEnd { get; set; }
        public byte SharpeningFC8E { get; set; }
        public byte SharpeningFC8F { get; set; }
        public bool SharpeningDisabled { get { return (SharpeningFC8E & 0x11) == 0; } }
        public bool HasHdmiSignal { get { return HdmiInW >= 320 && HdmiInH >= 240 && HdmiRefreshHz >= 20.0; } }
    }

    public sealed class RegisterSnapshot
    {
        public string Label { get; set; }
        public string Timestamp { get; set; }
        public Dictionary<ushort, byte> Registers { get; set; }
        public Ms2133VideoState Decoded { get; set; }

        public RegisterSnapshot()
        {
            Registers = new Dictionary<ushort, byte>();
        }
    }

    public sealed class RegisterDiffEntry
    {
        public ushort Address { get; set; }
        public byte ValueA { get; set; }
        public byte ValueB { get; set; }
        public string Note { get; set; }
    }

    public sealed class RoiWriteStep
    {
        public ushort Address { get; set; }
        public byte Value { get; set; }
        public string Note { get; set; }
    }

    public sealed class Ms2133HidBackend
    {
        public const ushort VendorIdMs2133 = 0x345F;
        public const ushort PidNormal = 0x2133;
        public const ushort PidU3Rom = 0x0001;
        private const byte ReportIdCmd = 0x01;
        private const byte ReportIdBulk = 0x03;
        private const int WriteEndOffset = 0x19000;

        // Register blocks for snapshot & diff
        public static readonly ushort[][] SnapshotRanges = new ushort[][]
        {
            new ushort[] { 0xF580, 0x0041 }, // 0xF580..0xF5C0 DMA Ch0 (Luma)
            new ushort[] { 0xF600, 0x0064 }, // 0xF600..0xF663 Video pipe / scaler / timing / shadow commit
            new ushort[] { 0xFC80, 0x0015 }, // 0xFC80..0xFC94 Proc-Amp / sharpening
            new ushort[] { 0xFE00, 0x00C0 }  // 0xFE00..0xFEBF MJPEG/UVC (0xFE00..27) + Stock path (0xFE30..67) + DMA Ch1 (0xFE80..BF)
        };

        private static readonly Dictionary<ushort, string> RegisterNotes = new Dictionary<ushort, string>
        {
            { 0xF581, "DMA Ch0 Mode (0x2A normal / 0x22 mode2)" },
            { 0xF58A, "DMA Ch0 Status (bit2=视频流开启)" },
            { 0xF597, "DMA Ch0 写行宽>>2 [LO] (sdramW>>2)" },
            { 0xF598, "DMA Ch0 写行宽>>2 [HI]" },
            { 0xF599, "DMA Ch0 读裁切宽>>2 [LO] (cropInW>>2)" },
            { 0xF59A, "DMA Ch0 读裁切宽>>2 [HI]" },
            { 0xF59C, "DMA Ch0 ROI Y_start [LO]" },
            { 0xF59D, "DMA Ch0 ROI Y_start [HI]" },
            { 0xF59E, "DMA Ch0 ROI X_start>>2 [LO]" },
            { 0xF59F, "DMA Ch0 ROI X_start>>2 [HI]" },
            { 0xF5BF, "DMA 帧存通道使能 (0x07=开)" },
            { 0xF600, "影子寄存器提交触发 (bit0=Commit)" },
            { 0xF610, "输入有效宽 [LO]" },
            { 0xF611, "输入有效宽 [HI]" },
            { 0xF612, "输入有效高 [LO]" },
            { 0xF613, "输入有效高 [HI]" },
            { 0xF614, "通道有效宽 [LO]" },
            { 0xF615, "通道有效宽 [HI]" },
            { 0xF616, "通道有效高 [LO]" },
            { 0xF617, "通道有效高 [HI]" },
            { 0xF61D, "Pre-Scaler 输出宽 [LO]" },
            { 0xF61E, "Pre-Scaler 输出宽 [HI]" },
            { 0xF620, "Scaler 系数重载触发 (bit0=Reload)" },
            { 0xF622, "Scaler 源宽 [LO]" },
            { 0xF623, "Scaler 源宽 [HI]" },
            { 0xF624, "Scaler 目标宽 [LO]" },
            { 0xF625, "Scaler 目标宽 [HI]" },
            { 0xF626, "Scaler 源高 [LO]" },
            { 0xF627, "Scaler 源高 [HI]" },
            { 0xF628, "Scaler 目标高 [LO]" },
            { 0xF629, "Scaler 目标高 [HI]" },
            { 0xF632, "H-Scaler 控制 (bit1=1:1旁路, bit7=Master)" },
            { 0xF633, "V-Scaler 控制 (bit1=1:1旁路, bit7=Master)" },
            { 0xF635, "H-Scaler 放大模式 (bit0=1 启用2x还原)" },
            { 0xF638, "输出 HTotal [LO]" },
            { 0xF639, "输出 HTotal [HI]" },
            { 0xF63A, "输出 VTotal [LO]" },
            { 0xF63B, "输出 VTotal [HI]" },
            { 0xF648, "亚四像素精裁 H-Start (0x60+X%4) [LO]" },
            { 0xF649, "亚四像素精裁 H-Start [HI]" },
            { 0xF64A, "亚四像素精裁 H-End [LO]" },
            { 0xF64B, "亚四像素精裁 H-End [HI]" },
            { 0xF65E, "影子提交预清零 (0x00)" },
            { 0xFC8E, "锐化控制 (ANL #0xEE 去除白边)" },
            { 0xFC8F, "锐化辅助位 (ANL #0xFE)" },
            { 0xFE20, "UVC/MJPEG 输出使能 (bit0=Enable)" },
            { 0xFE8A, "DMA Ch1 Status (bit2=视频流开启)" },
            { 0xFE97, "DMA Ch1 写行宽>>2 [LO] (sdramW>>2)" },
            { 0xFE98, "DMA Ch1 写行宽>>2 [HI]" },
            { 0xFE99, "DMA Ch1 读裁切宽>>2 [LO] (cropInW>>2)" },
            { 0xFE9A, "DMA Ch1 读裁切宽>>2 [HI]" },
            { 0xFE9C, "DMA Ch1 色度 Y_start>>1 [LO]" },
            { 0xFE9D, "DMA Ch1 色度 Y_start>>1 [HI]" },
            { 0xFE9E, "DMA Ch1 ROI X_start>>2 [LO]" },
            { 0xFE9F, "DMA Ch1 ROI X_start>>2 [HI]" }
        };

        public static string GetRegisterNote(ushort addr)
        {
            string note;
            return RegisterNotes.TryGetValue(addr, out note) ? note : "";
        }

        // =========================================================================
        // Win32 Native HID Enumeration (Zero NuGet dependencies)
        // =========================================================================
        public static List<Ms2133HidDeviceInfo> EnumerateDevices()
        {
            var list = new List<Ms2133HidDeviceInfo>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == INVALID_HANDLE_VALUE) return list;

            try
            {
                var iface = new SP_DEVICE_INTERFACE_DATA();
                iface.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                uint idx = 0;

                while (SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx, ref iface))
                {
                    idx++;
                    uint reqSize = 0;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref iface, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                    if (reqSize == 0) continue;

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref iface, detailBuf, reqSize, out reqSize, IntPtr.Zero))
                            continue;

                        string path = Marshal.PtrToStringUni(new IntPtr(detailBuf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        IntPtr h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                        if (h == INVALID_HANDLE_VALUE) continue;
                        try
                        {
                            var attrs = new HIDD_ATTRIBUTES();
                            attrs.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                            if (!HidD_GetAttributes(h, ref attrs)) continue;
                            if (attrs.VendorID != VendorIdMs2133) continue;
                            if (attrs.ProductID != PidNormal && attrs.ProductID != PidU3Rom) continue;

                            int featLen = 0;
                            IntPtr ppd;
                            if (HidD_GetPreparsedData(h, out ppd))
                            {
                                try
                                {
                                    HIDP_CAPS caps;
                                    if (HidP_GetCaps(ppd, out caps) == HIDP_STATUS_SUCCESS)
                                        featLen = caps.FeatureReportByteLength;
                                }
                                finally { HidD_FreePreparsedData(ppd); }
                            }
                            if (featLen < 9) continue;

                            list.Add(new Ms2133HidDeviceInfo
                            {
                                DevicePath = path,
                                VendorId = attrs.VendorID,
                                ProductId = attrs.ProductID,
                                ProductString = ReadHidString(h, true),
                                ManufacturerString = ReadHidString(h, false),
                                FeatureReportByteLength = featLen
                            });
                        }
                        finally { CloseHandle(h); }
                    }
                    finally { Marshal.FreeHGlobal(detailBuf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devInfo); }

            return list;
        }

        private static string ReadHidString(IntPtr handle, bool product)
        {
            var sb = new StringBuilder(256);
            bool ok = product
                ? HidD_GetProductString(handle, sb, (uint)(sb.Capacity * 2))
                : HidD_GetManufacturerString(handle, sb, (uint)(sb.Capacity * 2));
            return ok ? sb.ToString().Trim() : "";
        }

        // =========================================================================
        // Active HID Session
        // =========================================================================
        private sealed class HidSession : IDisposable
        {
            private const string HidMutexName = @"Local\MS2133_HID_Lock";
            public readonly IntPtr Handle;
            public readonly Ms2133HidDeviceInfo Info;
            public bool IncludesReportId;
            private readonly byte[] _txBuf;
            private readonly byte[] _rxBuf;
            private Mutex _ipcLock;
            private bool _lockHeld;
            private bool _disposed;

            public HidSession(Ms2133HidDeviceInfo info)
            {
                Info = info;
                int len = Math.Max(9, info.FeatureReportByteLength);
                _txBuf = new byte[len];
                _rxBuf = new byte[len];

                // Serialize all MS2133 HID/SPI transactions across threads and processes
                // (8051 shares a single EP0 Feature buffer XDATA 0x12C8).
                _ipcLock = new Mutex(false, HidMutexName);
                try
                {
                    try
                    {
                        _lockHeld = _ipcLock.WaitOne(15000);
                    }
                    catch (AbandonedMutexException)
                    {
                        _lockHeld = true;
                    }
                    if (!_lockHeld)
                        throw new IOException("采集卡 HID 通信通道正被另一程序占用（等待超时），请稍后重试。");

                    IntPtr h = CreateFile(info.DevicePath, GENERIC_READ | GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (h == INVALID_HANDLE_VALUE)
                    {
                        h = CreateFile(info.DevicePath, 0,
                            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    }
                    if (h == INVALID_HANDLE_VALUE)
                        throw new IOException(string.Format("打开 MS2133 HID 接口失败 (Win32 err={0})。", Marshal.GetLastWin32Error()));
                    Handle = h;
                    IncludesReportId = true;
                }
                catch
                {
                    ReleaseLock();
                    throw;
                }
            }

            private void ReleaseLock()
            {
                if (_lockHeld && _ipcLock != null)
                {
                    try { _ipcLock.ReleaseMutex(); } catch { }
                    _lockHeld = false;
                }
                if (_ipcLock != null)
                {
                    try { _ipcLock.Dispose(); } catch { }
                    _ipcLock = null;
                }
            }

            public void SendFeature(byte reportId, byte[] payload)
            {
                Array.Clear(_txBuf, 0, _txBuf.Length);
                _txBuf[0] = reportId;
                int copy = Math.Min(payload.Length, _txBuf.Length - 1);
                Buffer.BlockCopy(payload, 0, _txBuf, 1, copy);
                if (!HidD_SetFeature(Handle, _txBuf, (uint)_txBuf.Length))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException(string.Format("HidD_SetFeature(ID={0}, len={1}) 失败，Win32 错误码={2}。",
                        reportId, _txBuf.Length, err));
                }
            }

            public byte[] GetFeature(byte reportId)
            {
                Array.Clear(_rxBuf, 0, _rxBuf.Length);
                _rxBuf[0] = reportId;
                if (!HidD_GetFeature(Handle, _rxBuf, (uint)_rxBuf.Length))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException(string.Format("HidD_GetFeature(ID={0}, len={1}) 失败，Win32 错误码={2}。",
                        reportId, _rxBuf.Length, err));
                }
                var copy = new byte[_rxBuf.Length];
                Buffer.BlockCopy(_rxBuf, 0, copy, 0, _rxBuf.Length);
                return copy;
            }

            public byte[] StripReply(byte[] raw, byte expectedOpcode, int minLen)
            {
                int off = -1;
                if (raw.Length >= 1 && raw[0] == expectedOpcode)
                {
                    off = 0;
                    IncludesReportId = false;
                }
                else if (raw.Length >= 2 && raw[0] == ReportIdCmd && raw[1] == expectedOpcode)
                {
                    off = 1;
                    IncludesReportId = true;
                }
                if (off < 0)
                    throw new IOException(string.Format("HID 响应命令字不匹配：预期 0x{0:X2}，收到 {1}。",
                        expectedOpcode, BytesHex(raw, 0, Math.Min(8, raw.Length))));
                if (raw.Length - off < minLen)
                    throw new IOException(string.Format("HID 响应长度不足 ({0} < {1})。", raw.Length - off, minLen));

                var res = new byte[raw.Length - off];
                Buffer.BlockCopy(raw, off, res, 0, res.Length);
                return res;
            }

            public byte ReadXdata(ushort addr)
            {
                byte hi = (byte)(addr >> 8);
                byte lo = (byte)(addr & 0xFF);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    SendFeature(ReportIdCmd, MakeHdr(0xB5, hi, lo));
                    byte[] raw = GetFeature(ReportIdCmd);
                    try
                    {
                        byte[] reply = StripReply(raw, 0xB5, 8);
                        if (reply[1] == hi && reply[2] == lo)
                            return reply[3];
                    }
                    catch
                    {
                        if (attempt == 1) throw;
                    }
                    if (attempt == 0) Thread.Sleep(15);
                }
                throw new IOException(string.Format("B5 读取地址回显不匹配 (0x{0:X4})。", addr));
            }

            public void WriteXdata(ushort addr, byte val)
            {
                SendFeature(ReportIdCmd, MakeHdr(0xB6, (byte)(addr >> 8), (byte)(addr & 0xFF), val));
            }

            public byte ReadSfr(byte sfr)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    SendFeature(ReportIdCmd, MakeHdr(0xC5, sfr));
                    byte[] raw = GetFeature(ReportIdCmd);
                    try
                    {
                        byte[] reply = StripReply(raw, 0xC5, 8);
                        if (reply[1] == sfr)
                            return reply[2];
                    }
                    catch
                    {
                        if (attempt == 1) throw;
                    }
                    if (attempt == 0) Thread.Sleep(15);
                }
                throw new IOException(string.Format("C5 读取 SFR 回显不匹配 (0x{0:X2})。", sfr));
            }

            public void WriteSfr(byte sfr, byte val)
            {
                SendFeature(ReportIdCmd, MakeHdr(0xC6, sfr, val));
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    if (Handle != IntPtr.Zero && Handle != INVALID_HANDLE_VALUE)
                        CloseHandle(Handle);
                }
                finally
                {
                    ReleaseLock();
                }
            }
        }

        private static byte[] MakeHdr(byte op, params byte[] p)
        {
            var buf = new byte[8];
            buf[0] = op;
            int n = Math.Min(7, p.Length);
            for (int i = 0; i < n; i++) buf[1 + i] = p[i];
            return buf;
        }

        private static string BytesHex(byte[] b, int off, int len)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < len && off + i < b.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.AppendFormat("{0:X2}", b[off + i]);
            }
            return sb.ToString();
        }

        // =========================================================================
        // High-Level Operations (Probe, Dump, Diff, Sharpening, Live Crop, Backup, Flash)
        // =========================================================================
        public static Ms2133ProbeResult ProbeDevice(Ms2133HidDeviceInfo info, bool queryJedecIfIdle)
        {
            var res = new Ms2133ProbeResult
            {
                FeatureReportByteLength = info.FeatureReportByteLength,
                Mode = "error"
            };
            try
            {
                using (var s = new HidSession(info))
                {
                    if (info.FeatureReportByteLength == 265)
                    {
                        var roiCmd = new byte[264];
                        roiCmd[0] = 0x52;
                        s.SendFeature(ReportIdCmd, roiCmd);
                        byte[] reply = s.StripReply(s.GetFeature(ReportIdCmd), 0x52, 8);
                        if (reply[1] == 0x01 && reply[2] == 0x02 && reply[4] == 0x01)
                        {
                            res.Success = true;
                            res.Mode = "roi";
                            res.IncludesReportId = s.IncludesReportId;
                            res.Summary = string.Format("已识别 ROI 固件接口 (265B)，维护会话={0}。", reply[5] == 1 ? "开启" : "空闲");
                            return res;
                        }
                    }

                    res.RegF01F = s.ReadXdata(0xF01F);
                    res.SfrA0 = s.ReadSfr(0xA0);
                    res.RegF58A = s.ReadXdata(0xF58A);
                    res.RegFE8A = s.ReadXdata(0xFE8A);
                    res.RegFC8E = s.ReadXdata(0xFC8E);
                    res.RegFC8F = s.ReadXdata(0xFC8F);
                    res.StreamingActive = ((res.RegF58A | res.RegFE8A) & 0x04) != 0;
                    res.IncludesReportId = s.IncludesReportId;
                    res.Mode = info.IsU3RomMode ? "u3-rom" : "stock";
                    res.VideoState = ReadLiveVideoState(s);

                    if (queryJedecIfIdle && !res.StreamingActive)
                    {
                        byte[] jedec;
                        int cap;
                        ReadJedecInternal(s, out jedec, out cap);
                        res.JedecId = jedec;
                        res.FlashCapacityBytes = cap;
                    }

                    res.Success = true;
                    res.Summary = string.Format("B5/C5 只读通信正常 ({0}, Feat={1}B)，视频流={2}，锐化={3}。",
                        res.Mode, info.FeatureReportByteLength,
                        res.StreamingActive ? "采集中" : "空闲",
                        res.SharpeningDisabled ? "已关闭" : "开启(可能有白边)");
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Summary = ex.Message;
                return res;
            }
        }

        private static Ms2133VideoState ReadLiveVideoState(HidSession s)
        {
            var map = new Dictionary<ushort, byte>();
            ushort[] keys = new ushort[]
            {
                0x1DA8, 0x1DA9, 0x1DAA, 0x1DAB, 0x1DAC, 0x1DAD, 0x1DAE, 0x1DAF,
                0x1DBD, 0x1DBE, 0x1DBF, 0x1DC0, 0x1DE1,
                0xF004, 0xF008, 0xF00C, 0xF04C,
                0xF581, 0xF58A, 0xF58B, 0xF597, 0xF598, 0xF599, 0xF59A, 0xF59C, 0xF59D, 0xF59E, 0xF59F, 0xF5BF,
                0xF610, 0xF611, 0xF612, 0xF613, 0xF614, 0xF615, 0xF616, 0xF617,
                0xF622, 0xF623, 0xF624, 0xF625, 0xF626, 0xF627, 0xF628, 0xF629,
                0xF632, 0xF633, 0xF638, 0xF639, 0xF63A, 0xF63B, 0xF648, 0xF649, 0xF64A, 0xF64B,
                0xFC8E, 0xFC8F, 0xFE8A, 0xFE9C, 0xFE9D, 0xFE9E, 0xFE9F
            };
            for (int i = 0; i < keys.Length; i++)
                map[keys[i]] = s.ReadXdata(keys[i]);
            return DecodeVideoState(map);
        }

        public static Ms2133VideoState DecodeVideoState(Dictionary<ushort, byte> m)
        {
            Func<ushort, byte> B = delegate(ushort a) { byte v; return m.TryGetValue(a, out v) ? v : (byte)0; };
            Func<ushort, int> U16 = delegate(ushort a) { return B(a) | (B((ushort)(a + 1)) << 8); };
            Func<ushort, int> BE16 = delegate(ushort a) { return (B(a) << 8) | B((ushort)(a + 1)); };

            int hFineStart = U16(0xF648);
            int xRem = (hFineStart >= 0x60 && hFineStart <= 0x63) ? (hFineStart - 0x60) : 0;
            bool half = B(0x1DE1) != 0;
            int rawX = U16(0xF59E) << 2;
            int fullX = half ? (rawX << 1) : (rawX + xRem);

            return new Ms2133VideoState
            {
                StreamingActive = ((B(0xF58A) | B(0xFE8A)) & 0x04) != 0,
                HdmiInW = BE16(0x1DA8),
                HdmiInH = BE16(0x1DAA),
                HdmiPclkMhz = BE16(0x1DAC) / 100.0,
                HdmiRefreshHz = BE16(0x1DAE) / 100.0,
                HalfWidthMode = half,
                UvcOutW = BE16(0x1DBD),
                UvcOutH = BE16(0x1DBF),
                MjpegClocksUnlocked = (B(0xF04C) & 0x04) != 0 && (B(0xF004) & 0x10) != 0 && (B(0xF00C) & 0x04) != 0 && (B(0xF008) & 0x04) != 0,
                DmaRwEnabled = (B(0xF581) & 0x01) != 0 && (B(0xF58B) & 0x80) != 0,
                DmaCh0FetchW = U16(0xF597) << 2,
                DmaCh0StrideW = U16(0xF599) << 2,
                DmaCh0XStart = fullX,
                DmaCh0YStart = U16(0xF59C),
                DmaCh1YStart = U16(0xFE9C),
                DmaCh1XStart = U16(0xFE9E) << 2,
                DmaEnableF5BF = B(0xF5BF),
                ActiveInW = U16(0xF610),
                ActiveInH = U16(0xF612),
                ActivePostW = U16(0xF614),
                ActivePostH = U16(0xF616),
                ScalerSrcW = U16(0xF622),
                ScalerDstW = U16(0xF624),
                ScalerSrcH = U16(0xF626),
                ScalerDstH = U16(0xF628),
                HScalerBypass = (B(0xF632) & 0x02) != 0,
                VScalerBypass = (B(0xF633) & 0x02) != 0,
                OutHTotal = U16(0xF638),
                OutVTotal = U16(0xF63A),
                FineCropHStart = hFineStart,
                FineCropHEnd = U16(0xF64A),
                SharpeningFC8E = B(0xFC8E),
                SharpeningFC8F = B(0xFC8F)
            };
        }

        public static byte ReadSingleRegister(Ms2133HidDeviceInfo info, ushort addr)
        {
            using (var s = new HidSession(info))
                return s.ReadXdata(addr);
        }

        public static byte WriteSingleRegister(Ms2133HidDeviceInfo info, ushort addr, byte val)
        {
            using (var s = new HidSession(info))
            {
                s.WriteXdata(addr, val);
                return s.ReadXdata(addr);
            }
        }

        public static void SetSharpening(Ms2133HidDeviceInfo info, bool disableSharpening, out byte after8E, out byte after8F)
        {
            using (var s = new HidSession(info))
            {
                byte v8e = s.ReadXdata(0xFC8E);
                byte v8f = s.ReadXdata(0xFC8F);
                if (disableSharpening)
                {
                    s.WriteXdata(0xFC8E, (byte)(v8e & 0xEE));
                    s.WriteXdata(0xFC8F, (byte)(v8f & 0xFE));
                }
                else
                {
                    s.WriteXdata(0xFC8E, (byte)(v8e | 0x11));
                    s.WriteXdata(0xFC8F, (byte)(v8f | 0x01));
                }
                after8E = s.ReadXdata(0xFC8E);
                after8F = s.ReadXdata(0xFC8F);
            }
        }

        public static RegisterSnapshot DumpRegisterSnapshot(Ms2133HidDeviceInfo info, string label)
        {
            var snap = new RegisterSnapshot
            {
                Label = label,
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            using (var s = new HidSession(info))
            {
                for (int r = 0; r < SnapshotRanges.Length; r++)
                {
                    ushort start = SnapshotRanges[r][0];
                    ushort len = SnapshotRanges[r][1];
                    for (int i = 0; i < len; i++)
                    {
                        ushort addr = (ushort)(start + i);
                        snap.Registers[addr] = s.ReadXdata(addr);
                    }
                }
            }
            snap.Decoded = DecodeVideoState(snap.Registers);
            return snap;
        }

        public static List<RegisterDiffEntry> DiffSnapshots(RegisterSnapshot a, RegisterSnapshot b)
        {
            var list = new List<RegisterDiffEntry>();
            if (a == null || b == null) return list;
            var keys = new SortedSet<ushort>(a.Registers.Keys);
            foreach (ushort k in b.Registers.Keys) keys.Add(k);
            foreach (ushort addr in keys)
            {
                byte va, vb;
                a.Registers.TryGetValue(addr, out va);
                b.Registers.TryGetValue(addr, out vb);
                if (va != vb)
                {
                    list.Add(new RegisterDiffEntry
                    {
                        Address = addr,
                        ValueA = va,
                        ValueB = vb,
                        Note = GetRegisterNote(addr)
                    });
                }
            }
            return list;
        }

        public static List<RoiWriteStep> ComputeLiveRoiPlan(int x, int y, int w, int h, bool panOnly)
        {
            return ComputeLiveRoiPlan(x, y, w, h, panOnly, 1920, 1080, true, w, h);
        }

        public static List<RoiWriteStep> ComputeLiveRoiPlan(
            int x, int y, int w, int h, bool panOnly,
            int hdmiInW, int hdmiInH, bool halfWidth, int dstW, int dstH)
        {
            if (w <= 0 || h <= 0 || (w % 8) != 0 || (h % 4) != 0)
                throw new ArgumentException("硬件裁剪宽度须为 8 的倍数，高度须为 4 的倍数。");

            int inW = hdmiInW > 0 ? hdmiInW : 1920;
            int inH = hdmiInH > 0 ? hdmiInH : 1080;
            int sdramW = halfWidth ? (inW >> 1) : inW;
            int cropInW = halfWidth ? (w >> 1) : w;
            int xAligned = Math.Max(0, Math.Min(inW - w, x & ~3));
            int yAligned = Math.Max(0, Math.Min(inH - h, y & ~1));
            int xSdram = halfWidth ? (xAligned >> 1) : xAligned;
            int outW = dstW > 0 ? dstW : w;
            int outH = dstH > 0 ? dstH : h;

            var list = new List<RoiWriteStep>();
            Action<ushort, int, string> addU16 = delegate(ushort addr, int val, string note)
            {
                list.Add(new RoiWriteStep { Address = addr, Value = (byte)(val & 0xFF), Note = string.Format("{0} [LO] = {1}", note, val) });
                list.Add(new RoiWriteStep { Address = (ushort)(addr + 1), Value = (byte)((val >> 8) & 0xFF), Note = note + " [HI]" });
            };

            if (!panOnly)
            {
                addU16(0xF614, sdramW, "Post-Input Active W (Bypass Pre-Scaler)");
                addU16(0xF616, inH, "Post-Input Active H (Bypass Pre-Scaler)");
                addU16(0xF61D, sdramW, "Pre-Scaler Out W");
                addU16(0xF11C, sdramW, "Line Buffer W");
                addU16(0xF597, sdramW >> 2, "DMA Ch0 Write Stride>>2");
                addU16(0xFE97, sdramW >> 2, "DMA Ch1 Write Stride>>2");
                addU16(0xF599, cropInW >> 2, "DMA Ch0 Read CropW>>2");
                addU16(0xFE99, cropInW >> 2, "DMA Ch1 Read CropW>>2");
                addU16(0xF622, cropInW, "Scaler Src W");
                addU16(0xF624, outW, "Scaler Dst W");
                addU16(0xF626, h, "Scaler Src H");
                addU16(0xF628, outH, "Scaler Dst H");
            }

            addU16(0xF59C, yAligned, "DMA Ch0 Luma Y_start");
            addU16(0xFE9C, yAligned >> 1, "DMA Ch1 Chroma Y_start>>1");
            addU16(0xF59E, xSdram >> 2, "DMA Ch0 X_start>>2");
            addU16(0xFE9E, xSdram >> 2, "DMA Ch1 X_start>>2");
            return list;
        }

        /// <summary>
        /// Pre-enables MS2133 MJPEG encoder clock/reset gates (0xF04C/0xF004/0xF00C/0xF008) before UVC MJPG start.
        /// Works around stock 1A0B1C0B firmware bug where B2:D577 calls MJPEG init (0xBD0E) before B2:8C8B un-gates clocks.
        /// </summary>
        public static void PreUnlockMjpegClocks(Ms2133HidDeviceInfo info)
        {
            if (info == null || info.FeatureReportByteLength == 265) return;
            using (var s = new HidSession(info))
            {
                s.WriteXdata(0xF04C, (byte)(s.ReadXdata(0xF04C) | 0x04));
                s.WriteXdata(0xF004, (byte)(s.ReadXdata(0xF004) | 0x10));
                s.WriteXdata(0xF00C, (byte)(s.ReadXdata(0xF00C) | 0x04));
                s.WriteXdata(0xF008, (byte)(s.ReadXdata(0xF008) | 0x04));
            }
        }

        public static string ApplyLiveRoiCrop(Ms2133HidDeviceInfo info, int x, int y, int w, int h, bool panOnly, bool disableSharpening)
        {
            using (var s = new HidSession(info))
            {
                int inW = (s.ReadXdata(0x1DA8) << 8) | s.ReadXdata(0x1DA9);
                int inH = (s.ReadXdata(0x1DAA) << 8) | s.ReadXdata(0x1DAB);
                int uvcW = (s.ReadXdata(0x1DBD) << 8) | s.ReadXdata(0x1DBE);
                int uvcH = (s.ReadXdata(0x1DBF) << 8) | s.ReadXdata(0x1DC0);
                bool half = s.ReadXdata(0x1DE1) != 0;
                if (inW < 320 || inH < 240) { inW = 1920; inH = 1080; }
                int dstW = uvcW >= 160 ? uvcW : w;
                int dstH = uvcH >= 120 ? uvcH : h;

                List<RoiWriteStep> plan = ComputeLiveRoiPlan(x, y, w, h, panOnly, inW, inH, half, dstW, dstH);

                if (!panOnly)
                {
                    // Bypass front-end pre-scaler so SDRAM receives full sdramW x inH raw pixels
                    s.WriteXdata(0xF604, (byte)((s.ReadXdata(0xF604) & 0xC3) | 0x04));
                    s.WriteXdata(0xF605, (byte)((s.ReadXdata(0xF605) & 0x0F) | 0x30));
                }

                for (int i = 0; i < plan.Count; i++)
                    s.WriteXdata(plan[i].Address, plan[i].Value);

                if (!panOnly)
                {
                    int cropInW = half ? (w >> 1) : w;
                    bool hUpscale = cropInW < dstW;
                    s.WriteXdata(0xF632, (cropInW == dstW) ? (byte)0x82 : (byte)0x80);
                    s.WriteXdata(0xF633, (h == dstH) ? (byte)0x82 : (byte)0x80);
                    byte f635 = s.ReadXdata(0xF635);
                    s.WriteXdata(0xF635, hUpscale ? (byte)(f635 | 0x01) : (byte)(f635 & 0xFE));
                }
                if (disableSharpening)
                {
                    s.WriteXdata(0xFC8E, (byte)(s.ReadXdata(0xFC8E) & 0xEE));
                    s.WriteXdata(0xFC8F, (byte)(s.ReadXdata(0xFC8F) & 0xFE));
                }
                // Shadow commit + Scaler coefficient reload trigger (0xF620 bit 0)
                s.WriteXdata(0xF65E, 0x00);
                s.WriteXdata(0xF600, (byte)(s.ReadXdata(0xF600) | 0x01));
                if (!panOnly)
                    s.WriteXdata(0xF620, (byte)(s.ReadXdata(0xF620) | 0x01));

                return string.Format("HDMI {0}×{1} ({2}) → 裁切 ({3},{4}) {5}×{6} → 输出 {7}×{8}",
                    inW, inH, half ? "半宽960+2x还原" : "全宽1:1",
                    x & ~3, y & ~1, w, h, dstW, dstH);
            }
        }

        public static string GetBackupDirectory()
        {
            string exeDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backups");
            string cwdDir = Path.Combine(Environment.CurrentDirectory, "backups");
            if (!Directory.Exists(exeDir) && Directory.Exists(cwdDir))
                return cwdDir;
            try { Directory.CreateDirectory(exeDir); } catch { }
            return exeDir;
        }

        public static string FindLatestBaseBackup()
        {
            try
            {
                string dir = GetBackupDirectory();
                if (!Directory.Exists(dir)) return null;
                string[] files = Directory.GetFiles(dir, "*.bin");
                string best = null;
                DateTime bestTime = DateTime.MinValue;
                bool bestHasBaseName = false;
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]).ToLowerInvariant();
                    if (name.Contains("stage1") || name.Contains("patched") || name.Contains("full-roi") || name.Contains("pure-roi") || name.Contains("esports") || name.Contains("standard") || name.Contains("hybrid") || name.Contains("tuned") || name.Contains("current-dump") || name.Contains("preflash") || name.Contains("edid"))
                        continue;
                    var fi = new FileInfo(files[i]);
                    if (fi.Length < Ms2133FirmwareEngine.ContainerSize) continue;
                    // Content-verify it is a clean base MS2133 image
                    try
                    {
                        var rep = Ms2133FirmwareEngine.Inspect(File.ReadAllBytes(files[i]));
                        if (!rep.IsValidContainer || !rep.SupportsAutoPatch || rep.HasNv12SquareRoiPatch || rep.IsPureRoiDescriptors)
                            continue;
                    }
                    catch { continue; }
                    bool hasBaseName = name.Contains("base") || name.Contains("backup");
                    if (best == null || (hasBaseName && !bestHasBaseName) || (hasBaseName == bestHasBaseName && fi.LastWriteTime > bestTime))
                    {
                        best = files[i];
                        bestTime = fi.LastWriteTime;
                        bestHasBaseName = hasBaseName;
                    }
                }
                return best;
            }
            catch { return null; }
        }

        // =========================================================================
        // SPI Flash Backup & Safe Differential Sector Flasher (Stock / U3-ROM)
        // =========================================================================
        private sealed class StockSpiContext : IDisposable
        {
            private readonly HidSession _s;
            private readonly byte _savedF01F, _savedA0, _savedB0, _savedC7, _savedCA, _baseA0;
            private bool _disposed;

            public StockSpiContext(HidSession s)
            {
                _s = s;
                if (((s.ReadXdata(0xF58A) | s.ReadXdata(0xFE8A)) & 0x04) != 0)
                    throw new InvalidOperationException("视频端点正在采集，请先停止预览/关闭 OBS 再执行 SPI Flash 操作。");

                s.SendFeature(ReportIdCmd, MakeHdr(0xFD));
                byte[] fd = s.StripReply(s.GetFeature(ReportIdCmd), 0xFD, 8);
                if (fd[1] != 0xFD || fd[2] != 0x00)
                    throw new IOException("工厂 0xFD 握手未返回 FD FD 00。");

                _savedF01F = s.ReadXdata(0xF01F);
                _savedA0 = s.ReadSfr(0xA0);
                _savedB0 = s.ReadSfr(0xB0);
                _savedC7 = s.ReadSfr(0xC7);
                _savedCA = s.ReadSfr(0xCA);
                _baseA0 = (byte)(_savedA0 | 0x1C);

                s.WriteXdata(0xF01F, 0x00);
                s.WriteSfr(0xB0, (byte)((_savedB0 & 0xE3) | 0x20));
                s.WriteSfr(0xA0, _baseA0);
                s.WriteXdata(0xF01F, 0x10);
                s.WriteSfr(0xCA, (byte)(_savedCA & 0x3F));
                s.WriteSfr(0xC7, 0x90);
                s.WriteSfr(0xC7, 0xD0);
                s.WriteSfr(0xC8, 0xC0);
            }

            private byte TransferByte(byte value)
            {
                _s.WriteSfr(0xC9, value);
                var sw = Stopwatch.StartNew();
                while (true)
                {
                    byte st = _s.ReadSfr(0xC8);
                    if ((st & 0x80) != 0)
                    {
                        _s.WriteSfr(0xC8, (byte)(st | 0x80));
                        return _s.ReadSfr(0xC9);
                    }
                    if (sw.ElapsedMilliseconds > 1000)
                        throw new TimeoutException("SPI 字节传输超时。");
                    Thread.Sleep(1);
                }
            }

            public byte[] SpiTransact(byte[] tx, int rxCount)
            {
                _s.WriteSfr(0xA0, (byte)(_baseA0 & 0xFB)); // CS Low
                try
                {
                    for (int i = 0; i < tx.Length; i++) TransferByte(tx[i]);
                    var rx = new byte[rxCount];
                    for (int i = 0; i < rxCount; i++) rx[i] = TransferByte(0xFF);
                    return rx;
                }
                finally { _s.WriteSfr(0xA0, _baseA0); } // CS High
            }

            public byte ReadStatus1() { return SpiTransact(new byte[] { 0x05 }, 1)[0]; }
            public byte ReadStatus2() { return SpiTransact(new byte[] { 0x35 }, 1)[0]; }

            public void WaitReady()
            {
                var sw = Stopwatch.StartNew();
                while (true)
                {
                    byte st = ReadStatus1();
                    if ((st & 0x01) == 0)
                    {
                        if ((st & 0x02) != 0) throw new IOException("Flash 写入完成后 WEL 仍未清零。");
                        return;
                    }
                    if (sw.ElapsedMilliseconds > 1500)
                        throw new TimeoutException("Flash WIP 忙等待超时。");
                    Thread.Sleep(2);
                }
            }

            public void EraseSector4K(int addr)
            {
                if (addr < 0 || addr >= WriteEndOffset || (addr % 4096) != 0)
                    throw new ArgumentOutOfRangeException("addr", "扇区擦除地址超出受保护容器区间 0x00000..0x18FFF。");
                if ((ReadStatus1() & 0x1D) != 0)
                    throw new IOException("Flash 处于忙或写保护状态，已中止擦除。");
                SpiTransact(new byte[] { 0x06 }, 0); // WREN
                if ((ReadStatus1() & 0x03) != 0x02)
                    throw new IOException("Flash WREN 未生效，已中止擦除。");
                SpiTransact(new byte[] { 0x20, (byte)(addr >> 16), (byte)((addr >> 8) & 0xFF), (byte)(addr & 0xFF) }, 0);
                WaitReady();
            }

            public void ProgramPage256(int addr, byte[] page)
            {
                if (addr < 0 || addr > WriteEndOffset - 256 || (addr % 256) != 0 || page.Length != 256)
                    throw new ArgumentOutOfRangeException("addr", "页编程地址或长度非法。");
                for (int off = 0; off < 256; off += 4)
                {
                    if (page[off] == 0xFF && page[off + 1] == 0xFF && page[off + 2] == 0xFF && page[off + 3] == 0xFF)
                        continue;
                    int cur = addr + off;
                    _s.SendFeature(ReportIdCmd, MakeHdr(0x34,
                        (byte)(cur >> 16), (byte)((cur >> 8) & 0xFF), (byte)(cur & 0xFF),
                        page[off], page[off + 1], page[off + 2], page[off + 3]));
                }
                WaitReady();
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    _s.WriteSfr(0xA0, _baseA0);
                    _s.WriteSfr(0xCA, _savedCA);
                    _s.WriteSfr(0xC7, _savedC7);
                    _s.WriteSfr(0xC8, 0xC0);
                    _s.WriteXdata(0xF01F, 0x00);
                    _s.WriteSfr(0xA0, _savedA0);
                    _s.WriteSfr(0xB0, _savedB0);
                    _s.WriteXdata(0xF01F, _savedF01F);
                }
                catch { }
            }
        }

        private static void ReadJedecInternal(HidSession s, out byte[] jedec, out int capacityBytes)
        {
            using (var spi = new StockSpiContext(s))
            {
                jedec = spi.SpiTransact(new byte[] { 0x9F }, 3);
                byte exp = jedec[2];
                if (exp < 0x11 || exp > 0x17)
                    throw new IOException(string.Format("异常的 SPI Flash JEDEC 容量标识: {0:X2} {1:X2} {2:X2}。",
                        jedec[0], jedec[1], jedec[2]));
                capacityBytes = 1 << exp;
            }
        }

        private static byte[] ReadPageF7(HidSession s, int addr)
        {
            return ReadBytesF7(s, addr, 256);
        }

        private static byte[] ReadBytesF7(HidSession s, int addr, int length)
        {
            if (length <= 0 || length > 256 || (length % 8) != 0)
                throw new ArgumentOutOfRangeException("length", "F7 读取长度须为 8 的倍数且不超过 256 字节。");
            s.SendFeature(ReportIdCmd, MakeHdr(0xF7, 1, (byte)(addr >> 16), (byte)((addr >> 8) & 0xFF), (byte)(addr & 0xFF), 1, 0, 0));
            var buf = new byte[length];
            int dataOff = s.IncludesReportId ? 1 : 0;
            for (int off = 0; off < length; off += 8)
            {
                s.SendFeature(ReportIdCmd, MakeHdr(0xF7, 0, 0, 0, 0, 0, (byte)off, 0));
                byte[] raw = s.GetFeature(ReportIdCmd);
                Buffer.BlockCopy(raw, dataOff, buf, off, 8);
            }
            return buf;
        }

        private static byte[] ReadSectorStock(HidSession s, int addr, ref bool tryE7)
        {
            if (tryE7 && s.Info.FeatureReportByteLength >= 4096)
            {
                try
                {
                    s.SendFeature(ReportIdCmd, MakeHdr(0xE7,
                        (byte)(addr >> 24), (byte)((addr >> 16) & 0xFF), (byte)((addr >> 8) & 0xFF), (byte)(addr & 0xFF),
                        0x0F, 0xFF, 0x00));
                    byte[] raw = s.GetFeature(ReportIdBulk);
                    int off = s.IncludesReportId ? 1 : 0;
                    if (raw.Length >= 4095 + off && (off == 0 || raw[0] == ReportIdBulk))
                    {
                        var sec = new byte[4096];
                        Buffer.BlockCopy(raw, off, sec, 0, 4095);
                        int paddr = addr + 0xF00;
                        s.SendFeature(ReportIdCmd, MakeHdr(0xF7, 1, (byte)(paddr >> 16), (byte)((paddr >> 8) & 0xFF), (byte)(paddr & 0xFF), 1, 0, 0));
                        s.SendFeature(ReportIdCmd, MakeHdr(0xF7, 0, 0, 0, 0, 0, 248, 0));
                        byte[] tailRaw = s.GetFeature(ReportIdCmd);
                        for (int k = 0; k < 7; k++)
                        {
                            if (sec[4088 + k] != tailRaw[off + k])
                                throw new IOException(string.Format("E7/F7 交叠校验失败 (0x{0:X6})。", addr));
                        }
                        sec[4095] = tailRaw[off + 7];
                        return sec;
                    }
                }
                catch
                {
                    tryE7 = false;
                }
            }

            var fallback = new byte[4096];
            for (int off = 0; off < 4096; off += 256)
            {
                byte[] page = ReadPageF7(s, addr + off);
                Buffer.BlockCopy(page, 0, fallback, off, 256);
            }
            return fallback;
        }

        public static byte[] BackupFlashDoubleRead(Ms2133HidDeviceInfo info, Action<int, string> onProgress, Func<bool> isCancelled, out byte[] jedecId)
        {
            using (var s = new HidSession(info))
            {
                s.ReadXdata(0xF01F); // establish report-id envelope
                int cap;
                using (var spi = new StockSpiContext(s))
                {
                    jedecId = spi.SpiTransact(new byte[] { 0x9F }, 3);
                    byte exp = jedecId[2];
                    if (exp < 0x11 || exp > 0x17)
                        throw new IOException("无法识别 SPI Flash 容量。");
                    cap = 1 << exp;

                    var pass1 = new byte[cap];
                    bool tryE7 = true;
                    for (int pass = 1; pass <= 2; pass++)
                    {
                        for (int addr = 0; addr < cap; addr += 4096)
                        {
                            if (isCancelled != null && isCancelled())
                                throw new OperationCanceledException("用户已取消备份。");
                            byte[] sec = ReadSectorStock(s, addr, ref tryE7);
                            if (pass == 1)
                            {
                                Buffer.BlockCopy(sec, 0, pass1, addr, 4096);
                            }
                            else
                            {
                                for (int k = 0; k < 4096; k++)
                                {
                                    if (sec[k] != pass1[addr + k])
                                        throw new IOException(string.Format("两遍读取不一致，首个差异位于 0x{0:X6}，已中止。", addr + k));
                                }
                            }
                            if (onProgress != null)
                            {
                                int pct = (int)(((long)(pass - 1) * cap + addr + 4096) * 100 / (2L * cap));
                                onProgress(pct, string.Format("双读备份第 {0}/2 遍：0x{1:X5} / 0x{2:X5} ({3})",
                                    pass, addr + 4096, cap, tryE7 ? "E7高速" : "F7逐页"));
                            }
                        }
                    }
                    if (IsBlankFlashImage(pass1))
                        throw new IOException("读出镜像全为 0xFF 或 0x00（SPI 总线浮空或未接通），已拒绝保存无效备份。");
                    return pass1;
                }
            }
        }

        public static string FlashContainerSafe(
            Ms2133HidDeviceInfo info,
            byte[] newContainer,
            string backupSavePath,
            Action<int, string> onProgress,
            Func<bool> isCancelled)
        {
            Ms2133FirmwareReport rep = Ms2133FirmwareEngine.Inspect(newContainer);
            if (!rep.IsValidContainer)
                throw new InvalidOperationException("目标固件容器校验不通过：" + rep.ValidationSummary);

            byte[] containerSlice = new byte[Ms2133FirmwareEngine.ContainerSize];
            Buffer.BlockCopy(newContainer, 0, containerSlice, 0, containerSlice.Length);

            using (var s = new HidSession(info))
            {
                s.ReadXdata(0xF01F);
                using (var spi = new StockSpiContext(s))
                {
                    byte[] jedec = spi.SpiTransact(new byte[] { 0x9F }, 3);
                    byte exp = jedec[2];
                    if (exp < 0x11 || exp > 0x17)
                        throw new IOException("无法识别 SPI Flash 容量，已中止刷写。");
                    int cap = 1 << exp;

                    if ((spi.ReadStatus1() & 0x1D) != 0 || (spi.ReadStatus2() & 0x40) != 0)
                        throw new IOException("SPI Flash 处于忙或保护状态，未解除保护，已中止刷写。");

                    // 1. Mandatory double-read full backup before any erase!
                    var before = new byte[cap];
                    bool tryE7 = true;
                    for (int pass = 1; pass <= 2; pass++)
                    {
                        for (int addr = 0; addr < cap; addr += 4096)
                        {
                            if (isCancelled != null && isCancelled()) throw new OperationCanceledException("已取消刷写（尚未擦除）。");
                            byte[] sec = ReadSectorStock(s, addr, ref tryE7);
                            if (pass == 1) Buffer.BlockCopy(sec, 0, before, addr, 4096);
                            else
                            {
                                for (int k = 0; k < 4096; k++)
                                    if (sec[k] != before[addr + k])
                                        throw new IOException(string.Format("刷写前双读备份不一致 (0x{0:X6})，已中止。", addr + k));
                            }
                            if (onProgress != null)
                            {
                                int pct = (int)(((long)(pass - 1) * cap + addr + 4096) * 40 / (2L * cap));
                                onProgress(pct, string.Format("刷前双读备份 {0}/2：0x{1:X5}/0x{2:X5}", pass, addr + 4096, cap));
                            }
                        }
                    }

                    if (IsBlankFlashImage(before))
                        throw new IOException("刷前双读全为 0xFF 或 0x00（SPI 总线浮空或异常），已中止刷写以保护尾区数据。");

                    // Persist backup immediately
                    string dir = Path.GetDirectoryName(backupSavePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(backupSavePath, before);

                    // 2. Build target preserving everything from 0x18034 onwards!
                    var target = (byte[])before.Clone();
                    Buffer.BlockCopy(containerSlice, 0, target, 0, containerSlice.Length);

                    // 3. Sector order: 0x1000..0x18000 first, Sector 0x00000 LAST!
                    var changedSectors = new List<int>();
                    for (int addr = 4096; addr < WriteEndOffset; addr += 4096)
                    {
                        if (!RangeEquals(before, target, addr, 4096))
                            changedSectors.Add(addr);
                    }
                    if (!RangeEquals(before, target, 0, 4096))
                        changedSectors.Add(0);

                    if (changedSectors.Count == 0)
                        return "当前设备固件与目标容器完全一致，未执行任何擦写。";

                    if (isCancelled != null && isCancelled()) throw new OperationCanceledException("已取消刷写（尚未擦除）。");

                    // 4. Erase + Program + Readback verify each changed sector
                    for (int idx = 0; idx < changedSectors.Count; idx++)
                    {
                        int addr = changedSectors[idx];
                        if (onProgress != null)
                        {
                            int pct = 45 + (idx * 50) / changedSectors.Count;
                            onProgress(pct, string.Format("擦写扇区 0x{0:X5} ({1}/{2}，扇区0最后写入)...", addr, idx + 1, changedSectors.Count));
                        }
                        spi.EraseSector4K(addr);
                        var page = new byte[256];
                        for (int off = 0; off < 4096; off += 256)
                        {
                            Buffer.BlockCopy(target, addr + off, page, 0, 256);
                            spi.ProgramPage256(addr + off, page);
                        }
                        byte[] verify = ReadSectorStock(s, addr, ref tryE7);
                        for (int k = 0; k < 4096; k++)
                        {
                            if (verify[k] != target[addr + k])
                                throw new IOException(string.Format("扇区 0x{0:X5} 回读校验失败 (偏移 +0x{1:X3})！请保留备份 {2}。",
                                    addr, k, backupSavePath));
                        }
                    }

                    if (onProgress != null) onProgress(100, "所有变更扇区写入并回读校验通过！");
                    return string.Format("刷写成功！已安全更新 {0} 个变更扇区（保留 Flash 尾区，扇区 0 最后写入并全部回读一致）。刷前固件备份已存至：{1}。请拔插 USB 冷启动生效。",
                        changedSectors.Count, backupSavePath);
                }
            }
        }

        private static bool IsBlankFlashImage(byte[] data)
        {
            if (data == null || data.Length < 4) return true;
            byte first = data[0];
            if (first != 0xFF && first != 0x00) return false;
            for (int i = 1; i < data.Length; i++)
                if (data[i] != first) return false;
            return true;
        }

        private static bool RangeEquals(byte[] a, byte[] b, int offset, int count)
        {
            for (int i = 0; i < count; i++)
                if (a[offset + i] != b[offset + i]) return false;
            return true;
        }

        public static string ComputeSha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                for (int i = 0; i < h.Length; i++) sb.AppendFormat("{0:x2}", h[i]);
                return sb.ToString();
            }
        }

        // =========================================================================
        // Win32 P/Invoke Definitions
        // =========================================================================
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const int HIDP_STATUS_SUCCESS = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll", SetLastError = true)]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, StringBuilder buffer, uint bufferLength);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool HidD_GetManufacturerString(IntPtr hidDeviceObject, StringBuilder buffer, uint bufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
