using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MS2133Studio
{
    public partial class MainForm
    {
        private ModernButton _probe, _overviewBackup, _sharpenOn, _sharpenOff, _copyReport;
        private Label _deviceName, _deviceHint, _sharpInfo, _reportHeading;
        private readonly Label[] _metricValue = new Label[3], _metricNote = new Label[3];
        private readonly StatusPill[] _metricState = new StatusPill[3];
        private StudioReport _report;
        private TableLayoutPanel _overview;
        private Control _onlineActions, _offlineActions, _guide, _reportBox;

        private readonly Timer _pollTimer = new Timer { Interval = 2000 };
        private FluentToggleSwitch _autoPoll, _stopOnLeave;

        private Control OverviewPage()
        {
            _deviceName = LabelFor("", Theme.FontTitle);
            _deviceHint = Hint("");
            _probe = ActionButton("深度检测", delegate { Probe(true); }, ButtonVariant.Primary, glyph: ActionGlyph.Probe);
            _overviewBackup = ActionButton("双读备份", RunBackup, glyph: ActionGlyph.Download);
            _onlineActions = Columns(10, new[] { 126, 116, -1 }, _probe, _overviewBackup, null);
            _offlineActions = Columns(10, new[] { 126, 116, -1 },
                ActionButton("规划裁剪", delegate { SwitchPage(StudioPage.Crop); }, ButtonVariant.Primary, glyph: ActionGlyph.Crop),
                ActionButton("编辑 EDID", delegate { SwitchPage(StudioPage.Edid); }, glyph: ActionGlyph.Display), null);
            var actions = new Panel();
            _onlineActions.Dock = _offlineActions.Dock = DockStyle.Fill;
            actions.Controls.AddRange(new[] { _onlineActions, _offlineActions });
            var identity = Rows(0, new[] { -1, 38, 28, 10, 38, -1 }, null, _deviceName, _deviceHint, null, actions, null);
            identity.Padding = Theme.Pad(8, 0, 0, 0);
            var hero = Card(Columns(8, new[] { -6, -5 }, identity, new ChipDiagram()), 16);
            hero.BackColor = Color.FromArgb(24, 39, 46);

            var metrics = Columns(14, new[] { -1, -1, -1 }, Metric(0, "HID 通信"),
                Metric(1, "SPI Flash"), Metric(2, "视频管线"));
            _report = Output();
            _reportHeading = Heading("连接指引");
            _copyReport = ActionButton("复制报告", delegate { CopyText(_report.Text); }, ButtonVariant.Ghost);
            _guide = Rows(4, new[] { -1, -1, -1 },
                GuideItem("01", "连接采集卡", "接入电脑后刷新设备，选择对应的 HID 接口。"),
                GuideItem("02", "运行深度检测", "关闭其他采集程序，读取 Flash 型号与容量。"),
                GuideItem("03", "备份原始固件", "选择双读备份，将校验一致的镜像保存到本地。"));
            _reportBox = ConsoleBox(_report);
            _guide.Dock = _reportBox.Dock = DockStyle.Fill;
            var detail = new Panel();
            detail.Controls.AddRange(new[] { _guide, _reportBox });
            _autoPoll = new FluentToggleSwitch { Text = "自动刷新" };
            _autoPoll.CheckedChanged += delegate { _pollTimer.Enabled = !Offline && _autoPoll.Checked; };
            _pollTimer.Tick += delegate
            {
                if (_currentPage != StudioPage.Dashboard || Busy || _captureEngine.IsRunning || _latency.IsRunning) return;
                if (Device == null) RefreshHidDevices();
                else Probe(false);
            };
            _tips.SetToolTip(_autoPoll, "每 2 秒读取设备状态。使用外部采集程序时请关闭。");
            var report = Card(Rows(8, new[] { 32, -1 }, Columns(6, new[] { -1, 110, 90 }, _reportHeading, _autoPoll, _copyReport), detail));
            _sharpInfo = Hint("");
            _sharpenOff = ActionButton("关闭锐化", delegate { SetSharpness(true); });
            _sharpenOn = ActionButton("开启锐化", delegate { SetSharpness(false); });
            var sharp = Card(Rows(8, new[] { 32, 28, 38, -1, 36 },
                Heading("画面锐化"), _sharpInfo,
                Columns(10, new[] { -1, -1 }, _sharpenOff, _sharpenOn), Hint("更改立即生效，不写入固件。"),
                ActionButton("查看寄存器  →", delegate { SwitchPage(StudioPage.RegisterLab); })));
            _overview = Rows(12, new[] { 172, 114, -1 }, hero, metrics, Columns(14, new[] { -1, 286 }, report, sharp));
            return _overview;
        }

        private static Control GuideItem(string index, string title, string note)
        {
            var number = LabelFor(index, Theme.FontMono, ContentAlignment.MiddleCenter);
            number.ForeColor = Theme.Accent;
            number.BackColor = Theme.SuccessBg;
            return Columns(14, new[] { 34, -1 }, Centered(number),
                Rows(0, new[] { -1, 21, 21, -1 }, null, LabelFor(title, Theme.FontBodyB), Hint(note), null));
        }

        private Control Metric(int index, string title)
        {
            _metricState[index] = new StatusPill();
            _metricValue[index] = Heading("");
            _metricNote[index] = Hint("");
            return Card(Rows(2, new[] { 26, -1, 22 },
                Columns(4, new[] { -1, 94 }, LabelFor(title, Theme.FontBodyB), _metricState[index]),
                _metricValue[index], _metricNote[index]), 14);
        }

        private void SetMetric(int index, string state, Color color, string value, string note)
        {
            _metricState[index].SetBadge(state, color);
            _metricValue[index].Text = value;
            _metricNote[index].Text = note;
            _tips.SetToolTip(_metricNote[index], note);
        }

        private void RefreshHidDevices()
        {
            if (Busy) return;
            string previous = Device == null ? null : Device.DevicePath;
            _hidBadge.SetBadge("扫描中", Theme.Blue);
            RunTask(Operation.Scan, "扫描 HID 设备", Ms2133HidBackend.EnumerateDevices,
                devices => SetDevices(devices, previous));
        }

        private void SetDevices(List<Ms2133HidDeviceInfo> devices, string previous)
        {
            _updatingDevices = true;
            _hidSelector.Items.Clear();
            int selected = 0;
            foreach (var device in devices)
            {
                if (device.DevicePath == previous) selected = _hidSelector.Items.Count;
                _hidSelector.Items.Add(device);
            }
            if (devices.Count == 0) _hidSelector.Items.Add("未检测到 MS2133");
            _hidSelector.SelectedIndex = selected;
            _updatingDevices = false;
            OnDeviceChanged(Device == null || previous == null || Device.DevicePath != previous);
        }

        private void OnDeviceChanged(bool different = true)
        {
            ResetDiagnostics();
            if (different) ResetSnapshots();
            _livePan.Checked = false;
            UpdateCrop();
            UpdateActions();
            if (Device == null) Notify("未连接采集卡，可离线规划裁剪、编辑 EDID 或分析固件。", Theme.TextMuted);
            else Probe(false);
        }

        private void ResetDiagnostics()
        {
            var dev = Device;
            bool online = dev != null;
            _onlineActions.Visible = online;
            _offlineActions.Visible = !online;
            _copyReport.Visible = _reportBox.Visible = false;
            _guide.Visible = true;
            _hidBadge.SetBadge(online ? "已识别" : "未连接", online ? Theme.Blue : Theme.TextMuted);
            _deviceName.Text = !online ? "等待采集卡连接" :
                dev.IsU3RomMode ? "MS2133 恢复模式" : "MS2133 采集卡";
            _deviceHint.Text = online ? string.Format("VID {0:X4}   /   PID {1:X4}   ·   报告长度 {2} B",
                dev.VendorId, dev.ProductId, dev.FeatureReportByteLength) : "接入 USB 3.0 后刷新设备，也可以先离线配置。";
            SetMetric(0, online ? "待检测" : "离线", Theme.TextMuted, online ? "已发现设备" : "未连接", "VID 345F   ·   PID 2133 / 0001");
            SetMetric(1, "未读取", Theme.TextMuted, "容量未知", "深度检测可读取 JEDEC ID");
            SetMetric(2, "无数据", Theme.TextMuted, "等待检测", "查看裁剪起点与缩放状态");
            _sharpInfo.Text = online ? "等待读取设备状态" : "连接设备后可调整";
            _reportHeading.Text = "连接指引";
            _report.Clear();
        }

        private void Probe(bool deep)
        {
            var device = Device;
            if (device == null || Busy) return;
            _hidBadge.SetBadge("检测中", Theme.Blue);
            RunTask(Operation.Probe, deep ? "深度检测" : "读取设备状态",
                () => Ms2133HidBackend.ProbeDevice(device, deep), ShowProbeResult);
        }

        private void ShowProbeResult(Ms2133ProbeResult result)
        {
            ResetDiagnostics();
            _guide.Visible = false;
            _copyReport.Visible = _reportBox.Visible = true;
            _reportHeading.Text = "检测报告   ·   " + DateTime.Now.ToString("HH:mm:ss");
            _report.Text = result.Summary;
            if (!result.Success)
            {
                _hidBadge.SetBadge("通信异常", Theme.Danger);
                SetMetric(0, "异常", Theme.Danger, "通信失败", "检查 USB 连接后重试");
                _sharpInfo.Text = "未能读取设备状态";
                Notify(result.Summary, Theme.Danger);
                return;
            }
            _hidBadge.SetBadge("已连接", Theme.Accent);
            SetMetric(0, "正常", Theme.Accent, result.Mode.ToUpperInvariant(),
                string.Format("报告 {0} B   ·   {1} ID 前缀", result.FeatureReportByteLength, result.IncludesReportId ? "有" : "无"));
            if (result.JedecId != null && result.JedecId.Length >= 3)
                SetMetric(1, "已读取", Theme.Accent, result.FlashCapacityBytes / 1024 + " KiB",
                    "JEDEC   " + BitConverter.ToString(result.JedecId, 0, 3).Replace('-', ' '));
            else if (result.StreamingActive)
                SetMetric(1, "已跳过", Theme.Warning, "采集进行中", "停止采集后再执行深度检测");
            // The ROI interface can answer the handshake without returning video registers.
            if (result.VideoState != null)
            {
                var v = result.VideoState;
                SetMetric(2, result.StreamingActive ? "采集中" : "空闲", result.StreamingActive ? Theme.Accent : Theme.Blue,
                    v.HasHdmiSignal ? string.Format("{0}×{1}  {2:0.##} Hz", v.HdmiInW, v.HdmiInH, v.HdmiRefreshHz) :
                        string.Format("DMA  ({0}, {1})", v.DmaCh0XStart, v.DmaCh0YStart),
                    string.Format("缩放旁路   H {0}   /   V {1}", v.HScalerBypass ? "开" : "关", v.VScalerBypass ? "开" : "关"));
                _sharpInfo.Text = string.Format("当前{0}   ·   FC8E  0x{1:X2}", result.SharpeningDisabled ? "已关闭" : "已开启", result.RegFC8E);
                _report.Text = FormatProbe(result);
            }
            else
            {
                _sharpInfo.Text = "当前接口未返回锐化状态";
                SetMetric(1, "未知", Theme.TextMuted, "未返回容量", "当前接口仅提供握手信息");
            }
            Notify(result.Summary, Theme.Accent);
        }

        private static string FormatProbe(Ms2133ProbeResult p)
        {
            var v = p.VideoState;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("协议模式       : {0}  (FeatureReport={1}B, 0xF01F=0x{2:X2}, SFR_A0=0x{3:X2})",
                p.Mode, p.FeatureReportByteLength, p.RegF01F, p.SfrA0));
            sb.AppendLine(string.Format("SPI Flash      : {0}", p.JedecText));
            sb.AppendLine(string.Format("视频流采集状态 : {0}  (0xF58A=0x{1:X2}, 0xFE8A=0x{2:X2}, 0xF5BF=0x{3:X2})",
                v.StreamingActive ? "运行中" : "空闲", p.RegF58A, p.RegFE8A, v.DmaEnableF5BF));
            sb.AppendLine(string.Format("DMA 硬件裁切   : Ch0 起点=({0}, {1})  Ch1色度=({2}, {3})  抓取宽={4}px  步幅={5}px",
                v.DmaCh0XStart, v.DmaCh0YStart, v.DmaCh1XStart, v.DmaCh1YStart, v.DmaCh0FetchW, v.DmaCh0StrideW));
            if (v.HasHdmiSignal)
                sb.AppendLine(string.Format("HDMI 输入      : {0}×{1} @ {2:0.##} Hz  {3:0.##} MHz  {4}",
                    v.HdmiInW, v.HdmiInH, v.HdmiRefreshHz, v.HdmiPclkMhz, v.HalfWidthMode ? "半宽" : "全宽"));
            sb.AppendLine(string.Format("有效窗口 F610  : In={0}×{1}  Post={2}×{3}",
                v.ActiveInW, v.ActiveInH, v.ActivePostW, v.ActivePostH));
            sb.AppendLine(string.Format("Scaler   F622  : Src={0}×{1} -> Dst={2}×{3}   Bypass: H={4}, V={5}",
                v.ScalerSrcW, v.ScalerSrcH, v.ScalerDstW, v.ScalerDstH, v.HScalerBypass, v.VScalerBypass));
            sb.AppendLine(string.Format("输出时序 F638  : HTotal={0}  VTotal={1}  亚像素精裁=[{2}..{3}]",
                v.OutHTotal, v.OutVTotal, v.FineCropHStart, v.FineCropHEnd));
            sb.AppendLine(string.Format("锐化滤镜 FC8E  : 0x{0:X2} / 0x{1:X2}  ({2})",
                v.SharpeningFC8E, v.SharpeningFC8F, v.SharpeningDisabled ? "关闭" : "开启"));
            return sb.ToString();
        }

        private void SetSharpness(bool disabled)
        {
            var device = Device;
            if (device == null || Busy) return;
            RunTask(Operation.Hid, disabled ? "关闭锐化" : "开启锐化", delegate
            {
                byte first, second;
                Ms2133HidBackend.SetSharpening(device, disabled, out first, out second);
                return string.Format("锐化设置完成，FC8E = 0x{0:X2}，FC8F = 0x{1:X2}", first, second);
            }, delegate(string status) { AppendLog(status); Probe(false); });
        }

        private bool _videoEnumerated;
        private ModernComboBox _sources, _formats;
        private FluentToggleSwitch _benchmark, _crosshair;
        private ModernButton _refreshVideo, _startStop, _snapshot, _resetStats;
        private VideoPreviewBox _monitor;
        private FrametimeGraph _graph;
        private Label _fps, _formatNote;
        private readonly Label[] _stats = new Label[6];
        private StatusPill _streamBadge;

        private Control PreviewPage()
        {
            _sources = Combo("视频源");
            _formats = Combo("采集格式");
            _sources.SelectedIndexChanged += delegate { RefreshCaptureFormats(); };
            _formats.SelectedIndexChanged += delegate { UpdatePreviewActions(); };
            _refreshVideo = ActionButton("刷新视频源", RefreshCaptureDevices, glyph: ActionGlyph.Refresh);
            _startStop = ActionButton("开始预览", TogglePreviewStream, ButtonVariant.Primary);
            var bar = Card(Columns(12, new[] { 52, -4, 44, -5, 108, 120 },
                Hint("视频源"), _sources, Hint("格式"), _formats, _refreshVideo, _startStop), 14);

            _monitor = new VideoPreviewBox { ShowCrosshair = true };
            _crosshair = new FluentToggleSwitch { Text = "中心准星", Checked = true };
            _crosshair.CheckedChanged += delegate { _monitor.ShowCrosshair = _crosshair.Checked; _monitor.Invalidate(); };
            _benchmark = new FluentToggleSwitch { Text = "仅压测" };
            _benchmark.CheckedChanged += delegate
            {
                _captureEngine.BenchmarkOnly = _monitor.IsBenchmarkOnly = _benchmark.Checked;
                _monitor.SetFrame(null);
                UpdateActions();
            };
            _snapshot = ActionButton("保存截图", SaveFrame, glyph: ActionGlyph.Camera);
            _stopOnLeave = new FluentToggleSwitch { Text = "切页停止", Checked = true };
            var controls = Columns(8, new[] { 110, 94, -1, 98 }, _crosshair, _benchmark, _stopOnLeave, _snapshot);
            var screen = Rows(12, new[] { -1, 36 }, _monitor, controls);

            _streamBadge = new StatusPill();
            _fps = LabelFor("— fps", Theme.FontBig);
            _fps.ForeColor = Theme.Accent;
            _formatNote = Hint("选择视频格式查看目标帧率");
            _resetStats = ActionButton("重置统计", ResetStats, ButtonVariant.Ghost);
            _graph = new FrametimeGraph();
            string[] names = { "平均帧间隔", "P99 帧间隔", "抖动", "最小 / 最大 (ms)", "采集帧数", "慢帧 > 8.5 ms" };
            var metrics = new Control[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                _stats[i] = LabelFor("—", Theme.FontBodyB);
                metrics[i] = Rows(0, new[] { 20, -1 }, Hint(names[i]), _stats[i]);
            }
            var telemetry = Card(Rows(7, new[] { 30, 48, 22, 46, 46, 46, 25, -1 },
                Columns(6, new[] { 100, -1, 90 }, _streamBadge, null, _resetStats), _fps, _formatNote,
                Columns(8, new[] { -1, -1 }, metrics[0], metrics[1]),
                Columns(8, new[] { -1, -1 }, metrics[2], metrics[3]),
                Columns(8, new[] { -1, -1 }, metrics[4], metrics[5]),
                LabelFor("帧间隔  /  ms", Theme.FontBodyB), _graph));
            return Rows(14, new[] { 64, -1 }, bar, Columns(16, new[] { -1, 316 }, screen, telemetry));
        }

        private void RefreshCaptureDevices()
        {
            if (_captureEngine.IsRunning || FlashBusy) return;
            _videoEnumerated = true;
            var previous = _sources.SelectedItem as CaptureDeviceItem;
            var devices = CapturePreviewEngine.EnumerateVideoDevices();
            _sources.Items.Clear();
            int selected = -1;
            foreach (var device in devices)
            {
                if (selected == -1 && device.IsMs2133Hardware) selected = _sources.Items.Count;
                if (previous != null && device.DevicePath == previous.DevicePath && device.FriendlyName == previous.FriendlyName)
                    selected = _sources.Items.Count;
                _sources.Items.Add(device);
            }
            if (devices.Count == 0) _sources.Items.Add("未找到视频源");
            _sources.SelectedIndex = Math.Max(selected, 0);
            AppendLog("检测到 " + devices.Count + " 个 DirectShow 视频源");
        }

        private void RefreshCaptureFormats()
        {
            var source = _sources.SelectedItem as CaptureDeviceItem;
            _formats.Items.Clear();
            if (source != null)
            {
                double best = -1;
                int selected = 0;
                foreach (var f in CapturePreviewEngine.EnumerateDeviceFormats(source.Index))
                {
                    double score = f.MaxFps + (f.Width == f.Height ? 500 : 0);
                    if (f.Width == 640 && f.Height == 640 && f.FourCC == "NV12") score += 2000;
                    else if (f.Width == 1920 && f.Height == 1080 && f.FourCC == "MJPG") score += 1000;
                    if (score > best) { best = score; selected = _formats.Items.Count; }
                    _formats.Items.Add(f);
                }
                if (_formats.Items.Count != 0) _formats.SelectedIndex = selected;
            }
            if (_formats.Items.Count == 0)
            {
                _formats.Items.Add("无可用格式");
                _formats.SelectedIndex = 0;
            }
            ResetStats();
        }

        private void UpdatePreviewActions()
        {
            bool running = _captureEngine.IsRunning;
            bool bench = _benchmark.Checked;
            var format = _formats.SelectedItem as CaptureFormatItem;
            bool hasSource = _sources.SelectedItem is CaptureDeviceItem;
            bool configurable = !running && !FlashBusy;
            _refreshVideo.Enabled = configurable;
            _sources.Enabled = configurable && hasSource;
            _formats.Enabled = configurable && format != null;
            _crosshair.Enabled = !bench;
            _snapshot.Enabled = running && !bench && _monitor.HasFrame;
            _startStop.Enabled = running || (hasSource && format != null && !Busy);
            _startStop.Text = running ? "停止采集" : bench ? "开始压测" : "开始预览";
            _startStop.Glyph = running ? ActionGlyph.Stop : ActionGlyph.Play;
            _startStop.Variant = running ? ButtonVariant.Danger : ButtonVariant.Primary;
            _streamBadge.SetBadge(running ? (bench ? "压测中" : "预览中") : "未采集", running ? Theme.Accent : Theme.TextMuted);
            _monitor.Hint = !hasSource ? "连接采集卡后刷新视频源" : format == null ? "未找到可用格式，请切换视频源" :
                bench ? "点击「开始压测」测量帧率" : "选择格式后点击「开始预览」";
            _monitor.Invalidate();
            if (!running)
            {
                _graph.TargetMs = format != null && format.MaxFps > 0 ? 1000 / format.MaxFps : 0;
                _formatNote.Text = format != null ? "目标  " + format.MaxFps.ToString("0.##") + " fps" : "等待选择采集格式";
                _graph.Invalidate();
            }
        }

        private void TogglePreviewStream()
        {
            if (_captureEngine.IsRunning)
            {
                _previewTimer.Stop();
                _captureEngine.Stop();
                _monitor.IsRunning = false;
                _monitor.HudText = "";
                _monitor.SetFrame(null);
                UpdateActions();
                Notify("采集已停止，统计数据保留到下次采集或重置。", Theme.TextSecondary);
                return;
            }
            var device = _sources.SelectedItem as CaptureDeviceItem;
            var format = _formats.SelectedItem as CaptureFormatItem;
            if (device == null || format == null || Busy) return;
            try
            {
                ResetStats();
                if (format.FourCC == "MJPG" && device.IsMs2133Hardware && Device != null)
                {
                    try { Ms2133HidBackend.PreUnlockMjpegClocks(Device); }
                    catch (Exception ex) { AppendLog("MJPEG 时钟预启动失败 · " + ex.Message); }
                }
                _captureEngine.Start(device.Index, format.CapIndex, _benchmark.Checked);
                _monitor.IsRunning = true;
                _previewTimer.Start();
                Notify("正在采集  ·  " + device.FriendlyName + "  ·  " + format, Theme.Accent);
            }
            catch (Exception ex)
            {
                Notify("采集失败 · " + ex.Message, Theme.Danger);
            }
            UpdateActions();
        }

        private void ResetStats()
        {
            _captureEngine.ResetStats();
            _fps.Text = "— fps";
            foreach (var field in _stats) field.Text = "—";
            _graph.UpdateSamples(null);
            UpdatePreviewActions();
        }

        private void PreviewTimer_Tick(object sender, EventArgs e)
        {
            if (!_captureEngine.IsRunning || _currentPage != StudioPage.Preview || WindowState == FormWindowState.Minimized) return;
            CaptureStatsSnapshot st = _captureEngine.GetStats();
            _fps.Text = string.Format("{0:0.0} fps", st.InstantFps);
            _formatNote.Text = string.Format("{0}×{1} {2}  ·  {3:0.0} s", st.Width, st.Height, st.FourCC, st.ElapsedSeconds);
            _stats[0].Text = st.AvgFrameMs > 0 ? string.Format("{0:0.00} ms", st.AvgFrameMs) : "—";
            _stats[1].Text = st.P99FrameMs > 0 ? string.Format("{0:0.00} ms", st.P99FrameMs) : "—";
            _stats[2].Text = st.AvgFrameMs > 0 ? string.Format("{0:0.00} ms", st.JitterMs) : "—";
            _stats[3].Text = st.MinFrameMs > 0 ? string.Format("{0:0.1} / {1:0.1}", st.MinFrameMs, st.MaxFrameMs) : "—";
            _stats[4].Text = st.TotalFrames.ToString();
            _stats[5].Text = st.SlowFrames.ToString();
            _graph.UpdateSamples(st.RecentIntervalsMs);
            _monitor.HudText = _formatNote.Text;
            if (!_captureEngine.BenchmarkOnly)
            {
                Bitmap frame = _captureEngine.TryRenderLatestFrame();
                if (frame != null)
                {
                    _monitor.SetFrame(frame);
                    _snapshot.Enabled = true;
                }
            }
        }

        private void SaveFrame()
        {
            TryFileAction(delegate
            {
                using (var frame = _monitor.CloneCurrentFrame())
                using (var save = new SaveFileDialog { Filter = "PNG 图片|*.png",
                    FileName = "MS2133-frame-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png" })
                {
                    if (frame == null || save.ShowDialog(this) != DialogResult.OK) return;
                    frame.Save(save.FileName, ImageFormat.Png);
                    Notify("截图已保存到 " + save.FileName, Theme.Accent);
                }
            });
        }
    }
}
