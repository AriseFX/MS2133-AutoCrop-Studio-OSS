using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace MS2133Studio
{
    public sealed class CaptureDeviceItem
    {
        public int Index { get; set; }
        public string FriendlyName { get; set; }
        public string DevicePath { get; set; }
        public bool IsMs2133Hardware
        {
            get
            {
                return (DevicePath != null && DevicePath.IndexOf("vid_345f", StringComparison.OrdinalIgnoreCase) >= 0) ||
                       (FriendlyName != null && (
                           FriendlyName.IndexOf("AutoCap", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           FriendlyName.IndexOf("Arise2133", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           FriendlyName.IndexOf("Arise", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           FriendlyName.IndexOf("USB3 Video", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           FriendlyName.IndexOf("USB2 Video", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           FriendlyName.IndexOf("MS2133", StringComparison.OrdinalIgnoreCase) >= 0));
            }
        }
        public override string ToString()
        {
            if (IsMs2133Hardware) return FriendlyName + "  [电竞采集卡]";
            return FriendlyName;
        }
    }

    public sealed class CaptureFormatItem
    {
        public int CapIndex { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double MaxFps { get; set; }
        public string FourCC { get; set; }
        public Guid SubType { get; set; }
        public long AvgTimePerFrame { get; set; }

        public override string ToString()
        {
            return string.Format("{0}×{1}  {2}  @ {3:0.##} fps", Width, Height, FourCC, MaxFps);
        }
    }

    public sealed class CaptureStatsSnapshot
    {
        public bool IsRunning { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string FourCC { get; set; }
        public long TotalFrames { get; set; }
        public long SlowFrames { get; set; }
        public double InstantFps { get; set; }
        public double AvgFrameMs { get; set; }
        public double MinFrameMs { get; set; }
        public double MaxFrameMs { get; set; }
        public double P99FrameMs { get; set; }
        public double JitterMs { get; set; }
        public double ElapsedSeconds { get; set; }
        public double[] RecentIntervalsMs { get; set; }
    }

    public sealed class CapturePreviewEngine : IDisposable
    {
        // DirectShow GUIDs
        private static readonly Guid CLSID_SystemDeviceEnum        = new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");
        private static readonly Guid CLSID_VideoInputDeviceCategory = new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
        private static readonly Guid CLSID_FilterGraph             = new Guid("E436EBB3-524F-11CE-9F53-0020AF0BA770");
        private static readonly Guid CLSID_SampleGrabber           = new Guid("C1F400A0-3F08-11D3-9F0B-006008039E37");
        private static readonly Guid CLSID_NullRenderer            = new Guid("C1F400A4-3F08-11D3-9F0B-006008039E37");

        private static readonly Guid MEDIATYPE_Video               = new Guid("73646976-0000-0010-8000-00AA00389B71");
        public static readonly Guid MEDIASUBTYPE_NV12              = new Guid("3231564E-0000-0010-8000-00AA00389B71");
        public static readonly Guid MEDIASUBTYPE_MJPG              = new Guid("47504A4D-0000-0010-8000-00AA00389B71");
        public static readonly Guid MEDIASUBTYPE_YUY2              = new Guid("32595559-0000-0010-8000-00AA00389B71");
        public static readonly Guid MEDIASUBTYPE_RGB24             = new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid MEDIASUBTYPE_RGB32             = new Guid("E436EB7E-524F-11CE-9F53-0020AF0BA770");
        public static readonly Guid MEDIASUBTYPE_ARGB32            = new Guid("773C9AC0-3274-11D0-B724-00AA006C1A01");
        private static readonly Guid FORMAT_VideoInfo              = new Guid("05589F80-C356-11CE-BF01-00AA0055595A");
        private static readonly Guid FORMAT_VideoInfo2             = new Guid("F72A76A0-EB0A-11D0-ACE4-0000C0CC16BA");

        private const int RingSize = 240;

        // COM graph state
        private readonly object _graphLock = new object();
        private IGraphBuilder _graph;
        private IMediaControl _mediaControl;
        private IBaseFilter _capFilter;
        private IBaseFilter _grabberFilter;
        private IBaseFilter _nullFilter;
        private ISampleGrabber _sampleGrabber;
        private GrabberCallback _callback;
        private volatile bool _running;

        // Current stream info
        private int _width;
        private int _height;
        private Guid _subType;
        private string _fourCC = "";
        public delegate void RawFrameCallback(IntPtr pBuffer, int bufferLen, int width, int height, Guid subType, long timestampTicks);
        public volatile RawFrameCallback OnRawFrame;
        public volatile bool BenchmarkOnly;

        // Lock-free / lightweight telemetry
        private readonly object _statsLock = new object();
        private readonly double[] _ringMs = new double[RingSize];
        private int _ringHead;
        private int _ringCount;
        private long _totalFrames;
        private long _slowFrames;
        private long _startTick;
        private long _lastFrameTick;
        private double _minMs = double.MaxValue;
        private double _maxMs;

        // Preview frame staging (throttled ~40fps copy so 240fps callback stays near-zero overhead)
        private readonly object _frameLock = new object();
        private byte[] _stagedRaw;
        private int _stagedLen;
        private long _stagedSeq;
        private long _lastRenderedSeq;
        private long _lastStageTick;
        private readonly long _minPreviewTicks = Stopwatch.Frequency / 45; // cap preview staging at ~45fps

        public bool IsRunning { get { return _running; } }

        public static List<CaptureDeviceItem> EnumerateVideoDevices()
        {
            var list = new List<CaptureDeviceItem>();
            ICreateDevEnum devEnum = null;
            IEnumMoniker enumMon = null;
            try
            {
                var enumType = Type.GetTypeFromCLSID(CLSID_SystemDeviceEnum);
                devEnum = (ICreateDevEnum)Activator.CreateInstance(enumType);
                Guid cat = CLSID_VideoInputDeviceCategory;
                int hr = devEnum.CreateClassEnumerator(ref cat, out enumMon, 0);
                if (hr != 0 || enumMon == null) return list;

                IMoniker[] monikers = new IMoniker[1];
                int idx = 0;
                while (enumMon.Next(1, monikers, IntPtr.Zero) == 0 && monikers[0] != null)
                {
                    IMoniker mon = monikers[0];
                    monikers[0] = null;
                    IPropertyBag bag = null;
                    try
                    {
                        Guid bagId = typeof(IPropertyBag).GUID;
                        object bagObj;
                        mon.BindToStorage(null, null, ref bagId, out bagObj);
                        bag = bagObj as IPropertyBag;
                        string name = ReadBagString(bag, "FriendlyName") ?? ("Video Device #" + idx);
                        string path = ReadBagString(bag, "DevicePath") ?? "";
                        list.Add(new CaptureDeviceItem { Index = idx, FriendlyName = name, DevicePath = path });
                    }
                    catch { }
                    finally
                    {
                        ReleaseCom(bag);
                        ReleaseCom(mon);
                    }
                    idx++;
                }
            }
            catch { }
            finally
            {
                ReleaseCom(enumMon);
                ReleaseCom(devEnum);
            }
            return list;
        }

        public static List<CaptureFormatItem> EnumerateDeviceFormats(int deviceIndex)
        {
            var list = new List<CaptureFormatItem>();
            IBaseFilter filter = null;
            IPin outPin = null;
            try
            {
                filter = BindDeviceFilterByIndex(deviceIndex);
                if (filter == null) return list;
                outPin = FindVideoCapturePin(filter);
                if (outPin == null) return list;
                var cfg = outPin as IAMStreamConfig;
                if (cfg == null) return list;

                int count, size;
                if (cfg.GetNumberOfCapabilities(out count, out size) != 0 || count <= 0 || size <= 0)
                    return list;

                IntPtr scc = Marshal.AllocCoTaskMem(size);
                try
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var vih2Fallback = new List<CaptureFormatItem>();
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr pmt;
                        if (cfg.GetStreamCaps(i, out pmt, scc) == 0 && pmt != IntPtr.Zero)
                        {
                            try
                            {
                                var mt = (AMMediaType)Marshal.PtrToStructure(pmt, typeof(AMMediaType));
                                if (mt.majorType == MEDIATYPE_Video && mt.formatPtr != IntPtr.Zero)
                                {
                                    int w, h;
                                    long avgTime;
                                    if (TryParseVideoFormat(mt, out w, out h, out avgTime) && w > 0 && h > 0)
                                    {
                                        double fps = avgTime > 0 ? (10000000.0 / avgTime) : 0;
                                        string fcc = SubTypeToFourCC(mt.subType);
                                        var item = new CaptureFormatItem
                                        {
                                            CapIndex = i,
                                            Width = w,
                                            Height = h,
                                            MaxFps = fps,
                                            SubType = mt.subType,
                                            FourCC = fcc,
                                            AvgTimePerFrame = avgTime
                                        };
                                        // DirectShow SampleGrabber requires FORMAT_VideoInfo; skip duplicate FORMAT_VideoInfo2 entries
                                        if (mt.formatType == FORMAT_VideoInfo)
                                        {
                                            string key = string.Format("{0}x{1}_{2}_{3:0.0}", w, h, fcc, fps);
                                            if (seen.Add(key)) list.Add(item);
                                        }
                                        else
                                        {
                                            vih2Fallback.Add(item);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                DeleteMediaType(pmt);
                            }
                        }
                    }
                    if (list.Count == 0 && vih2Fallback.Count > 0)
                        list.AddRange(vih2Fallback);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(scc);
                }
            }
            catch { }
            finally
            {
                ReleaseCom(outPin);
                ReleaseCom(filter);
            }
            return list;
        }

        public void Start(int deviceIndex, int capIndex, bool benchmarkOnly)
        {
            Stop();
            BenchmarkOnly = benchmarkOnly;

            lock (_graphLock)
            {
                IPin capOutPin = null;
                IPin grabInPin = null;
                IPin grabOutPin = null;
                IPin nullInPin = null;
                IntPtr selectedPmt = IntPtr.Zero;
                IntPtr scc = IntPtr.Zero;

                try
                {
                    _capFilter = BindDeviceFilterByIndex(deviceIndex);
                    if (_capFilter == null)
                        throw new InvalidOperationException("无法绑定选中的视频采集设备。");

                    capOutPin = FindVideoCapturePin(_capFilter);
                    if (capOutPin == null)
                        throw new InvalidOperationException("未找到设备的视频输出 Pin。");

                    var cfg = capOutPin as IAMStreamConfig;
                    if (cfg == null)
                        throw new InvalidOperationException("该采集设备不支持 IAMStreamConfig。");

                    int count, size;
                    CheckHr(cfg.GetNumberOfCapabilities(out count, out size), "获取设备格式列表失败");
                    if (capIndex < 0 || capIndex >= count)
                        throw new ArgumentOutOfRangeException("capIndex", "选中的格式索引超出设备能力范围。");

                    scc = Marshal.AllocCoTaskMem(size);
                    CheckHr(cfg.GetStreamCaps(capIndex, out selectedPmt, scc), "读取目标格式失败");
                    var mt = (AMMediaType)Marshal.PtrToStructure(selectedPmt, typeof(AMMediaType));
                    long avgTime;
                    if (!TryParseVideoFormat(mt, out _width, out _height, out avgTime))
                        throw new InvalidOperationException("无法解析目标视频分辨率。");
                    _subType = mt.subType;
                    _fourCC = SubTypeToFourCC(_subType);

                    // Apply exact format to capture pin
                    CheckHr(cfg.SetFormat(selectedPmt), "设置采集格式失败（请确认未被 OBS/其他程序占用）");

                    // Build zero-overhead direct graph: Capture -> SampleGrabber -> NullRenderer
                    _graph = (IGraphBuilder)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_FilterGraph));
                    _grabberFilter = (IBaseFilter)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_SampleGrabber));
                    _nullFilter = (IBaseFilter)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_NullRenderer));
                    _sampleGrabber = (ISampleGrabber)_grabberFilter;

                    CheckHr(_graph.AddFilter(_capFilter, "Capture"), "添加采集滤镜失败");
                    CheckHr(_graph.AddFilter(_grabberFilter, "SampleGrabber"), "添加采样滤镜失败");
                    CheckHr(_graph.AddFilter(_nullFilter, "NullRenderer"), "添加空渲染器失败");

                    var grabMt = new AMMediaType
                    {
                        majorType = MEDIATYPE_Video,
                        subType = _subType,
                        formatType = Guid.Empty
                    };
                    CheckHr(_sampleGrabber.SetMediaType(ref grabMt), "设置采样器媒体格式失败");
                    CheckHr(_sampleGrabber.SetBufferSamples(false), "SetBufferSamples 失败");
                    CheckHr(_sampleGrabber.SetOneShot(false), "SetOneShot 失败");

                    ResetStats();
                    _callback = new GrabberCallback(this);
                    CheckHr(_sampleGrabber.SetCallback(_callback, 1), "注册帧回调失败");

                    grabInPin = FindPinByDirection(_grabberFilter, 0);
                    grabOutPin = FindPinByDirection(_grabberFilter, 1);
                    nullInPin = FindPinByDirection(_nullFilter, 0);

                    int connHr = _graph.ConnectDirect(capOutPin, grabInPin, selectedPmt);
                    if (connHr < 0) connHr = _graph.ConnectDirect(capOutPin, grabInPin, IntPtr.Zero);
                    CheckHr(connHr, "直连采集端与采样器失败");
                    CheckHr(_graph.ConnectDirect(grabOutPin, nullInPin, IntPtr.Zero), "直连采样器与空渲染器失败");

                    // Query connected format to confirm exact actual negotiated dimensions
                    AMMediaType connMt;
                    if (_sampleGrabber.GetConnectedMediaType(out connMt) == 0)
                    {
                        try
                        {
                            int cw, ch;
                            long cAvg;
                            if (TryParseVideoFormat(connMt, out cw, out ch, out cAvg) && cw > 0 && ch > 0)
                            {
                                _width = cw;
                                _height = ch;
                                _subType = connMt.subType;
                                _fourCC = SubTypeToFourCC(_subType);
                            }
                        }
                        finally { FreeMediaTypeMembers(ref connMt); }
                    }

                    _mediaControl = (IMediaControl)_graph;
                    _startTick = Stopwatch.GetTimestamp();
                    _running = true;

                    int runHr = _mediaControl.Run();
                    if (runHr < 0)
                        CheckHr(runHr, "启动视频流失败");
                }
                catch
                {
                    _running = false;
                    StopInternal();
                    throw;
                }
                finally
                {
                    if (selectedPmt != IntPtr.Zero) DeleteMediaType(selectedPmt);
                    if (scc != IntPtr.Zero) Marshal.FreeCoTaskMem(scc);
                    ReleaseCom(capOutPin);
                    ReleaseCom(grabInPin);
                    ReleaseCom(grabOutPin);
                    ReleaseCom(nullInPin);
                }
            }
        }

        public void Stop()
        {
            _running = false;
            lock (_graphLock)
            {
                StopInternal();
            }
        }

        private void StopInternal()
        {
            try
            {
                if (_sampleGrabber != null)
                {
                    try { _sampleGrabber.SetCallback(null, 1); } catch { }
                }
                if (_mediaControl != null)
                {
                    try { _mediaControl.Stop(); } catch { }
                }
            }
            finally
            {
                _callback = null;
                if (_graph != null)
                {
                    if (_nullFilter != null) { try { _graph.RemoveFilter(_nullFilter); } catch { } }
                    if (_grabberFilter != null) { try { _graph.RemoveFilter(_grabberFilter); } catch { } }
                    if (_capFilter != null) { try { _graph.RemoveFilter(_capFilter); } catch { } }
                }
                _mediaControl = null;
                _sampleGrabber = null;
                ReleaseCom(_nullFilter); _nullFilter = null;
                ReleaseCom(_grabberFilter); _grabberFilter = null;
                ReleaseCom(_capFilter); _capFilter = null;
                ReleaseCom(_graph); _graph = null;
                // A frame staged while the preview page was hidden belongs to the old format.
                lock (_frameLock)
                {
                    _stagedRaw = null;
                    _stagedLen = 0;
                    _stagedSeq = _lastRenderedSeq = _lastStageTick = 0;
                }
            }
        }

        public void ResetStats()
        {
            lock (_statsLock)
            {
                Array.Clear(_ringMs, 0, _ringMs.Length);
                _ringHead = 0;
                _ringCount = 0;
                _totalFrames = 0;
                _slowFrames = 0;
                _startTick = Stopwatch.GetTimestamp();
                _lastFrameTick = 0;
                _minMs = double.MaxValue;
                _maxMs = 0;
            }
        }

        internal void OnBufferCallback(IntPtr pBuffer, int bufferLen)
        {
            if (!_running || pBuffer == IntPtr.Zero || bufferLen <= 0) return;

            long now = Stopwatch.GetTimestamp();
            RawFrameCallback hook = OnRawFrame;
            if (hook != null)
            {
                try { hook(pBuffer, bufferLen, _width, _height, _subType, now); }
                catch { }
            }
            lock (_statsLock)
            {
                _totalFrames++;
                if (_lastFrameTick != 0)
                {
                    double dtMs = (now - _lastFrameTick) * 1000.0 / Stopwatch.Frequency;
                    _ringMs[_ringHead] = dtMs;
                    _ringHead = (_ringHead + 1) % RingSize;
                    if (_ringCount < RingSize) _ringCount++;
                    if (dtMs < _minMs) _minMs = dtMs;
                    if (dtMs > _maxMs) _maxMs = dtMs;
                    if (dtMs > 8.5) _slowFrames++;
                }
                _lastFrameTick = now;
            }

            if (!BenchmarkOnly && (now - _lastStageTick >= _minPreviewTicks || _stagedSeq == 0))
            {
                if (Monitor.TryEnter(_frameLock))
                {
                    try
                    {
                        if (_stagedRaw == null || _stagedRaw.Length < bufferLen)
                            _stagedRaw = new byte[bufferLen];
                        Marshal.Copy(pBuffer, _stagedRaw, 0, bufferLen);
                        _stagedLen = bufferLen;
                        _stagedSeq++;
                        _lastStageTick = now;
                    }
                    finally
                    {
                        Monitor.Exit(_frameLock);
                    }
                }
            }
        }

        public CaptureStatsSnapshot GetStats()
        {
            var s = new CaptureStatsSnapshot
            {
                IsRunning = _running,
                Width = _width,
                Height = _height,
                FourCC = _fourCC
            };

            double[] ordered;
            lock (_statsLock)
            {
                s.TotalFrames = _totalFrames;
                s.SlowFrames = _slowFrames;
                s.ElapsedSeconds = _startTick > 0 ? (Stopwatch.GetTimestamp() - _startTick) / (double)Stopwatch.Frequency : 0;
                s.MinFrameMs = _minMs < double.MaxValue ? _minMs : 0;
                s.MaxFrameMs = _maxMs;

                int n = _ringCount;
                ordered = new double[n];
                int start = (n == RingSize) ? _ringHead : 0;
                for (int i = 0; i < n; i++)
                    ordered[i] = _ringMs[(start + i) % RingSize];
            }

            s.RecentIntervalsMs = ordered;
            if (ordered.Length > 0)
            {
                double sum = 0;
                for (int i = 0; i < ordered.Length; i++) sum += ordered[i];
                double avg = sum / ordered.Length;
                s.AvgFrameMs = avg;
                s.InstantFps = avg > 0.001 ? 1000.0 / avg : 0;

                double varSum = 0;
                for (int i = 0; i < ordered.Length; i++)
                {
                    double d = ordered[i] - avg;
                    varSum += d * d;
                }
                s.JitterMs = Math.Sqrt(varSum / ordered.Length);

                double[] sorted = (double[])ordered.Clone();
                Array.Sort(sorted);
                int p99Idx = Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * 0.99));
                s.P99FrameMs = sorted[p99Idx];
            }
            return s;
        }

        public Bitmap TryRenderLatestFrame()
        {
            if (BenchmarkOnly || _width <= 0 || _height <= 0) return null;

            byte[] rawCopy = null;
            int rawLen = 0;
            int w = _width, h = _height;
            Guid st = _subType;

            lock (_frameLock)
            {
                if (_stagedRaw == null || _stagedSeq == _lastRenderedSeq || _stagedLen <= 0)
                    return null;
                rawLen = _stagedLen;
                rawCopy = new byte[rawLen];
                Buffer.BlockCopy(_stagedRaw, 0, rawCopy, 0, rawLen);
                _lastRenderedSeq = _stagedSeq;
            }

            return ConvertRawToBitmap(rawCopy, rawLen, w, h, st);
        }

        private static readonly byte[] StandardMjpegDht = new byte[]
        {
            0xFF, 0xC4, 0x01, 0xA2,
            0x00, 0x00, 0x01, 0x05, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B,
            0x01, 0x00, 0x03, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B,
            0x10, 0x00, 0x02, 0x01, 0x03, 0x03, 0x02, 0x04, 0x03, 0x05, 0x05, 0x04, 0x04, 0x00, 0x00, 0x01, 0x7D,
            0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
            0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0,
            0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28,
            0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
            0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
            0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
            0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7,
            0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5,
            0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2,
            0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
            0xF9, 0xFA,
            0x11, 0x00, 0x02, 0x01, 0x02, 0x04, 0x04, 0x03, 0x04, 0x07, 0x05, 0x04, 0x04, 0x00, 0x01, 0x02, 0x77,
            0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
            0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0,
            0x15, 0x62, 0x72, 0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26,
            0x27, 0x28, 0x29, 0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
            0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
            0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
            0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5,
            0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3,
            0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA,
            0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
            0xF9, 0xFA
        };

        public static double SampleCenterLumaFromMjpeg(byte[] raw, int rawLen)
        {
            using (Bitmap bmp = DecodeMjpegFrame(raw, rawLen))
            {
                if (bmp == null || bmp.Width < 16 || bmp.Height < 16) return -1;
                int cx = bmp.Width / 2;
                int cy = bmp.Height / 2;
                int span = Math.Min(64, Math.Min(bmp.Width, bmp.Height) / 4);
                int step = Math.Max(1, span / 4);
                double sum = 0;
                int cnt = 0;
                for (int dy = -span; dy <= span; dy += step)
                {
                    for (int dx = -span; dx <= span; dx += step)
                    {
                        Color c = bmp.GetPixel(cx + dx, cy + dy);
                        sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
                        cnt++;
                    }
                }
                return cnt > 0 ? sum / cnt : -1;
            }
        }

        private static Bitmap DecodeMjpegFrame(byte[] raw, int rawLen)
        {
            if (raw == null || rawLen < 4 || raw[0] != 0xFF || raw[1] != 0xD8) return null;
            bool hasDht = false;
            int sosPos = -1;
            int pos = 2;
            while (pos + 4 <= rawLen)
            {
                if (raw[pos] != 0xFF) { pos++; continue; }
                while (pos + 1 < rawLen && raw[pos + 1] == 0xFF) pos++;
                if (pos + 2 > rawLen) break;
                byte marker = raw[pos + 1];
                if (marker == 0xC4) { hasDht = true; break; }
                if (marker == 0xDA) { sosPos = pos; break; }
                if (marker == 0xD8 || marker == 0xD9 || marker == 0x00 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    pos += 2;
                    continue;
                }
                if (pos + 4 > rawLen) break;
                int segLen = (raw[pos + 2] << 8) | raw[pos + 3];
                if (segLen < 2) break;
                pos += 2 + segLen;
            }

            try
            {
                MemoryStream ms;
                if (!hasDht && sosPos > 2)
                {
                    ms = new MemoryStream(rawLen + StandardMjpegDht.Length);
                    ms.Write(raw, 0, sosPos);
                    ms.Write(StandardMjpegDht, 0, StandardMjpegDht.Length);
                    ms.Write(raw, sosPos, rawLen - sosPos);
                    ms.Position = 0;
                }
                else
                {
                    ms = new MemoryStream(raw, 0, rawLen, false);
                }
                using (ms)
                using (Image img = Image.FromStream(ms, false, false))
                {
                    return new Bitmap(img);
                }
            }
            catch
            {
                return null;
            }
        }

        private static unsafe Bitmap ConvertRawToBitmap(byte[] raw, int rawLen, int w, int h, Guid subType)
        {
            if (subType == MEDIASUBTYPE_MJPG)
            {
                return DecodeMjpegFrame(raw, rawLen);
            }
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var rect = new Rectangle(0, 0, w, h);
            BitmapData bd = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                byte* dstBase = (byte*)bd.Scan0.ToPointer();
                int dstStride = bd.Stride;

                fixed (byte* src = raw)
                {
                    if (subType == MEDIASUBTYPE_NV12 && rawLen >= w * h * 3 / 2)
                    {
                        byte* yPlane = src;
                        byte* uvPlane = src + (w * h);
                        for (int y = 0; y < h; y++)
                        {
                            byte* yRow = yPlane + y * w;
                            byte* uvRow = uvPlane + (y >> 1) * w;
                            byte* dstRow = dstBase + y * dstStride;
                            for (int x = 0; x < w; x++)
                            {
                                int uvOff = x & ~1;
                                int Y = yRow[x];
                                int U = uvRow[uvOff] - 128;
                                int V = uvRow[uvOff + 1] - 128;

                                // Full-range BT.709 integer coefficients (verified Y=[0..255] on MS2133)
                                int C = Y << 8;
                                int r = (C + 403 * V + 128) >> 8;
                                int g = (C - 48 * U - 120 * V + 128) >> 8;
                                int b = (C + 475 * U + 128) >> 8;

                                dstRow[0] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                                dstRow[1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                                dstRow[2] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
                                dstRow[3] = 255;
                                dstRow += 4;
                            }
                        }
                    }
                    else if (subType == MEDIASUBTYPE_YUY2 && rawLen >= w * h * 2)
                    {
                        for (int y = 0; y < h; y++)
                        {
                            byte* sRow = src + y * w * 2;
                            byte* dRow = dstBase + y * dstStride;
                            for (int x = 0; x < w; x += 2)
                            {
                                int y0 = sRow[0];
                                int u  = sRow[1] - 128;
                                int y1 = sRow[2];
                                int v  = sRow[3] - 128;
                                sRow += 4;

                                int c0 = y0 << 8;
                                int r0 = (c0 + 403 * v + 128) >> 8;
                                int g0 = (c0 - 48 * u - 120 * v + 128) >> 8;
                                int b0 = (c0 + 475 * u + 128) >> 8;
                                dRow[0] = (byte)(b0 < 0 ? 0 : (b0 > 255 ? 255 : b0));
                                dRow[1] = (byte)(g0 < 0 ? 0 : (g0 > 255 ? 255 : g0));
                                dRow[2] = (byte)(r0 < 0 ? 0 : (r0 > 255 ? 255 : r0));
                                dRow[3] = 255;

                                int c1 = y1 << 8;
                                int r1 = (c1 + 403 * v + 128) >> 8;
                                int g1 = (c1 - 48 * u - 120 * v + 128) >> 8;
                                int b1 = (c1 + 475 * u + 128) >> 8;
                                dRow[4] = (byte)(b1 < 0 ? 0 : (b1 > 255 ? 255 : b1));
                                dRow[5] = (byte)(g1 < 0 ? 0 : (g1 > 255 ? 255 : g1));
                                dRow[6] = (byte)(r1 < 0 ? 0 : (r1 > 255 ? 255 : r1));
                                dRow[7] = 255;
                                dRow += 8;
                            }
                        }
                    }
                    else if (subType == MEDIASUBTYPE_RGB24 && rawLen >= w * h * 3)
                    {
                        // UVC RGB24 from MS2133 / usbvideo.sys arrives top-down
                        int srcStride = ((w * 3) + 3) & ~3;
                        if (srcStride * h > rawLen) srcStride = w * 3;
                        for (int y = 0; y < h; y++)
                        {
                            byte* sRow = src + y * srcStride;
                            byte* dRow = dstBase + y * dstStride;
                            for (int x = 0; x < w; x++)
                            {
                                dRow[0] = sRow[0];
                                dRow[1] = sRow[1];
                                dRow[2] = sRow[2];
                                dRow[3] = 255;
                                sRow += 3;
                                dRow += 4;
                            }
                        }
                    }
                    else if ((subType == MEDIASUBTYPE_RGB32 || subType == MEDIASUBTYPE_ARGB32) && rawLen >= w * h * 4)
                    {
                        int srcStride = w * 4;
                        for (int y = 0; y < h; y++)
                        {
                            int* sRow = (int*)(src + y * srcStride);
                            int* dRow = (int*)(dstBase + y * dstStride);
                            for (int x = 0; x < w; x++) dRow[x] = sRow[x];
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return bmp;
        }

        public void Dispose()
        {
            Stop();
        }

        // === Helpers ===
        private static IBaseFilter BindDeviceFilterByIndex(int targetIndex)
        {
            ICreateDevEnum devEnum = null;
            IEnumMoniker enumMon = null;
            try
            {
                devEnum = (ICreateDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_SystemDeviceEnum));
                Guid cat = CLSID_VideoInputDeviceCategory;
                if (devEnum.CreateClassEnumerator(ref cat, out enumMon, 0) != 0 || enumMon == null)
                    return null;

                IMoniker[] monikers = new IMoniker[1];
                int idx = 0;
                while (enumMon.Next(1, monikers, IntPtr.Zero) == 0 && monikers[0] != null)
                {
                    IMoniker mon = monikers[0];
                    monikers[0] = null;
                    try
                    {
                        if (idx == targetIndex)
                        {
                            Guid bfGuid = typeof(IBaseFilter).GUID;
                            object filterObj;
                            mon.BindToObject(null, null, ref bfGuid, out filterObj);
                            return filterObj as IBaseFilter;
                        }
                    }
                    finally { ReleaseCom(mon); }
                    idx++;
                }
            }
            finally
            {
                ReleaseCom(enumMon);
                ReleaseCom(devEnum);
            }
            return null;
        }

        private static IPin FindVideoCapturePin(IBaseFilter filter)
        {
            IEnumPins enumPins = null;
            try
            {
                if (filter.EnumPins(out enumPins) != 0 || enumPins == null) return null;
                IPin[] pins = new IPin[1];
                IPin fallback = null;
                while (enumPins.Next(1, pins, IntPtr.Zero) == 0 && pins[0] != null)
                {
                    IPin pin = pins[0];
                    pins[0] = null;
                    int dir;
                    if (pin.QueryDirection(out dir) == 0 && dir == 1) // Output
                    {
                        var cfg = pin as IAMStreamConfig;
                        if (cfg != null)
                        {
                            int count, size;
                            if (cfg.GetNumberOfCapabilities(out count, out size) == 0 && count > 0)
                            {
                                IntPtr scc = Marshal.AllocCoTaskMem(size);
                                IntPtr pmt = IntPtr.Zero;
                                bool isVideo = false;
                                try
                                {
                                    if (cfg.GetStreamCaps(0, out pmt, scc) == 0 && pmt != IntPtr.Zero)
                                    {
                                        var mt = (AMMediaType)Marshal.PtrToStructure(pmt, typeof(AMMediaType));
                                        isVideo = (mt.majorType == MEDIATYPE_Video);
                                    }
                                }
                                finally
                                {
                                    if (pmt != IntPtr.Zero) DeleteMediaType(pmt);
                                    Marshal.FreeCoTaskMem(scc);
                                }
                                if (isVideo)
                                {
                                    ReleaseCom(fallback);
                                    return pin;
                                }
                            }
                        }
                        if (fallback == null) fallback = pin;
                        else ReleaseCom(pin);
                    }
                    else
                    {
                        ReleaseCom(pin);
                    }
                }
                return fallback;
            }
            finally { ReleaseCom(enumPins); }
        }

        private static IPin FindPinByDirection(IBaseFilter filter, int targetDir)
        {
            IEnumPins enumPins = null;
            try
            {
                if (filter.EnumPins(out enumPins) != 0 || enumPins == null) return null;
                IPin[] pins = new IPin[1];
                while (enumPins.Next(1, pins, IntPtr.Zero) == 0 && pins[0] != null)
                {
                    IPin pin = pins[0];
                    pins[0] = null;
                    int dir;
                    if (pin.QueryDirection(out dir) == 0 && dir == targetDir)
                        return pin;
                    ReleaseCom(pin);
                }
            }
            finally { ReleaseCom(enumPins); }
            return null;
        }

        private static bool TryParseVideoFormat(AMMediaType mt, out int width, out int height, out long avgTimePerFrame)
        {
            width = 0; height = 0; avgTimePerFrame = 0;
            if (mt.formatPtr == IntPtr.Zero) return false;
            if (mt.formatType == FORMAT_VideoInfo && mt.formatSize >= 88)
            {
                avgTimePerFrame = Marshal.ReadInt64(mt.formatPtr, 40);
                width = Marshal.ReadInt32(mt.formatPtr, 52);
                height = Math.Abs(Marshal.ReadInt32(mt.formatPtr, 56));
                return true;
            }
            if (mt.formatType == FORMAT_VideoInfo2 && mt.formatSize >= 112)
            {
                avgTimePerFrame = Marshal.ReadInt64(mt.formatPtr, 40);
                width = Marshal.ReadInt32(mt.formatPtr, 76);
                height = Math.Abs(Marshal.ReadInt32(mt.formatPtr, 80));
                return true;
            }
            return false;
        }

        private static string SubTypeToFourCC(Guid g)
        {
            if (g == MEDIASUBTYPE_NV12) return "NV12";
            if (g == MEDIASUBTYPE_YUY2) return "YUY2";
            if (g == MEDIASUBTYPE_RGB24) return "RGB24";
            if (g == MEDIASUBTYPE_RGB32) return "RGB32";
            if (g == MEDIASUBTYPE_ARGB32) return "ARGB32";
            byte[] b = g.ToByteArray();
            if (b[0] >= 0x20 && b[0] <= 0x7e && b[1] >= 0x20 && b[1] <= 0x7e &&
                b[2] >= 0x20 && b[2] <= 0x7e && b[3] >= 0x20 && b[3] <= 0x7e)
                return new string(new[] { (char)b[0], (char)b[1], (char)b[2], (char)b[3] });
            return g.ToString().Substring(0, 8).ToUpperInvariant();
        }

        private static string ReadBagString(IPropertyBag bag, string propName)
        {
            if (bag == null) return null;
            try
            {
                object val;
                if (bag.Read(propName, out val, IntPtr.Zero) == 0 && val != null)
                    return val.ToString();
            }
            catch { }
            return null;
        }

        private static void CheckHr(int hr, string context)
        {
            if (hr < 0)
                throw new COMException(string.Format("{0} (HRESULT=0x{1:X8})", context, hr), hr);
        }

        private static void FreeMediaTypeMembers(ref AMMediaType mt)
        {
            if (mt.formatSize != 0 && mt.formatPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(mt.formatPtr);
                mt.formatPtr = IntPtr.Zero;
                mt.formatSize = 0;
            }
            if (mt.unkPtr != IntPtr.Zero)
            {
                Marshal.Release(mt.unkPtr);
                mt.unkPtr = IntPtr.Zero;
            }
        }

        private static void DeleteMediaType(IntPtr pmt)
        {
            if (pmt == IntPtr.Zero) return;
            var mt = (AMMediaType)Marshal.PtrToStructure(pmt, typeof(AMMediaType));
            FreeMediaTypeMembers(ref mt);
            Marshal.FreeCoTaskMem(pmt);
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        // === Callback Class ===
        private sealed class GrabberCallback : ISampleGrabberCB
        {
            private readonly CapturePreviewEngine _owner;
            public GrabberCallback(CapturePreviewEngine owner) { _owner = owner; }
            public int SampleCB(double sampleTime, IntPtr pSample) { return 0; }
            public int BufferCB(double sampleTime, IntPtr pBuffer, int bufferLen)
            {
                _owner.OnBufferCallback(pBuffer, bufferLen);
                return 0;
            }
        }

        // === COM Interop Definitions ===
        [StructLayout(LayoutKind.Sequential)]
        private struct AMMediaType
        {
            public Guid majorType;
            public Guid subType;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fixedSizeSamples;
            [MarshalAs(UnmanagedType.Bool)]
            public bool temporalCompression;
            public int sampleSize;
            public Guid formatType;
            public IntPtr unkPtr;
            public int formatSize;
            public IntPtr formatPtr;
        }

        [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICreateDevEnum
        {
            [PreserveSig]
            int CreateClassEnumerator([In] ref Guid pType, [Out] out IEnumMoniker ppEnumMoniker, [In] int dwFlags);
        }

        [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyBag
        {
            [PreserveSig]
            int Read([In, MarshalAs(UnmanagedType.LPWStr)] string pszPropName, [Out, MarshalAs(UnmanagedType.Struct)] out object pVar, IntPtr pErrorLog);
            [PreserveSig]
            int Write([In, MarshalAs(UnmanagedType.LPWStr)] string pszPropName, [In, MarshalAs(UnmanagedType.Struct)] ref object pVar);
        }

        [ComImport, Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IBaseFilter
        {
            [PreserveSig] int GetClassID(out Guid pClassID);
            [PreserveSig] int Stop();
            [PreserveSig] int Pause();
            [PreserveSig] int Run(long tStart);
            [PreserveSig] int GetState(int dwMilliSecsTimeout, out int filtState);
            [PreserveSig] int SetSyncSource(IntPtr pClock);
            [PreserveSig] int GetSyncSource(out IntPtr pClock);
            [PreserveSig] int EnumPins(out IEnumPins ppEnum);
            [PreserveSig] int FindPin([MarshalAs(UnmanagedType.LPWStr)] string Id, out IPin ppPin);
            [PreserveSig] int QueryFilterInfo(IntPtr pInfo);
            [PreserveSig] int JoinFilterGraph(IGraphBuilder pGraph, [MarshalAs(UnmanagedType.LPWStr)] string pName);
            [PreserveSig] int QueryVendorInfo([MarshalAs(UnmanagedType.LPWStr)] out string pVendorInfo);
        }

        [ComImport, Guid("56A86892-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumPins
        {
            [PreserveSig] int Next(int cPins, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IPin[] ppPins, IntPtr pcFetched);
            [PreserveSig] int Skip(int cPins);
            [PreserveSig] int Reset();
            [PreserveSig] int Clone(out IEnumPins ppEnum);
        }

        [ComImport, Guid("56A86891-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPin
        {
            [PreserveSig] int Connect(IPin pReceivePin, IntPtr pmt);
            [PreserveSig] int ReceiveConnection(IPin pReceivePin, IntPtr pmt);
            [PreserveSig] int Disconnect();
            [PreserveSig] int ConnectedTo(out IPin ppPin);
            [PreserveSig] int ConnectionMediaType(out AMMediaType pmt);
            [PreserveSig] int QueryPinInfo(IntPtr pInfo);
            [PreserveSig] int QueryDirection(out int pPinDir);
            [PreserveSig] int QueryId([MarshalAs(UnmanagedType.LPWStr)] out string Id);
            [PreserveSig] int QueryAccept(IntPtr pmt);
            [PreserveSig] int EnumMediaTypes(out IntPtr ppEnum);
            [PreserveSig] int QueryInternalConnections(IntPtr apPin, ref int nPin);
            [PreserveSig] int EndOfStream();
            [PreserveSig] int BeginFlush();
            [PreserveSig] int EndFlush();
            [PreserveSig] int NewSegment(long tStart, long tStop, double dRate);
        }

        [ComImport, Guid("56A868A9-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IGraphBuilder
        {
            [PreserveSig] int AddFilter(IBaseFilter pFilter, [MarshalAs(UnmanagedType.LPWStr)] string pName);
            [PreserveSig] int RemoveFilter(IBaseFilter pFilter);
            [PreserveSig] int EnumFilters(out IntPtr ppEnum);
            [PreserveSig] int FindFilterByName([MarshalAs(UnmanagedType.LPWStr)] string pName, out IBaseFilter ppFilter);
            [PreserveSig] int ConnectDirect(IPin ppinOut, IPin ppinIn, IntPtr pmt);
            [PreserveSig] int Reconnect(IPin ppin);
            [PreserveSig] int Disconnect(IPin ppin);
            [PreserveSig] int SetDefaultSyncSource();
            [PreserveSig] int Connect(IPin ppinOut, IPin ppinIn);
            [PreserveSig] int Render(IPin ppinOut);
            [PreserveSig] int RenderFile([MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFile, [MarshalAs(UnmanagedType.LPWStr)] string lpcwstrPlayList);
            [PreserveSig] int AddSourceFilter([MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFileName, [MarshalAs(UnmanagedType.LPWStr)] string lpcwstrFilterName, out IBaseFilter ppFilter);
            [PreserveSig] int SetLogFile(IntPtr hFile);
            [PreserveSig] int Abort();
            [PreserveSig] int ShouldOperationContinue();
        }

        [ComImport, Guid("56A868B1-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IMediaControl
        {
            [PreserveSig] int Run();
            [PreserveSig] int Pause();
            [PreserveSig] int Stop();
            [PreserveSig] int GetState(int msTimeout, out int pfs);
            [PreserveSig] int RenderFile([MarshalAs(UnmanagedType.BStr)] string strFilename);
            [PreserveSig] int AddSourceFilter([MarshalAs(UnmanagedType.BStr)] string strFilename, [MarshalAs(UnmanagedType.IDispatch)] out object ppUnk);
            [PreserveSig] int get_FilterCollection([MarshalAs(UnmanagedType.IDispatch)] out object ppUnk);
            [PreserveSig] int get_RegFilterCollection([MarshalAs(UnmanagedType.IDispatch)] out object ppUnk);
            [PreserveSig] int StopWhenReady();
        }

        [ComImport, Guid("C6E13340-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAMStreamConfig
        {
            [PreserveSig] int SetFormat(IntPtr pmt);
            [PreserveSig] int GetFormat(out IntPtr pmt);
            [PreserveSig] int GetNumberOfCapabilities(out int piCount, out int piSize);
            [PreserveSig] int GetStreamCaps(int iIndex, out IntPtr pmt, IntPtr pSCC);
        }

        [ComImport, Guid("6B652FFF-11FE-4FCE-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISampleGrabber
        {
            [PreserveSig] int SetOneShot([MarshalAs(UnmanagedType.Bool)] bool OneShot);
            [PreserveSig] int SetMediaType([In] ref AMMediaType pmt);
            [PreserveSig] int GetConnectedMediaType([Out] out AMMediaType pmt);
            [PreserveSig] int SetBufferSamples([MarshalAs(UnmanagedType.Bool)] bool BufferSamples);
            [PreserveSig] int GetCurrentBuffer(ref int pBufferSize, IntPtr pBuffer);
            [PreserveSig] int GetCurrentSample(out IntPtr ppSample);
            [PreserveSig] int SetCallback(ISampleGrabberCB pCallback, int WhichMethodToCallback);
        }

        [ComImport, Guid("0579154A-2B53-4994-B0D0-E773148EFF85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISampleGrabberCB
        {
            [PreserveSig] int SampleCB(double SampleTime, IntPtr pSample);
            [PreserveSig] int BufferCB(double SampleTime, IntPtr pBuffer, int BufferLen);
        }
    }
}
