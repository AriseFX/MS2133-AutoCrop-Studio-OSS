using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MS2133Studio
{
    public partial class MainForm
    {
        private Control _edidEditor;
        private ModernComboBox _timings, _monitors;
        private ModernCheckBox _lateScan;
        private ushort _product;
        private int _week, _year;
        private string _serial;
        private StudioStepper _edidW, _edidH, _edidHz;
        private TextBox _manufacturer, _display;
        private StudioReport _edidReport;
        private ModernCheckBox _strict, _audio, _fallback;
        private ModernButton _returnEditor, _saveEdid, _inject;
        private SegmentBar _edidView;
        private Label _edidSource, _edidTitle, _baseName;
        private StatusPill _edidBadge;
        private byte[] _activeEdid;
        private string _importPath, _edidSummary, _edidHex;
        private bool _settingTiming, _hexView;

        private Control EdidPage()
        {
            _timings = Combo("时序预设");
            foreach (var p in EdidEngine.TimingPresets)
                _timings.Items.Add(p.IsCustom ? "自定义时序  /  CVT-RB" : string.Format("{0} × {1}    @ {2} Hz", p.Width, p.Height, p.RefreshHz) + (p.LateScan ? "   ·   低延迟" : ""));
            _timings.SelectedIndex = 0;
            _edidW = Number(1920, 640, 4094, 8);
            _edidH = Number(1080, 480, 2160, 2);
            _edidHz = Number(240, 24, 240, 1);
            _monitors = Combo("显示器预设");
            foreach (var monitor in EdidEngine.MonitorPresets) _monitors.Items.Add(monitor.Label);
            _manufacturer = Edit("", "厂商");
            _manufacturer.CharacterCasing = CharacterCasing.Upper;
            _manufacturer.MaxLength = 3;
            _display = Edit("", "显示名称");
            _display.MaxLength = 12;
            _monitors.SelectedIndexChanged += delegate
            {
                if (_monitors.SelectedIndex < 0) return;
                var p = EdidEngine.MonitorPresets[_monitors.SelectedIndex];
                _settingTiming = true;
                _manufacturer.Text = p.Manufacturer;
                _display.Text = p.DisplayName;
                _product = p.ProductCode;
                _serial = p.DefaultSerialString;
                _year = p.ManufactureYear;
                _week = p.ManufactureWeek;
                _settingTiming = false;
                RebuildEdidPreview();
            };
            _monitors.SelectedIndex = _monitors.Items.Count - 1;
            _lateScan = new ModernCheckBox { Text = "低延迟时序  ·  1080p240" };
            _lateScan.CheckedChanged += delegate
            {
                if (_settingTiming) return;
                if (_edidW.Value == 1920 && _edidH.Value == 1080 && _edidHz.Value == 240)
                    _timings.SelectedIndex = Array.FindIndex(EdidEngine.TimingPresets, p => p.Width == 1920 &&
                        p.Height == 1080 && p.RefreshHz == 240 && p.LateScan == _lateScan.Checked);
                RebuildEdidPreview();
            };
            _strict = new ModernCheckBox { Text = "仅保留首选时序", Checked = true };
            _audio = new ModernCheckBox { Text = "启用 HDMI 音频", Checked = true };
            _fallback = new ModernCheckBox { Text = "额外保留 60 Hz 时序" };
            _timings.SelectedIndexChanged += delegate
            {
                if (_settingTiming || _timings.SelectedIndex < 0) return;
                var p = EdidEngine.TimingPresets[_timings.SelectedIndex];
                if (p.IsCustom) return;
                _settingTiming = true;
                _edidW.Value = p.Width;
                _edidH.Value = p.Height;
                _edidHz.Value = (int)p.RefreshHz;
                _lateScan.Checked = p.LateScan;
                _settingTiming = false;
                RebuildEdidPreview();
            };
            foreach (var number in new[] { _edidW, _edidH, _edidHz })
                number.ValueChanged += delegate
                {
                    if (_settingTiming) return;
                    _timings.SelectedIndex = _timings.Items.Count - 1;
                    RebuildEdidPreview();
                };
            _manufacturer.TextChanged += delegate { RebuildEdidPreview(); };
            _display.TextChanged += delegate { RebuildEdidPreview(); };
            _strict.CheckedChanged += delegate { RebuildEdidPreview(); };
            _audio.CheckedChanged += delegate { RebuildEdidPreview(); };
            _fallback.CheckedChanged += delegate { RebuildEdidPreview(); };

            _edidEditor = Rows(6, new[] { 58, 58, 34, 58, 26, 26, 26, -1 },
                Field("时序预设", _timings),
                Columns(10, new[] { -1, -1, -1 }, Field("宽度", _edidW), Field("高度", _edidH), Field("刷新率 Hz", _edidHz)),
                Columns(10, new[] { -1, 98 }, _monitors, ActionButton("产品信息", EditProduct)),
                Columns(10, new[] { 96, -1 }, Field("厂商代码", _manufacturer), Field("显示名称", _display)),
                Columns(6, new[] { -1, -1 }, _strict, _audio), _fallback, _lateScan, null);
            _returnEditor = ActionButton("返回编辑", delegate { _importPath = null; RebuildEdidPreview(); });
            var editor = Card(Rows(16, new[] { 36, -1, 38 },
                Columns(8, new[] { -1, 100 }, Heading("显示参数"),
                    ActionButton("导入分析", delegate { TryFileAction(ImportEdid); }, glyph: ActionGlyph.Folder)),
                _edidEditor, _returnEditor));

            _edidReport = Output();
            _edidView = new SegmentBar("EDID 视图", "摘要", "HEX") { SelectedIndex = 0 };
            _edidView.SelectedIndexChanged += delegate
            {
                if (_hexView == (_edidView.SelectedIndex == 1)) return;
                _hexView = _edidView.SelectedIndex == 1;
                RenderEdid();
            };
            _edidTitle = Heading("生成预览");
            _edidBadge = new StatusPill();
            _edidSource = Hint("");
            _baseName = Hint("");
            _saveEdid = ActionButton("导出 EDID", delegate { TryFileAction(ExportEdid); }, ButtonVariant.Primary, glyph: ActionGlyph.Download);
            _inject = ActionButton("注入固件并另存", delegate { TryFileAction(InjectEdid); });
            var report = Card(Rows(10, new[] { 32, 24, -1, 24, 38 },
                Columns(10, new[] { -1, 96, 132 }, _edidTitle, _edidBadge, _edidView), _edidSource, ConsoleBox(_edidReport),
                _baseName, Columns(10, new[] { -1, 144, 118 }, null, _inject, _saveEdid)));
            return Columns(16, new[] { 354, -1 }, editor, report);
        }

        private static bool IsPrintable(string text)
        {
            foreach (char c in text) if (c < 0x20 || c > 0x7e) return false;
            return text.Length != 0;
        }

        private void RebuildEdidPreview()
        {
            if (!_ready || _settingTiming || _importPath != null) return;
            _settingTiming = true;
            _lateScan.Enabled = _edidW.Value == 1920 && _edidH.Value == 1080 && _edidHz.Value == 240;
            _fallback.Enabled = !_strict.Checked && _edidHz.Value > 61;
            if (!_fallback.Enabled) _fallback.Checked = false;
            _settingTiming = false;
            try
            {
                string code = _manufacturer.Text.Trim().ToUpperInvariant();
                if (code.Length != 3 || Array.Exists(code.ToCharArray(), c => c < 'A' || c > 'Z'))
                    throw new ArgumentException("厂商代码需要 3 个英文字母。");
                if (!IsPrintable(_display.Text.Trim()))
                    throw new ArgumentException("显示名称需要 1 到 12 个可打印 ASCII 字符。");
                var p = EdidEngine.MonitorPresets[_monitors.SelectedIndex];
                var options = new EdidBuildOptions {
                    Manufacturer = code, DisplayName = _display.Text.Trim(),
                    ProductCode = _product, SerialString = _serial, ManufactureWeek = _week, ManufactureYear = _year,
                    PhysicalWidthMm = p.PhysicalWidthMm, PhysicalHeightMm = p.PhysicalHeightMm,
                    Chromaticity = EdidEngine.HexToBytes(p.ChromaticityHex),
                    UltraLowLatency240Timing = _lateScan.Enabled && _lateScan.Checked,
                    TargetWidth = (int)_edidW.Value, TargetHeight = (int)_edidH.Value, TargetRefreshHz = (double)_edidHz.Value,
                    StrictSingleMode = _strict.Checked, Include60HzFallback = _fallback.Checked, IncludeAudio = _audio.Checked
                };
                ShowEdid(EdidEngine.BuildEdid(options), null);
            }
            catch (Exception ex)
            {
                ShowEdidError(ex.Message, null);
            }
        }

        private void EditProduct()
        {
            using (var dialog = new StudioDialog("显示器产品信息", 470, 308))
            {
                var product = Edit(_product.ToString("X4"), "产品代码");
                product.MaxLength = 4;
                var serial = Edit(_serial, "序列号");
                serial.MaxLength = 12;
                var week = Number(_week, 1, 53, 1);
                var year = Number(_year, 1995, DateTime.Today.Year, 1);
                var hint = Hint("产品代码为四位十六进制数，序列号为 1 到 12 个 ASCII 字符。");
                var random = ActionButton("生成序列号", delegate
                {
                    serial.Text = EdidEngine.GenerateCompliantSerial(_manufacturer.Text, (int)year.Value, (int)week.Value, null);
                });
                var save = ActionButton("应用", delegate
                {
                    ushort code;
                    if (product.Text.Length != 4 || !ushort.TryParse(product.Text, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out code) || !IsPrintable(serial.Text.Trim()))
                    {
                        hint.ForeColor = Theme.Danger;
                        return;
                    }
                    _product = code;
                    _serial = serial.Text.Trim();
                    _year = (int)year.Value;
                    _week = (int)week.Value;
                    RebuildEdidPreview();
                    dialog.Close();
                }, ButtonVariant.Primary);
                var body = Card(Rows(12, new[] { 58, 58, -1, 36 },
                    Pair("产品代码", product, "序列号", serial), Pair("生产年份", year, "生产周", week),
                    hint, Columns(10, new[] { 110, -1, 96 }, random, null, save)));
                body.Dock = DockStyle.Fill;
                dialog.Controls.Add(body);
                dialog.ShowDialog(this);
            }
        }

        private void SetEdidSource(string path)
        {
            _activeEdid = null;
            _importPath = path;
            _edidEditor.Enabled = path == null;
            _returnEditor.Visible = path != null;
            _edidTitle.Text = path == null ? "生成预览" : "导入分析";
            _edidSource.Text = path == null ? "当前编辑参数   ·   HDMI 2.0   ·   256 B" : Path.GetFileName(path) + "   ·   只读";
            _tips.SetToolTip(_edidSource, path ?? _edidSource.Text);
        }

        private void ShowEdidError(string message, string path)
        {
            SetEdidSource(path);
            _edidBadge.SetBadge(path == null ? "参数无效" : "校验失败", Theme.Warning);
            _edidHex = null;
            _edidSummary = message;
            _hexView = false;
            RenderEdid();
            UpdateFileActions();
        }

        private void RenderEdid()
        {
            _edidView.Enabled = !string.IsNullOrEmpty(_edidHex);
            _edidView.SelectedIndex = _hexView ? 1 : 0;
            _edidReport.Font = _hexView ? Theme.FontCode : Theme.FontMono;
            _edidReport.WordWrap = !_hexView;
            _edidReport.Text = _hexView ? _edidHex : _edidSummary;
        }

        private void ShowEdid(byte[] raw, string path)
        {
            SetEdidSource(path);
            string error = EdidEngine.ValidateForMs2133(raw);
            if (error == null) _activeEdid = raw;
            else _hexView = false;
            _edidBadge.SetBadge(error == null ? "校验通过" : "校验失败", error == null ? Theme.Accent : Theme.Danger);
            var info = EdidEngine.Parse(raw);
            var sb = new StringBuilder();
            if (error != null) sb.AppendLine(error + "\r\n");
            if (info.ValidLength)
            {
                sb.AppendFormat("首选时序       {0}\r\n\r\n", info.PreferredSummary);
                sb.AppendFormat("显示名称       {0}  /  {1}\r\n", info.DisplayName, info.Manufacturer);
                sb.AppendFormat("产品代码       0x{0:X4}  /  {1}\r\n生产日期       {2} 年第 {3} 周\r\n", info.ProductCode, info.SerialString, info.ManufactureYear, info.ManufactureWeek);
                sb.AppendFormat("最高像素时钟   {0:0.00} MHz\r\n", info.MaxTimingPclkMHz);
                sb.AppendFormat("HDMI 1.4       {0} MHz\r\nHDMI 2.0       {1} MHz\r\n", info.Hdmi14MaxTmdsMHz, info.Hdmi20MaxTmdsMHz);
                sb.AppendFormat("音频           {0}\r\n4K 时序        {1}\r\n\r\n", info.HasAudio ? "开启" : "关闭", info.Has4KRisk ? "有" : "无");
                foreach (var timing in info.Timings) sb.AppendLine(timing.ToString());
                sb.AppendLine("\r\nSHA-256\r\n" + info.Sha256 + "\r\n");
            }
            else sb.AppendLine("实际长度    " + raw.Length + " B");
            _edidSummary = sb.ToString();
            _edidHex = EdidEngine.FormatHexDump(raw);
            RenderEdid();
            UpdateFileActions();
        }

        private void ImportEdid()
        {
            using (var open = new OpenFileDialog { Filter = "EDID 文件|*.bin;*.edid;*.dat|所有文件|*.*" })
            {
                if (open.ShowDialog(this) != DialogResult.OK) return;
                LoadEdid(open.FileName);
            }
        }

        private void LoadEdid(string path)
        {
            // Keep file analysis separate from the editable draft, including on invalid input.
            SetEdidSource(path);
            try
            {
                if (new FileInfo(path).Length > 512)
                    throw new InvalidDataException("请选择 128、256、384 或 512 字节的 EDID 文件。");
                var input = EdidEngine.ImportExternalEdid(File.ReadAllBytes(path));
                if (!input.Success) throw new InvalidDataException(input.Error);
                if (input.UseRawBytesDirectly) ShowEdid(input.Raw256Bytes, path);
                else
                {
                    var options = new EdidBuildOptions {
                        Manufacturer = input.Manufacturer, DisplayName = input.DisplayName, ProductCode = input.ProductCode,
                        SerialString = input.SerialString, SerialNumber = input.SerialNumber, ManufactureYear = input.ManufactureYear,
                        ManufactureWeek = input.ManufactureWeek, PhysicalWidthMm = input.PhysicalWidthMm,
                        PhysicalHeightMm = input.PhysicalHeightMm, Chromaticity = input.Chromaticity,
                        TargetWidth = (int)_edidW.Value, TargetHeight = (int)_edidH.Value, TargetRefreshHz = (double)_edidHz.Value,
                        StrictSingleMode = _strict.Checked, Include60HzFallback = _fallback.Checked, IncludeAudio = _audio.Checked,
                        UltraLowLatency240Timing = _lateScan.Checked && _edidW.Value == 1920 && _edidH.Value == 1080 && _edidHz.Value == 240
                    };
                    ShowEdid(EdidEngine.BuildEdid(options), path);
                    _edidTitle.Text = "适配预览";
                    _edidSource.Text = Path.GetFileName(path) + "   ·   已按当前时序生成 HDMI 副本";
                    _edidSummary = "适配原因  ·  " + input.AdaptReason + "\r\n\r\n" + _edidSummary;
                    RenderEdid();
                }
            }
            catch (Exception ex) { ShowEdidError(ex.Message, path); }
            Notify("已分析 EDID · " + path, _activeEdid == null ? Theme.Warning : Theme.Accent);
        }

        private void ExportEdid()
        {
            if (_activeEdid == null) return;
            string name = _importPath == null ? string.Format("MS2133-EDID-{0}x{1}-{2}Hz.bin", _edidW.Value, _edidH.Value, _edidHz.Value)
                : Path.GetFileNameWithoutExtension(_importPath) + "-copy.bin";
            using (var save = new SaveFileDialog { Filter = "EDID 二进制|*.bin", FileName = name })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                if (_importPath != null && string.Equals(Path.GetFullPath(_importPath), Path.GetFullPath(save.FileName), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请选择新文件名，保留导入的 EDID。");
                File.WriteAllBytes(save.FileName, _activeEdid);
                Notify("已导出 EDID · " + save.FileName, Theme.Accent);
            }
        }

        private void InjectEdid()
        {
            if (_activeEdid == null || FlashBusy) return;
            if (_firmware == null && !OpenFirmware()) return;
            SavePatched(Ms2133FirmwareEngine.PatchEmbeddedEdid(_firmware, _activeEdid), "EDID");
        }

        private byte[] _firmware;
        private string _firmwarePath, _originalFirmwarePath;
        private Ms2133FirmwareReport _inspection;
        private Label _firmwareName, _usbHint, _flashStatus, _flashHint;
        private StatusPill _validity;
        private StudioReport _firmwareReport;
        private TextBox _usbName;
        private ModernComboBox _strings;
        private ModernButton _open, _saveUsb, _backup, _flash, _cancelBackup, _exportReport;
        private FluentProgressBar _progress;
        private volatile bool _cancelRequested;
        private bool _erasePending;

        private Control FirmwarePage()
        {
            _open = ActionButton("打开固件", delegate { TryFileAction(delegate { OpenFirmware(); }); }, glyph: ActionGlyph.Folder);
            _buildMode = ActionButton("生成固件", ChooseMode, ButtonVariant.Primary, glyph: ActionGlyph.Firmware);
            _details = ActionButton("查看详情", delegate { using (var dialog = FirmwareDetails()) dialog.ShowDialog(this); });
            _exportImage = ActionButton("导出固件", delegate { TryFileAction(ExportImage); }, glyph: ActionGlyph.Download);
            _validity = new StatusPill();
            _validity.SetBadge("未加载", Theme.TextMuted);
            _firmwareName = Hint("请先双读备份，或打开本地 .bin 或 .rom 固件。");
            _firmwareReport = Output();
            _firmwareReport.Font = Theme.FontCode;
            _exportReport = ActionButton("导出报告", delegate { ExportText(_firmwareReport.Text, "firmware"); });
            var report = Card(Rows(12, new[] { 36, 24, -1, 36 },
                Columns(8, new[] { -1, 92, 90, 90 }, Heading("固件分析"), _validity, _open, _buildMode),
                _firmwareName, ReportSurface(_firmwareReport, StudioPage.Firmware, "拖放固件文件到这里",
                    "检查容器、校验和、EDID 和 USB 描述符", _open),
                Columns(8, new[] { 96, -1, 94, 94 }, _details, null, _exportReport, _exportImage)));

            _strings = Combo("选择 USB 描述符");
            _strings.SelectedIndexChanged += delegate
            {
                var item = _strings.SelectedItem as UsbStringEntry;
                _usbName.Text = item == null ? "" : item.Value.TrimEnd();
                UpdateFileActions();
            };
            _usbName = Edit("", "替换名称");
            _usbName.TextChanged += delegate { UpdateFileActions(); };
            _usbHint = Hint("");
            _saveUsb = ActionButton("另存固件副本", delegate { TryFileAction(SaveUsbName); });
            var usb = Card(Rows(10, new[] { 28, 34, 34, -1, 36 }, Heading("USB 名称"),
                _strings, new InputFrame(_usbName), _usbHint, _saveUsb));

            _backup = ActionButton("双读备份", RunBackup, glyph: ActionGlyph.Download);
            _flash = ActionButton("写入设备", RunFlash, ButtonVariant.Danger, glyph: ActionGlyph.Upload);
            _cancelBackup = ActionButton("取消备份", delegate
            {
                _cancelRequested = true;
                _cancelBackup.Enabled = false;
                _flashStatus.Text = "正在取消备份…";
            }, ButtonVariant.Ghost);
            _progress = new FluentProgressBar();
            _flashStatus = Hint("暂无设备任务");
            _flashHint = Hint("");
            var device = Card(Rows(10, new[] { 32, -1, 38, 10, 48 },
                Columns(6, new[] { -1, 90, 90 }, Heading("设备维护"), _cancelBackup,
                    ActionButton("备份目录", delegate
                    {
                        TryFileAction(delegate { System.Diagnostics.Process.Start(Ms2133HidBackend.GetBackupDirectory()); });
                    }, ButtonVariant.Ghost)), _flashHint,
                Columns(10, new[] { -1, -1 }, _backup, _flash), _progress, _flashStatus));
            return Columns(16, new[] { -1, 336 }, report, Rows(14, new[] { 234, -1 }, usb, device));
        }

        private void UpdateFileActions()
        {
            if (!_ready) return;
            bool valid = _inspection != null && _inspection.IsValidContainer;
            bool connected = Device != null;
            bool streaming = _captureEngine.IsRunning;
            _open.Enabled = _buildMode.Enabled = !FlashBusy;
            _details.Enabled = _inspection != null;
            _exportImage.Enabled = valid && !FlashBusy;
            _exportReport.Enabled = _inspection != null;
            _saveEdid.Enabled = _activeEdid != null;
            _inject.Enabled = _activeEdid != null && !FlashBusy && (_inspection == null || (valid && _inspection.EmbeddedEdidOffset >= 0));
            _baseName.Text = _inspection == null ? "注入时可选择基准固件" :
                !valid ? "当前固件校验失败，请在「固件管理」更换文件。" :
                _inspection.EmbeddedEdidOffset < 0 ? "当前固件没有可替换的 EDID，请更换固件。" :
                "基准固件   ·   " + Path.GetFileName(_firmwarePath);

            _strings.Enabled = valid && !FlashBusy && _strings.Items.Count > 0;
            var item = _strings.SelectedItem as UsbStringEntry;
            string name = _usbName.Text.Trim();
            bool fits = item != null && IsPrintable(name) && name.Length <= item.MaxChars;
            _usbName.Enabled = _strings.Enabled && item != null;
            _saveUsb.Enabled = _usbName.Enabled && fits && name != item.Value.TrimEnd();
            _usbHint.Text = !valid ? "加载校验通过的固件后可修改" :
                item == null ? "未找到可修改的 USB 字符串" :
                string.Format("可打印 ASCII 字符   ·   {0} / {1}", name.Length, item.MaxChars);
            _usbHint.ForeColor = item != null && !fits ? Theme.Warning : Theme.TextMuted;
            _flash.Enabled = connected && valid && !Busy && !streaming;
            _cancelBackup.Visible = _operation == Operation.Backup || (_operation == Operation.Flash && !_erasePending);
            _cancelBackup.Enabled = !_cancelRequested;
            _flashHint.Text = FlashBusy ? "任务进行中，请保持设备连接与供电。" :
                !connected ? "连接采集卡后可双读备份或写入固件。" :
                streaming ? "请先停止采集，再备份或写入固件。" :
                !valid ? "可备份当前设备，写入前需加载有效固件。" : "写入前自动双读备份。请勿断电或拔线。";
        }

        private const string FirmwareFilter = "MS2133 固件|*.bin;*.rom|所有文件|*.*";

        private bool OpenFirmware()
        {
            using (var open = new OpenFileDialog { Filter = FirmwareFilter })
            {
                if (open.ShowDialog(this) != DialogResult.OK) return false;
                ReadFirmware(open.FileName);
                return true;
            }
        }

        private void ReadFirmware(string path)
        {
            if (FlashBusy) return;
            LoadFirmware(File.ReadAllBytes(path), path);
        }

        private string DroppedFile(DragEventArgs e)
        {
            if (_currentPage != StudioPage.Edid && (_currentPage != StudioPage.Firmware || FlashBusy)) return null;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length != 1) return null;
            var ext = Path.GetExtension(paths[0]).ToLowerInvariant();
            if (_currentPage == StudioPage.Edid && ext == ".dat") return paths[0];
            return ext == ".bin" || ext == (_currentPage == StudioPage.Edid ? ".edid" : ".rom") ? paths[0] : null;
        }

        private void FileDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = DroppedFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void FileDragDrop(object sender, DragEventArgs e)
        {
            string path = DroppedFile(e);
            if (path == null) return;
            TryFileAction(delegate
            {
                if (_currentPage == StudioPage.Edid) LoadEdid(path);
                else ReadFirmware(path);
            });
        }

        private void LoadFirmware(byte[] bytes, string path)
        {
            var report = Ms2133FirmwareEngine.Inspect(bytes);
            _firmwareReport.Text = Ms2133FirmwareEngine.FormatReportText(report);
            _inspection = report;
            _firmware = bytes;
            _firmwarePath = _originalFirmwarePath = path;
            _firmwareName.Text = string.Format("{0}    ·    {1:N0} B", Path.GetFileName(path), bytes.Length);
            _tips.SetToolTip(_firmwareName, path);
            _validity.SetBadge(report.IsValidContainer ? "校验通过" : "校验失败", report.IsValidContainer ? Theme.Accent : Theme.Danger);
            _usbName.Clear();
            _strings.Items.Clear();
            foreach (var item in report.UsbStrings) _strings.Items.Add(item);
            if (_strings.Items.Count != 0) _strings.SelectedIndex = 0;
            UpdateFileActions();
            Notify("已分析 " + Path.GetFileName(path) + "  ·  " + report.ValidationSummary, report.IsValidContainer ? Theme.Accent : Theme.Warning);
        }

        private void SaveUsbName()
        {
            if (!_saveUsb.Enabled) return;
            var item = (UsbStringEntry)_strings.SelectedItem;
            SavePatched(Ms2133FirmwareEngine.PatchUsbStringInPlace(_firmware, item, _usbName.Text.Trim()), "USB");
        }

        private void SavePatched(byte[] patched, string suffix)
        {
            using (var save = new SaveFileDialog { Filter = "MS2133 固件|*.bin",
                FileName = Path.GetFileNameWithoutExtension(_firmwarePath) + "-" + suffix + ".bin" })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                CheckFirmwareDestination(save.FileName);
                string originalPath = _originalFirmwarePath;
                File.WriteAllBytes(save.FileName, patched);
                LoadFirmware(patched, save.FileName);
                _originalFirmwarePath = originalPath;
                Notify("已另存并加载固件副本 · " + save.FileName, Theme.Accent);
            }
        }

        private void FlashProgress(int percent, string message)
        {
            // At the end of the second read, close the cancellation window before erasing.
            if (percent == 40)
                Invoke(new Action(delegate
                {
                    if (_operation != Operation.Flash) return;
                    _erasePending = true;
                    _cancelBackup.Visible = false;
                }));
            BeginInvoke(new Action(delegate
            {
                if (!FlashBusy || _cancelRequested) return;
                _progress.Value = Math.Max(0, Math.Min(100, percent));
                _flashStatus.Text = message;
            }));
        }

        private void RunBackup()
        {
            var device = Device;
            if (device == null || _captureEngine.IsRunning || Busy) return;
            using (var save = new SaveFileDialog { Filter = "整片 SPI Flash 备份|*.bin",
                InitialDirectory = Ms2133HidBackend.GetBackupDirectory(),
                FileName = "MS2133-stock-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bin" })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                string path = save.FileName;
                SwitchPage(StudioPage.Firmware);
                _cancelRequested = false;
                _progress.Value = 0;
                _flashStatus.Text = "准备读取 SPI Flash…";
                RunTask(Operation.Backup, "双读备份", delegate
                {
                    byte[] id;
                    byte[] image = Ms2133HidBackend.BackupFlashDoubleRead(device, FlashProgress, () => _cancelRequested, out id);
                    if (_cancelRequested) throw new OperationCanceledException();
                    File.WriteAllBytes(path, image);
                    return Tuple.Create(image, id, Ms2133HidBackend.ComputeSha256Hex(image));
                }, delegate(Tuple<byte[], byte[], string> result)
                {
                    LoadFirmware(result.Item1, path);
                    _progress.Value = 100;
                    _flashStatus.Text = "双读一致   ·   JEDEC " + BitConverter.ToString(result.Item2);
                    AppendLog("备份 SHA-256 " + result.Item3);
                    Notify("已完成双读备份 · " + path, Theme.Accent);
                });
            }
        }

        private void RunFlash()
        {
            var device = Device;
            if (device == null || Busy || _captureEngine.IsRunning || _inspection == null || !_inspection.IsValidContainer) return;
            string backup = Path.Combine(Ms2133HidBackend.GetBackupDirectory(),
                "MS2133-before-flash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bin");
            if (!Confirm("确认写入 MS2133 固件",
                "目标设备    " + device + "\r\n固件文件    " + _firmwarePath + "\r\n备份位置    " + backup + "\r\n\r\n" +
                "写入前将双读备份整片 Flash，仅更新前 0x18034 字节内有差异的扇区，保留尾区。" +
                "第 0 扇区最后写入，每个扇区写完后回读校验。\r\n\r\n" +
                "中途断电或拔线可能导致设备无法启动。请确认已备好 CH341A 等恢复工具，是否继续？", "确认写入")) return;

            byte[] candidate = (byte[])_firmware.Clone();
            _erasePending = false;
            _cancelRequested = false;
            _progress.Value = 0;
            _flashStatus.Text = "准备刷写前备份…";
            AppendLog("写入文件 " + _firmwarePath + "，备份到 " + backup);
            RunTask(Operation.Flash, "固件写入",
                () => Ms2133HidBackend.FlashContainerSafe(device, candidate, backup, FlashProgress, () => _cancelRequested),
                delegate(string message)
                {
                    _progress.Value = 100;
                    _flashStatus.Text = message;
                    Notify(message, Theme.Accent);
                });
        }
    }
}
