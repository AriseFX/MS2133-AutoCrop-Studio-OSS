using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MS2133Studio
{
    /// <summary>
    /// Reusable 0.1ms E2E Latency & 10s Zero-Streak Benchmark Control.
    /// Embedded as a workspace in MainForm and also hosted standalone by LatencyBenchForm (--latency-bench).
    /// </summary>
    public sealed class LatencyBenchControl : UserControl
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        private static int S(int px) { return Theme.S(px); }
        private static Size Sz(int w, int h) { return Theme.Sz(w, h); }
        private static Point Pt(int x, int y) { return Theme.Pt(x, y); }
        private static Padding Pad(int all) { return Theme.Pad(all); }
        private static Padding Pad(int l, int t, int r, int b) { return Theme.Pad(l, t, r, b); }

        private readonly CapturePreviewEngine _engine = new CapturePreviewEngine();
        private int _initDeviceIdx = -1;
        private int _initFormatIdx = -1;
        private bool _initialized;
        private List<CaptureDeviceItem> _devices = new List<CaptureDeviceItem>();
        private List<CaptureFormatItem> _formats = new List<CaptureFormatItem>();

        private ModernComboBox _cboScreen;
        private ModernComboBox _cboDevice;
        private ModernComboBox _cboFormat;
        private ModernComboBox _cboTrials;
        private FluentToggleSwitch _chkFullScreenPatch;
        private ModernButton _btnRunLatency;
        private ModernButton _btnRunStreak;
        private ModernButton _btnStop;
        private ModernButton _btnCopy;
        private FluentProgressBar _prog;
        private Label _lblState;
        private LatencyHistogram _histogram;
        private StudioReport _txtReport;

        private Label _lblKpiAvg, _lblKpiAvgSub;
        private Label _lblKpiSpan, _lblKpiSpanSub;
        private Label _lblKpiStreak, _lblKpiStreakSub;
        private Label _lblKpiLeft, _lblKpiLeftSub;

        private volatile bool _running;
        private volatile bool _stopRequested;
        private volatile bool _useFullScreenPatch;
        private FlashPatchForm _patchForm;

        // Shared callback measurement state
        private readonly object _measLock = new object();
        private int _armMode; // 0=idle, 1=wait white (>=175), 2=wait black (<=80), 3=streak audit
        private long _t0Tick;
        private ManualResetEventSlim _hitEvent = new ManualResetEventSlim(false);
        private double _lastHitMs;
        private double _lastLuma;
        private byte[] _mjpgScratch;

        // Streak & left-edge health counters
        private long _streakCheckedFrames;
        private long _streakBadFrames;
        private int _maxStreakRunPx;
        private long _leftEdgeBadFrames;
        private int _streakExpectedLuma;

        public bool IsRunning { get { return _running; } }

        private sealed class FlashPatchForm : Form
        {
            public FlashPatchForm(Rectangle bounds)
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                DoubleBuffered = false;
            }

            public void SetSolidColor(Color c)
            {
                BackColor = c;
                Invalidate();
                Update();
            }
        }

        public LatencyBenchControl()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontBody;
            DoubleBuffered = true;

            BuildUi();
            SetControlsBusy(false);
        }

        public void InitializeDevices(int preferredDeviceIdx, int preferredFormatIdx)
        {
            if (_running) return;
            _initDeviceIdx = preferredDeviceIdx;
            _initFormatIdx = preferredFormatIdx;
            PopulateScreens();
            PopulateDevices();
            SetControlsBusy(false);
            _lblState.Text = _devices.Count == 0 ? "未检测到视频源。连接采集卡后刷新视频源。" :
                "选择 HDMI IN 对应的输出屏幕与采集格式。测试期间屏幕会交替显示黑白色块。";
            _initialized = true;
        }

        public void EnsureInitialized(int preferredDeviceIdx, int preferredFormatIdx)
        {
            if (!_initialized)
            {
                InitializeDevices(preferredDeviceIdx, preferredFormatIdx);
                return;
            }
            if (!_running && preferredDeviceIdx >= 0 && preferredDeviceIdx < _devices.Count)
            {
                _initDeviceIdx = preferredDeviceIdx;
                _initFormatIdx = preferredFormatIdx;
                if (_cboDevice.SelectedIndex != preferredDeviceIdx)
                    _cboDevice.SelectedIndex = preferredDeviceIdx;
                else if (preferredFormatIdx >= 0 && preferredFormatIdx < _cboFormat.Items.Count)
                    _cboFormat.SelectedIndex = preferredFormatIdx;
            }
        }

        public void StopIfRunning()
        {
            _stopRequested = true;
            StopAll();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stopRequested = true;
                StopAll();
                _engine.Dispose();
                _hitEvent.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildUi()
        {
            // Header
            var hdr = new Panel { Dock = DockStyle.Top, Height = S(42), BackColor = Theme.BgWindow };
            var hdrLeft = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Color.Transparent, Padding = Pad(0) };
            var lblTitle = new Label
            {
                Text = "测试设置",
                Font = Theme.FontH2,
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Margin = Pad(0, 6, 10, 0)
            };
            var pillLab = new StatusPill { Size = Sz(232, 26), BackColor = Theme.BgWindow, Margin = Pad(0, 4, 0, 0) };
            pillLab.SetBadge("DWM 垂直同步 → 视频帧回调", Theme.Accent);
            hdrLeft.Controls.Add(lblTitle);
            hdrLeft.Controls.Add(pillLab);

            _btnCopy = new ModernButton
            {
                Text = "复制报告",
                Variant = ButtonVariant.Secondary,
                Font = Theme.FontBodyB,
                Size = Sz(84, 30),
                Dock = DockStyle.Right
            };
            _btnCopy.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_txtReport.Text))
                {
                    try
                    {
                        Clipboard.SetText(_txtReport.Text);
                        _lblState.Text = "✓ 已复制测速报告到剪贴板";
                    }
                    catch (Exception ex) { _lblState.Text = "复制失败 · " + ex.Message; }
                }
            };
            var hdrBtnWrap = new Panel { Dock = DockStyle.Right, Width = S(92), Padding = Pad(0, 4, 0, 8), BackColor = Theme.BgWindow };
            hdrBtnWrap.Controls.Add(_btnCopy);
            hdr.Controls.Add(hdrLeft);
            hdr.Controls.Add(hdrBtnWrap);

            // Config Card
            var cfgWrap = new Panel { Dock = DockStyle.Top, Height = S(118), Padding = Pad(0, 2, 0, 8), BackColor = Theme.BgWindow };
            var cfgCard = new ModernCard { Dock = DockStyle.Fill, Padding = Pad(12, 8, 12, 8) };

            var grid = new TableLayoutPanel { Dock = DockStyle.Top, Height = S(58), ColumnCount = 4, RowCount = 2, BackColor = Color.Transparent };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            grid.Controls.Add(new Label { Text = "输出屏幕", ForeColor = Theme.TextSecondary, Font = Theme.FontSmall, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            _cboScreen = new ModernComboBox { Dock = DockStyle.Fill, Margin = Pad(0, 1, 10, 1) };
            grid.Controls.Add(_cboScreen, 1, 0);

            grid.Controls.Add(new Label { Text = "采样本数", ForeColor = Theme.TextSecondary, Font = Theme.FontSmall, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 2, 0);
            _cboTrials = new ModernComboBox { Dock = DockStyle.Fill, Margin = Pad(0, 1, 0, 1) };
            _cboTrials.Items.AddRange(new object[] { "40 次 (快速)", "80 次 (推荐)", "120 次 (精确)", "200 次 (长测)" });
            _cboTrials.SelectedIndex = 1;
            grid.Controls.Add(_cboTrials, 3, 0);

            grid.Controls.Add(new Label { Text = "采集设备", ForeColor = Theme.TextSecondary, Font = Theme.FontSmall, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
            _cboDevice = new ModernComboBox { Dock = DockStyle.Fill, Margin = Pad(0, 1, 10, 1) };
            _cboDevice.SelectedIndexChanged += (s, e) => PopulateFormats();
            grid.Controls.Add(_cboDevice, 1, 1);

            grid.Controls.Add(new Label { Text = "目标格式", ForeColor = Theme.TextSecondary, Font = Theme.FontSmall, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 2, 1);
            _cboFormat = new ModernComboBox { Dock = DockStyle.Fill, Margin = Pad(0, 1, 0, 1) };
            _cboFormat.SelectedIndexChanged += delegate { SetControlsBusy(_running); };
            grid.Controls.Add(_cboFormat, 3, 1);

            var btnRow = new Panel { Dock = DockStyle.Bottom, Height = S(34), BackColor = Color.Transparent, Padding = Pad(0, 4, 0, 0) };
            var leftBtns = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, BackColor = Color.Transparent, WrapContents = false, Padding = Pad(0) };

            _btnRunLatency = new ModernButton { Text = "开始端到端延迟测速", Variant = ButtonVariant.Primary, Font = Theme.FontBodyB, Size = Sz(148, 30), Margin = Pad(0, 0, 8, 0) };
            _btnRunLatency.Click += async (s, e) => await RunLatencyBenchAsync();

            _btnRunStreak = new ModernButton { Text = "10s 零横线压测", Variant = ButtonVariant.Secondary, Font = Theme.FontBodyB, Size = Sz(126, 30), Margin = Pad(0, 0, 8, 0) };
            _btnRunStreak.Click += async (s, e) => await RunStreakBenchAsync();

            _btnStop = new ModernButton { Text = "停止", Variant = ButtonVariant.Danger, Font = Theme.FontBodyB, Size = Sz(62, 30), Margin = Pad(0), Enabled = false };
            _btnStop.Click += (s, e) => { _stopRequested = true; };

            leftBtns.Controls.AddRange(new Control[] { _btnRunLatency, _btnRunStreak, _btnStop });

            _chkFullScreenPatch = new FluentToggleSwitch
            {
                Text = "全屏闪块",
                LabelOnLeft = true,
                Checked = false,
                ForeColor = Theme.TextSecondary,
                Font = Theme.FontSmall,
                Size = Sz(104, 24),
                Dock = DockStyle.Right
            };

            btnRow.Controls.Add(leftBtns);
            btnRow.Controls.Add(_chkFullScreenPatch);
            cfgCard.Controls.Add(btnRow);
            cfgCard.Controls.Add(grid);
            cfgWrap.Controls.Add(cfgCard);

            // 4 KPI Summary Tiles
            var kpiGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = S(86),
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Theme.BgWindow,
                Padding = Pad(0, 0, 0, 8)
            };
            kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            kpiGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            kpiGrid.Controls.Add(CreateKpiTile("平均延迟 Avg", "-- ms", "P50: -- ms", out _lblKpiAvg, out _lblKpiAvgSub, true), 0, 0);
            kpiGrid.Controls.Add(CreateKpiTile("极值 Min / P99", "-- / -- ms", "Span: -- ms", out _lblKpiSpan, out _lblKpiSpanSub, true), 1, 0);
            kpiGrid.Controls.Add(CreateKpiTile("10s 横线异常", "-- 帧", "maxRun = -- px", out _lblKpiStreak, out _lblKpiStreakSub, true), 2, 0);
            kpiGrid.Controls.Add(CreateKpiTile("左边缘欠载", "-- 帧", "x=0..24 检测", out _lblKpiLeft, out _lblKpiLeftSub, false), 3, 0);

            // Progress Strip
            var progWrap = new Panel { Dock = DockStyle.Top, Height = S(34), Padding = Pad(0, 0, 0, 8), BackColor = Theme.BgWindow };
            _lblState = new Label
            {
                Text = "选择 HDMI IN 对应的输出屏幕与采集格式。测试期间屏幕会交替显示黑白色块。",
                Font = Theme.FontSmall,
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Top,
                Height = S(18),
                AutoEllipsis = true
            };
            _prog = new FluentProgressBar { Dock = DockStyle.Bottom, Height = S(6), Minimum = 0, Maximum = 100, Value = 0 };
            progWrap.Controls.Add(_lblState);
            progWrap.Controls.Add(_prog);

            // Bottom Split: Left Histogram (44%) + Right Report (56%)
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.BgWindow };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44f));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56f));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var histWrap = new Panel { Dock = DockStyle.Fill, Padding = Pad(0, 0, 8, 0), BackColor = Theme.BgWindow };
            var histCard = new ModernCard { Dock = DockStyle.Fill, Padding = Pad(12, 8, 12, 10) };
            var histHdr = new Label
            {
                Text = "端到端延迟分布",
                Font = Theme.FontBodyB,
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Top,
                Height = S(22)
            };
            _histogram = new LatencyHistogram { Dock = DockStyle.Fill };
            histCard.Controls.Add(_histogram);
            histCard.Controls.Add(histHdr);
            histWrap.Controls.Add(histCard);

            var repCard = new ModernCard { Dock = DockStyle.Fill, Padding = Pad(12, 8, 12, 10) };
            var repHdr = new Label
            {
                Text = "测试报告",
                Font = Theme.FontBodyB,
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Top,
                Height = S(22)
            };
            _txtReport = new StudioReport
            {
                Text =
                    "开始前请确认\r\n\r\n" +
                    "1. 确保待测屏幕的 HDMI 信号已接入 MS2133 采集卡。\r\n" +
                    "2. 优先选「NV12 640×640 @ 240fps」避免 MJPG 解码干扰。\r\n" +
                    "3. 点击「开始端到端延迟测速」后，屏幕中心将出现黑白翻转块，\r\n" +
                    "   测速期间请勿遮挡。\r\n" +
                    "4. 重点观察：\r\n" +
                    "   - Avg / P50 / Min / P99 / Max (0.1 ms 精度)\r\n" +
                    "   - Span = Max - Min（评估输出锁相双缓冲等待空间）\r\n" +
                    "   - 10s 零横线压测：统计异常横线与左边缘欠载。\r\n"
            };
            repCard.Controls.Add(new ReportViewport(_txtReport) { Dock = DockStyle.Fill });
            repCard.Controls.Add(repHdr);

            split.Controls.Add(histWrap, 0, 0);
            split.Controls.Add(repCard, 1, 0);

            Controls.Add(split);
            Controls.Add(progWrap);
            Controls.Add(kpiGrid);
            Controls.Add(cfgWrap);
            Controls.Add(hdr);
        }

        private Panel CreateKpiTile(string title, string val, string sub, out Label valLbl, out Label subLbl, bool rightGap)
        {
            var wrap = new Panel { Dock = DockStyle.Fill, Margin = Pad(0), Padding = Pad(0, 0, rightGap ? 8 : 0, 0), BackColor = Theme.BgWindow };
            var card = new ModernCard { Dock = DockStyle.Fill, Size = Sz(180, 74) };
            var lblT = new Label { Text = title, Font = Theme.FontSmall, ForeColor = Theme.TextSecondary, Location = Pt(12, 7), AutoSize = true };
            valLbl = new Label { Text = val, Font = new Font("Segoe UI", 13.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, Location = Pt(10, 24), Size = new Size(card.Width - S(20), S(25)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            subLbl = new Label { Text = sub, Font = Theme.FontSmall, ForeColor = Theme.TextMuted, Location = Pt(12, 51), Size = new Size(card.Width - S(24), S(17)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            card.Controls.AddRange(new Control[] { lblT, valLbl, subLbl });
            wrap.Controls.Add(card);
            return wrap;
        }

        public void ApplyDemoSummary(double[] samples, double avgMs, double p50Ms, double minMs, double p99Ms, double spanMs, long checkedFrames, long badFrames, long leftBadFrames, string reportText)
        {
            _initialized = true;
            _cboScreen.Items.Clear();
            _cboScreen.Items.Add("屏幕 1: 1920×1080 (0,0) [主屏]");
            _cboScreen.SelectedIndex = 0;

            _cboDevice.Items.Clear();
            _cboDevice.Items.Add("MS2133  [电竞采集卡]");
            _cboDevice.SelectedIndex = 0;

            _cboFormat.Items.Clear();
            _cboFormat.Items.Add("640×640  NV12  @ 240 fps");
            _cboFormat.SelectedIndex = 0;

            _lblKpiAvg.Text = string.Format("{0:0.0} ms", avgMs);
            _lblKpiAvgSub.Text = string.Format("中位数 P50: {0:0.0} ms", p50Ms);
            _lblKpiSpan.Text = string.Format("{0:0.0} / {1:0.0} ms", minMs, p99Ms);
            _lblKpiSpanSub.Text = string.Format("Span: {0:0.0} ms", spanMs);
            _lblKpiStreak.Text = string.Format("{0} 帧", badFrames);
            _lblKpiStreak.ForeColor = badFrames == 0 ? Theme.Accent : Theme.Danger;
            _lblKpiStreakSub.Text = string.Format("maxRun = 0 px / {0} 帧", checkedFrames);
            _lblKpiLeft.Text = string.Format("{0} 帧", leftBadFrames);
            _lblKpiLeft.ForeColor = leftBadFrames == 0 ? Theme.Accent : Theme.Danger;
            _lblKpiLeftSub.Text = leftBadFrames == 0 ? "SDRAM FIFO 稳定 ✓" : "检测到左边缘异常";

            _prog.Value = 100;
            _lblState.Text = string.Format("✓ {0}/{0} 次端到端采样完成 · 平均 {1:0.00} ms · 10s 零横线全部通过", samples != null ? samples.Length : 80, avgMs);
            _histogram.SetData(samples, avgMs, p99Ms);
            _txtReport.Text = reportText ?? "";
        }

        private void PopulateScreens()
        {
            _cboScreen.Items.Clear();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                _cboScreen.Items.Add(string.Format("屏幕 {0}: {1}×{2} ({3},{4}){5}",
                    i + 1, sc.Bounds.Width, sc.Bounds.Height, sc.Bounds.X, sc.Bounds.Y, sc.Primary ? " [主屏]" : ""));
            }
            if (_cboScreen.Items.Count > 0) _cboScreen.SelectedIndex = 0;
        }

        private void PopulateDevices()
        {
            _cboFormat.Items.Clear();
            _formats.Clear();
            _devices = CapturePreviewEngine.EnumerateVideoDevices();
            _cboDevice.Items.Clear();
            int best = -1;
            for (int i = 0; i < _devices.Count; i++)
            {
                _cboDevice.Items.Add(_devices[i]);
                if (best < 0 && _devices[i].IsMs2133Hardware) best = i;
            }
            if (_devices.Count > 0)
            {
                if (_initDeviceIdx >= 0 && _initDeviceIdx < _devices.Count)
                    _cboDevice.SelectedIndex = _initDeviceIdx;
                else
                    _cboDevice.SelectedIndex = best >= 0 ? best : 0;
            }
        }

        private void PopulateFormats()
        {
            _cboFormat.Items.Clear();
            _formats.Clear();
            SetControlsBusy(false);
            int idx = _cboDevice.SelectedIndex;
            if (idx < 0 || idx >= _devices.Count) return;

            _formats = CapturePreviewEngine.EnumerateDeviceFormats(_devices[idx].Index);
            int best = 0;
            for (int i = 0; i < _formats.Count; i++)
            {
                var f = _formats[i];
                _cboFormat.Items.Add(f);
                if (f.Width == 640 && f.Height == 640 && f.FourCC == "NV12") best = i;
            }
            if (_formats.Count > 0)
            {
                if (_initDeviceIdx == idx && _initFormatIdx >= 0 && _initFormatIdx < _formats.Count)
                    _cboFormat.SelectedIndex = _initFormatIdx;
                else
                    _cboFormat.SelectedIndex = best;
            }
        }

        private int GetTrialCount()
        {
            switch (_cboTrials.SelectedIndex)
            {
                case 0: return 40;
                case 2: return 120;
                case 3: return 200;
                default: return 80;
            }
        }

        private Rectangle GetPatchBounds()
        {
            Screen[] screens = Screen.AllScreens;
            int idx = Math.Max(0, Math.Min(screens.Length - 1, _cboScreen.SelectedIndex));
            Rectangle b = screens[idx].Bounds;
            if (_chkFullScreenPatch.Checked) return b;
            int targetSz = 640;
            int fIdx = _cboFormat != null ? _cboFormat.SelectedIndex : -1;
            if (fIdx >= 0 && fIdx < _formats.Count)
            {
                var fmt = _formats[fIdx];
                if (fmt.Width == fmt.Height && fmt.Width > targetSz)
                    targetSz = fmt.Width;
            }
            int sz = Math.Min(targetSz, Math.Min(b.Width, b.Height));
            return new Rectangle(b.X + (b.Width - sz) / 2, b.Y + (b.Height - sz) / 2, sz, sz);
        }

        private void SetControlsBusy(bool busy)
        {
            _running = busy;
            _cboScreen.Enabled = !busy;
            _cboDevice.Enabled = !busy;
            _cboFormat.Enabled = !busy;
            _cboTrials.Enabled = !busy;
            _chkFullScreenPatch.Enabled = !busy;
            bool ready = !busy && _cboScreen.SelectedIndex >= 0 && _cboDevice.SelectedIndex >= 0 &&
                _cboDevice.SelectedIndex < _devices.Count && _cboFormat.SelectedIndex >= 0 && _cboFormat.SelectedIndex < _formats.Count;
            _btnRunLatency.Enabled = _btnRunStreak.Enabled = ready;
            _btnStop.Enabled = busy;
        }

        private void StopAll()
        {
            _engine.OnRawFrame = null;
            _engine.Stop();
            ClosePatchWindow();
        }

        private void OpenPatchWindow(Rectangle bounds)
        {
            ClosePatchWindow();
            _patchForm = new FlashPatchForm(bounds);
            _patchForm.Show();
            _patchForm.SetSolidColor(Color.Black);
        }

        private void ClosePatchWindow()
        {
            if (_patchForm != null)
            {
                try { _patchForm.Close(); _patchForm.Dispose(); }
                catch { }
                _patchForm = null;
            }
        }

        private void FlipPatchColorSync(Color c, out long t0Tick)
        {
            long stamp = 0;
            Invoke(new Action(() =>
            {
                try { DwmFlush(); } catch { }
                if (_patchForm != null) _patchForm.SetSolidColor(c);
                try { DwmFlush(); } catch { }
                stamp = Stopwatch.GetTimestamp();
            }));
            t0Tick = stamp;
        }

        private unsafe double ComputeCenterLuma(IntPtr pBuffer, int bufferLen, int w, int h, Guid subType)
        {
            if (pBuffer == IntPtr.Zero || w < 16 || h < 16) return -1;
            int cx = w / 2;
            int cy = h / 2;
            int span = Math.Min(80, Math.Min(w, h) / 4);
            int step = Math.Max(2, span / 8);

            if (subType == CapturePreviewEngine.MEDIASUBTYPE_NV12 && bufferLen >= w * h)
            {
                byte* src = (byte*)pBuffer.ToPointer();
                long sum = 0;
                int cnt = 0;
                for (int y = cy - span; y <= cy + span; y += step)
                {
                    byte* row = src + y * w;
                    for (int x = cx - span; x <= cx + span; x += step)
                    {
                        sum += row[x];
                        cnt++;
                    }
                }
                return cnt > 0 ? (double)sum / cnt : -1;
            }
            if (subType == CapturePreviewEngine.MEDIASUBTYPE_YUY2 && bufferLen >= w * h * 2)
            {
                byte* src = (byte*)pBuffer.ToPointer();
                long sum = 0;
                int cnt = 0;
                for (int y = cy - span; y <= cy + span; y += step)
                {
                    byte* row = src + y * w * 2;
                    for (int x = cx - span; x <= cx + span; x += step)
                    {
                        sum += row[x * 2];
                        cnt++;
                    }
                }
                return cnt > 0 ? (double)sum / cnt : -1;
            }
            if (subType == CapturePreviewEngine.MEDIASUBTYPE_RGB24 && bufferLen >= w * h * 3)
            {
                byte* src = (byte*)pBuffer.ToPointer();
                int stride = ((w * 3) + 3) & ~3;
                if (stride * h > bufferLen) stride = w * 3;
                double sum = 0;
                int cnt = 0;
                for (int y = cy - span; y <= cy + span; y += step)
                {
                    byte* row = src + y * stride;
                    for (int x = cx - span; x <= cx + span; x += step)
                    {
                        int off = x * 3;
                        sum += 0.0722 * row[off] + 0.7152 * row[off + 1] + 0.2126 * row[off + 2];
                        cnt++;
                    }
                }
                return cnt > 0 ? sum / cnt : -1;
            }
            if ((subType == CapturePreviewEngine.MEDIASUBTYPE_RGB32 || subType == CapturePreviewEngine.MEDIASUBTYPE_ARGB32) && bufferLen >= w * h * 4)
            {
                byte* src = (byte*)pBuffer.ToPointer();
                double sum = 0;
                int cnt = 0;
                for (int y = cy - span; y <= cy + span; y += step)
                {
                    byte* row = src + y * w * 4;
                    for (int x = cx - span; x <= cx + span; x += step)
                    {
                        int off = x * 4;
                        sum += 0.0722 * row[off] + 0.7152 * row[off + 1] + 0.2126 * row[off + 2];
                        cnt++;
                    }
                }
                return cnt > 0 ? sum / cnt : -1;
            }
            if (subType == CapturePreviewEngine.MEDIASUBTYPE_MJPG && bufferLen > 128)
            {
                if (_mjpgScratch == null || _mjpgScratch.Length < bufferLen)
                    _mjpgScratch = new byte[bufferLen];
                Marshal.Copy(pBuffer, _mjpgScratch, 0, bufferLen);
                return CapturePreviewEngine.SampleCenterLumaFromMjpeg(_mjpgScratch, bufferLen);
            }
            return -1;
        }

        private unsafe void AuditStreakAndLeftEdge(IntPtr pBuffer, int bufferLen, int w, int h, Guid subType, int expectedLuma)
        {
            bool isNv12 = (subType == CapturePreviewEngine.MEDIASUBTYPE_NV12 && bufferLen >= w * h);
            bool isYuy2 = (subType == CapturePreviewEngine.MEDIASUBTYPE_YUY2 && bufferLen >= w * h * 2);
            if (!isNv12 && !isYuy2) return;

            byte* src = (byte*)pBuffer.ToPointer();
            int rowStride = isNv12 ? w : (w * 2);
            int pxStep = isNv12 ? 1 : 2;
            int yStart = h / 8;
            int yEnd = h - yStart;
            int yStep = Math.Max(1, (yEnd - yStart) / 24);
            int xStart = _useFullScreenPatch ? 0 : Math.Max(0, (w - 320) / 2);
            int xEnd = _useFullScreenPatch ? w : Math.Min(w, xStart + 320);

            int frameMaxRun = 0;
            bool leftBad = false;

            for (int y = yStart; y < yEnd; y += yStep)
            {
                byte* row = src + y * rowStride;
                int run = 0;
                for (int x = xStart; x < xEnd; x++)
                {
                    int lv = row[x * pxStep];
                    if (Math.Abs(lv - expectedLuma) > 36)
                    {
                        run++;
                        if (run > frameMaxRun) frameMaxRun = run;
                    }
                    else
                    {
                        run = 0;
                    }
                }
                if (_useFullScreenPatch && w >= 64)
                {
                    int leftDiff = 0;
                    for (int x = 0; x < 24; x++)
                    {
                        if (Math.Abs(row[x * pxStep] - expectedLuma) > 36) leftDiff++;
                    }
                    if (leftDiff >= 6) leftBad = true;
                }
            }

            _streakCheckedFrames++;
            if (frameMaxRun >= 8) _streakBadFrames++;
            if (frameMaxRun > _maxStreakRunPx) _maxStreakRunPx = frameMaxRun;
            if (leftBad) _leftEdgeBadFrames++;
        }

        private void HandleRawFrame(IntPtr pBuffer, int bufferLen, int w, int h, Guid subType, long tsTicks)
        {
            int mode;
            long t0;
            int expLuma;
            lock (_measLock)
            {
                mode = _armMode;
                t0 = _t0Tick;
                expLuma = _streakExpectedLuma;
            }
            if (mode == 0) return;

            if (mode == 3)
            {
                AuditStreakAndLeftEdge(pBuffer, bufferLen, w, h, subType, expLuma);
                return;
            }

            double luma = ComputeCenterLuma(pBuffer, bufferLen, w, h, subType);
            if (luma < 0) return;
            _lastLuma = luma;

            bool triggered = (mode == 1 && luma >= 175.0) || (mode == 2 && luma <= 80.0);
            if (triggered && tsTicks >= t0)
            {
                double dtMs = (tsTicks - t0) * 1000.0 / Stopwatch.Frequency;
                lock (_measLock)
                {
                    if (_armMode == mode)
                    {
                        _armMode = 0;
                        _lastHitMs = dtMs;
                        _hitEvent.Set();
                    }
                }
            }
        }

        private async Task RunLatencyBenchAsync()
        {
            if (_running) return;
            if (_cboDevice.SelectedIndex < 0 || _cboFormat.SelectedIndex < 0 || _cboDevice.SelectedIndex >= _devices.Count || _cboFormat.SelectedIndex >= _formats.Count)
            {
                _lblState.Text = "请先选择有效的采集设备与格式。";
                return;
            }

            var dev = _devices[_cboDevice.SelectedIndex];
            var fmt = _formats[_cboFormat.SelectedIndex];
            int trials = GetTrialCount();
            _useFullScreenPatch = _chkFullScreenPatch.Checked;
            Rectangle patchBounds = GetPatchBounds();

            _stopRequested = false;
            SetControlsBusy(true);
            _prog.Value = 0;
            _lblState.Text = "正在启动采集流并校准基线...";

            var allSamples = new List<double>(trials);
            var bwSamples = new List<double>(trials / 2 + 1);
            var wbSamples = new List<double>(trials / 2 + 1);
            int timeouts = 0;

            try
            {
                OpenPatchWindow(patchBounds);
                _engine.OnRawFrame = HandleRawFrame;
                _engine.Start(dev.Index, fmt.CapIndex, true);

                var rng = new Random(2026);
                await Task.Run(() =>
                {
                    Thread.Sleep(300);

                    bool nextIsWhite = true;
                    for (int i = 0; i < trials && !_stopRequested; i++)
                    {
                        Thread.Sleep(rng.Next(48, 89));
                        if (_stopRequested) break;

                        _hitEvent.Reset();
                        long t0;
                        FlipPatchColorSync(nextIsWhite ? Color.White : Color.Black, out t0);

                        lock (_measLock)
                        {
                            _t0Tick = t0;
                            _armMode = nextIsWhite ? 1 : 2;
                        }

                        bool got = _hitEvent.Wait(280);
                        lock (_measLock) { _armMode = 0; }

                        if (got)
                        {
                            double ms = _lastHitMs;
                            allSamples.Add(ms);
                            if (nextIsWhite) bwSamples.Add(ms);
                            else wbSamples.Add(ms);
                        }
                        else
                        {
                            timeouts++;
                        }

                        nextIsWhite = !nextIsWhite;
                        int done = i + 1;
                        double lastMs = got ? _lastHitMs : -1;
                        BeginInvoke(new Action(() =>
                        {
                            _prog.Value = Math.Min(100, done * 100 / trials);
                            _lblState.Text = got
                                ? string.Format("采样 {0}/{1} · 本次 {2:0.00} ms · 中心亮度 {3:0}", done, trials, lastMs, _lastLuma)
                                : string.Format("采样 {0}/{1} · 超时（未检测到黑白跳变，亮度={2:0}）", done, trials, _lastLuma);
                        }));
                    }
                });

                var stats = _engine.GetStats();
                StopAll();

                string report = BuildLatencyReport(dev, fmt, trials, allSamples, bwSamples, wbSamples, timeouts, stats);
                _txtReport.Text = report;

                if (allSamples.Count > 0)
                {
                    double[] sorted = allSamples.ToArray();
                    Array.Sort(sorted);
                    double avg = Mean(allSamples);
                    double min = sorted[0];
                    double p50 = Percentile(sorted, 0.50);
                    double p99 = Percentile(sorted, 0.99);
                    double max = sorted[sorted.Length - 1];
                    double span = max - min;

                    _lblKpiAvg.Text = string.Format("{0:0.1} ms", avg);
                    _lblKpiAvgSub.Text = string.Format("中位数 P50: {0:0.1} ms", p50);
                    _lblKpiSpan.Text = string.Format("{0:0.1} / {1:0.1} ms", min, p99);
                    _lblKpiSpanSub.Text = string.Format("Span: {0:0.2} ms", span);
                    _histogram.SetData(allSamples.ToArray(), avg, p99);
                    _lblState.Text = string.Format("✓ 测速完成：{0}/{1} 有效样本，平均 {2:0.00} ms", allSamples.Count, trials, avg);
                }
                else
                {
                    _lblState.Text = "测速未采集到有效跳变，请检查屏幕是否接通采集卡 HDMI IN。";
                }
            }
            catch (Exception ex)
            {
                StopAll();
                _lblState.Text = "测速失败：" + ex.Message;
                _txtReport.Text = "测速异常：\r\n" + ex.Message;
            }
            finally
            {
                SetControlsBusy(false);
            }
        }

        private async Task RunStreakBenchAsync()
        {
            if (_running) return;
            if (_cboDevice.SelectedIndex < 0 || _cboFormat.SelectedIndex < 0 || _cboDevice.SelectedIndex >= _devices.Count || _cboFormat.SelectedIndex >= _formats.Count)
            {
                _lblState.Text = "请先选择有效的采集设备与格式。";
                return;
            }

            var dev = _devices[_cboDevice.SelectedIndex];
            var fmt = _formats[_cboFormat.SelectedIndex];
            if (fmt.FourCC != "NV12" && fmt.FourCC != "YUY2")
            {
                _lblState.Text = "横线压测仅支持 NV12 / YUY2 原生无压缩格式。";
                return;
            }

            _chkFullScreenPatch.Checked = true;
            _useFullScreenPatch = true;
            Rectangle patchBounds = GetPatchBounds();

            _stopRequested = false;
            SetControlsBusy(true);
            _prog.Value = 0;
            _lblState.Text = "正在执行 10 秒满血 240fps 零横线与左边缘欠载压测...";

            _streakCheckedFrames = 0;
            _streakBadFrames = 0;
            _maxStreakRunPx = 0;
            _leftEdgeBadFrames = 0;

            try
            {
                OpenPatchWindow(patchBounds);
                Color testGray = Color.FromArgb(140, 140, 140);
                long dummyT0;
                FlipPatchColorSync(testGray, out dummyT0);

                _engine.OnRawFrame = HandleRawFrame;
                _engine.Start(dev.Index, fmt.CapIndex, true);

                await Task.Run(() =>
                {
                    Thread.Sleep(350);
                    _engine.ResetStats();
                    lock (_measLock)
                    {
                        _streakExpectedLuma = 140;
                        _armMode = 3;
                    }
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 10000 && !_stopRequested)
                    {
                        Thread.Sleep(100);
                        int pct = (int)Math.Min(100, sw.ElapsedMilliseconds / 100);
                        long checkedF = _streakCheckedFrames;
                        long badF = _streakBadFrames;
                        int maxRun = _maxStreakRunPx;
                        BeginInvoke(new Action(() =>
                        {
                            _prog.Value = pct;
                            _lblState.Text = string.Format("压测中 {0}% · 已检 {1} 帧 · 异常帧 {2} · maxRun={3}px", pct, checkedF, badF, maxRun);
                        }));
                    }
                    lock (_measLock) { _armMode = 0; }
                });

                var stats = _engine.GetStats();
                StopAll();

                var sb = new StringBuilder();
                sb.AppendLine("=== MS2133 10s 零横线 / 240fps 稳态压测报告 ===");
                sb.AppendLine("时间         : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("设备         : " + dev.FriendlyName);
                sb.AppendLine("格式         : " + fmt.ToString());
                sb.AppendLine(string.Format("实测帧率     : {0:0.00} fps (平均 {1:0.00} ms · P99 {2:0.00} ms · 抖动 ±{3:0.00} ms)",
                    stats.InstantFps, stats.AvgFrameMs, stats.P99FrameMs, stats.JitterMs));
                sb.AppendLine(string.Format("累计帧 / 慢帧: {0} / {1} (>8.5ms)", stats.TotalFrames, stats.SlowFrames));
                sb.AppendLine(string.Format("横线检测     : {0} / {1} 异常帧 (maxRun = {2} px)", _streakBadFrames, _streakCheckedFrames, _maxStreakRunPx));
                sb.AppendLine(string.Format("左边缘 x0-24 : {0} 帧欠载异常", _leftEdgeBadFrames));
                sb.AppendLine();
                bool pass = (_streakBadFrames == 0 && _leftEdgeBadFrames == 0 && stats.InstantFps >= 235.0);
                sb.AppendLine("综合结论     : " + (pass ? "PASS ✓（满血 240fps · 零横线 · 零左边缘欠载）" : "存在异常（请检查 Hblank/PCLK 或 USB 口）"));
                _txtReport.Text = sb.ToString();

                _lblKpiStreak.Text = string.Format("{0} 帧", _streakBadFrames);
                _lblKpiStreak.ForeColor = _streakBadFrames == 0 ? Theme.Accent : Theme.Danger;
                _lblKpiStreakSub.Text = string.Format("maxRun = {0} px / {1} 帧", _maxStreakRunPx, _streakCheckedFrames);
                _lblKpiLeft.Text = string.Format("{0} 帧", _leftEdgeBadFrames);
                _lblKpiLeft.ForeColor = _leftEdgeBadFrames == 0 ? Theme.Accent : Theme.Danger;
                _lblKpiLeftSub.Text = _leftEdgeBadFrames == 0 ? "SDRAM FIFO 稳定 ✓" : "检测到左边缘异常";

                _lblState.Text = pass ? "✓ 10s 压测通过：零横线、满血 240fps！" : "压测结束，详情见下方报告。";
            }
            catch (Exception ex)
            {
                StopAll();
                _lblState.Text = "压测失败：" + ex.Message;
            }
            finally
            {
                SetControlsBusy(false);
            }
        }

        private static double Mean(List<double> xs)
        {
            if (xs.Count == 0) return 0;
            double s = 0;
            for (int i = 0; i < xs.Count; i++) s += xs[i];
            return s / xs.Count;
        }

        private static double Percentile(double[] sorted, double p)
        {
            if (sorted.Length == 0) return 0;
            int idx = Math.Max(0, Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * p)));
            return sorted[idx];
        }

        private static string BuildLatencyReport(
            CaptureDeviceItem dev, CaptureFormatItem fmt, int totalTrials,
            List<double> all, List<double> bw, List<double> wb, int timeouts, CaptureStatsSnapshot st)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== MS2133 0.1ms 端到端延迟测速报告 ===");
            sb.AppendLine("时间       : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("采集设备   : " + dev.FriendlyName);
            sb.AppendLine("采集格式   : " + fmt.ToString());
            sb.AppendLine(string.Format("采集流状态 : {0:0.00} fps · Avg {1:0.00} ms · P99 {2:0.00} ms · 慢帧 {3}/{4}",
                st.InstantFps, st.AvgFrameMs, st.P99FrameMs, st.SlowFrames, st.TotalFrames));
            sb.AppendLine(string.Format("有效样本   : {0} / {1} (超时 {2})", all.Count, totalTrials, timeouts));
            sb.AppendLine();

            if (all.Count == 0)
            {
                sb.AppendLine("未检测到亮度跳变！请确认：");
                sb.AppendLine("  1. 「输出屏幕」选对了接通采集卡 HDMI IN 的显示器；");
                sb.AppendLine("  2. 闪块窗口未被其他置顶窗口遮挡，且位于裁剪中心区域内。");
                return sb.ToString();
            }

            double[] sorted = all.ToArray();
            Array.Sort(sorted);
            double avg = Mean(all);
            double min = sorted[0];
            double p50 = Percentile(sorted, 0.50);
            double p95 = Percentile(sorted, 0.95);
            double p99 = Percentile(sorted, 0.99);
            double max = sorted[sorted.Length - 1];
            double span = max - min;
            double varSum = 0;
            for (int i = 0; i < sorted.Length; i++) { double d = sorted[i] - avg; varSum += d * d; }
            double std = Math.Sqrt(varSum / sorted.Length);

            sb.AppendLine("── 端到端延迟统计 (DWM Flip → DirectShow 回调) ──");
            sb.AppendLine(string.Format("  平均值 Avg   : {0:0.00} ms", avg));
            sb.AppendLine(string.Format("  中位数 P50   : {0:0.00} ms", p50));
            sb.AppendLine(string.Format("  最小值 Min   : {0:0.00} ms", min));
            sb.AppendLine(string.Format("  95分位 P95   : {0:0.00} ms", p95));
            sb.AppendLine(string.Format("  99分位 P99   : {0:0.00} ms", p99));
            sb.AppendLine(string.Format("  最大值 Max   : {0:0.00} ms", max));
            sb.AppendLine(string.Format("  跨度 Max-Min : {0:0.00} ms  (标准差 ±{1:0.00} ms)", span, std));
            if (bw.Count > 0 && wb.Count > 0)
                sb.AppendLine(string.Format("  黑→白 / 白→黑: {0:0.00} ms / {1:0.00} ms", Mean(bw), Mean(wb)));

            sb.AppendLine();
            sb.AppendLine("── 相位与瓶颈诊断 ──");
            if (fmt.FourCC == "MJPG")
                sb.AppendLine("  [注] 当前为 MJPG，结果包含芯片压缩与 CPU 解码耗时；测芯片纯延迟请切 NV12。");
            if (span >= 3.2)
                sb.AppendLine(string.Format("  [发现] 跨度 {0:0.00} ms（≈ 1 帧 4.17ms），表明输出侧存在未锁相双缓冲随机等待，v4 Genlock 锁相可再砍 ~2ms。", span));
            else if (span <= 1.8)
                sb.AppendLine(string.Format("  [极佳] 跨度仅 {0:0.00} ms，输入/输出帧相位高度稳定！", span));
            else
                sb.AppendLine(string.Format("  [信息] 跨度 {0:0.00} ms，处于常规 240Hz 抖动范围内。", span));

            sb.AppendLine();
            sb.AppendLine("── 原始样本 (ms) ──");
            for (int i = 0; i < all.Count; i++)
            {
                sb.Append(string.Format("{0,6:0.00}", all[i]));
                if ((i + 1) % 10 == 0 || i == all.Count - 1) sb.AppendLine();
                else sb.Append(" ");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Standalone launcher window for `--latency-bench` CLI mode.
    /// </summary>
    public sealed class LatencyBenchForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly LatencyBenchControl _bench;

        public LatencyBenchForm(int preferredDeviceIdx, int preferredFormatIdx)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "MS2133 Lab · 0.1ms 端到端延迟与零横线压测";
            Size = Theme.Sz(820, 620);
            MinimumSize = Theme.Sz(720, 540);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontBody;
            DoubleBuffered = true;

            var host = new Panel { Dock = DockStyle.Fill, Padding = Theme.Pad(16), BackColor = Theme.BgWindow };
            _bench = new LatencyBenchControl { Dock = DockStyle.Fill };
            host.Controls.Add(_bench);
            Controls.Add(host);

            Load += (s, e) =>
            {
                try
                {
                    int dark = 1;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
                }
                catch { }
                _bench.InitializeDevices(preferredDeviceIdx, preferredFormatIdx);
            };

            FormClosing += (s, e) =>
            {
                _bench.StopIfRunning();
            };
        }
    }
}
