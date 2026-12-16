using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MS2133Studio
{
    public partial class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static readonly string[] Titles = {
            "设备总览", "实时预览", "画面裁剪", "寄存器", "EDID 编辑", "固件管理", "操作日志", "延迟测试"
        };
        private static readonly string[] Descriptions = {
            "查看连接状态与最近一次检测结果", "选择视频源，预览画面或测量采集性能",
            "拖动选区调整位置，检查后再应用到设备", "对比两次快照，或读写单个寄存器",
            "生成显示参数或分析本地 EDID 文件", "分析本地镜像，备份或更新设备固件",
            "筛选、复制或导出本次运行的记录", "测量端到端延迟，检查横线与画面左侧异常"
        };

        private readonly List<NavButton> _nav = new List<NavButton>();
        private readonly List<Control> _pages = new List<Control>();
        private readonly ToolTip _tips = new StudioToolTip();
        private readonly Timer _previewTimer = new Timer { Interval = 22 };
        private readonly CapturePreviewEngine _captureEngine = new CapturePreviewEngine();
        private StudioPage _currentPage;
        private readonly LatencyBenchControl _latency = new LatencyBenchControl();
        protected virtual bool Offline { get { return false; } }
        private Label _pageTitle, _pageDescription, _status, _streamStatus;
        private ModernButton _refresh, _streamShortcut;
        private ModernComboBox _hidSelector;
        private StatusPill _hidBadge;
        private bool _ready, _updatingDevices, _narrow;

        private enum Operation { None, Scan, Probe, Hid, Backup, Flash }
        private Operation _operation;
        private bool Busy { get { return _operation != Operation.None; } }
        private bool FlashBusy { get { return _operation == Operation.Backup || _operation == Operation.Flash; } }
        private Ms2133HidDeviceInfo Device { get { return _hidSelector.SelectedItem as Ms2133HidDeviceInfo; } }

        public MainForm()
        {
            Text = "MS2133 AutoCrop Studio";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontBody;
            DoubleBuffered = true;
            var work = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            MinimumSize = Fit(Theme.Sz(940, 580), work);
            Size = Fit(Theme.Sz(1290, 828), work);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildShell();
            AllowDrop = true;
            DragEnter += FileDragEnter;
            DragDrop += FileDragDrop;
            _ready = true;
            SwitchPage(StudioPage.Dashboard);
            ResetDiagnostics();
            UpdateCrop();
            RebuildEdidPreview();
            UpdateActions();
            _previewTimer.Tick += PreviewTimer_Tick;
        }

        private static Size Fit(Size preferred, Size limit)
        {
            return new Size(Math.Min(preferred.Width, limit.Width), Math.Min(preferred.Height, limit.Height));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int val = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int)) != 0)
                    DwmSetWindowAttribute(Handle, 19, ref val, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AppendLog("MS2133 AutoCrop Studio 已启动");
            if (!Offline) RefreshHidDevices();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_latency.IsRunning) _latency.StopIfRunning();
            if (Busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (FlashBusy) SwitchPage(StudioPage.Firmware);
                Notify("设备任务进行中，请等待完成后再关闭窗口。", Theme.Warning);
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pollTimer.Dispose();
                _previewTimer.Dispose();
                _captureEngine.Dispose();
                _tips.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildShell()
        {
            _pageTitle = LabelFor("", Theme.FontTitle);
            _pageDescription = Hint("");
            _hidSelector = Combo("HID 设备");
            _hidSelector.Items.Add("未检测到 MS2133");
            _hidSelector.SelectedIndex = 0;
            _hidSelector.SelectedIndexChanged += delegate { if (!_updatingDevices) OnDeviceChanged(); };
            _hidBadge = new StatusPill();
            _refresh = ActionButton("刷新设备", delegate
            {
                if (_currentPage != StudioPage.Latency) RefreshHidDevices();
                else if (_latency.IsRunning) Notify("请先停止测试。", Theme.Warning);
                else if (!Offline) _latency.InitializeDevices(_sources.SelectedIndex, _formats.SelectedIndex);
            });
            _refresh.Glyph = ActionGlyph.Refresh;
            _tips.SetToolTip(_refresh, "重新扫描设备或视频源");

            var heading = Rows(0, new[] { -1, 24 }, _pageTitle, _pageDescription);
            var header = Columns(12, new[] { -5, 98, -4, 96 },
                heading,
                Centered(_hidBadge), Centered(_hidSelector), Centered(_refresh));
            _status = Hint("就绪");
            var footer = Columns(12, new[] { -1, 174 }, _status,
                Hint("Alt + 1 – 8    切换页面", ContentAlignment.MiddleRight));

            var host = new Panel();
            _pages.Add(OverviewPage());
            _pages.Add(PreviewPage());
            _pages.Add(CropPage());
            _pages.Add(RegistersPage());
            _pages.Add(EdidPage());
            _pages.Add(FirmwarePage());
            _pages.Add(LogsPage());
            _pages.Add(_latency);
            foreach (var page in _pages)
            {
                page.Dock = DockStyle.Fill;
                page.Visible = false;
                host.Controls.Add(page);
            }

            var main = Rows(0, new[] { 60, 16, -1, 40 }, header, null, host, footer);
            main.Padding = Theme.Pad(24, 16, 24, 0);
            var rail = BuildNavigation();
            var shell = Columns(0, new[] { 192, -1 }, rail, main);
            var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            Theme.ApplyDarkScrollbars(viewport);
            viewport.Controls.Add(shell);
            // Use an icon rail on narrow windows. Scroll only when the display itself is too small.
            var minimum = Theme.Sz(910, 570);
            viewport.AutoScrollMinSize = minimum;
            viewport.ClientSizeChanged += delegate
            {
                Size size = new Size(Math.Max(minimum.Width, viewport.ClientSize.Width),
                    Math.Max(minimum.Height, viewport.ClientSize.Height));
                bool compact = size.Height < Theme.S(680);
                _narrow = size.Width < Theme.S(1050);
                shell.SuspendLayout();
                shell.ColumnStyles[0].Width = Theme.S(_narrow ? 74 : 192);
                shell.Size = size;
                _pageDescription.Visible = !compact;
                heading.RowStyles[2].Height = Theme.S(compact ? 0 : 24);
                main.Padding = compact || _narrow ? Theme.Pad(14, 6, 14, 0) : Theme.Pad(24, 16, 24, 0);
                main.RowStyles[0].Height = Theme.S(compact ? 40 : 60);
                main.RowStyles[2].Height = Theme.S(compact ? 6 : 16);
                main.RowStyles[6].Height = Theme.S(compact ? 30 : 40);
                _overview.RowStyles[0].Height = Theme.S(compact ? 148 : 172);
                _overview.RowStyles[2].Height = Theme.S(compact ? 104 : 114);
                _streamStatus.Visible = !_narrow;
                UpdateStreamShortcut();
                shell.ResumeLayout();
            };
            Controls.Add(viewport);
        }

        private TableLayoutPanel BuildNavigation()
        {
            var name = Rows(0, new[] { 28, 20 }, LabelFor("AutoCrop", Theme.FontBrand), Hint("MS2133  Studio"));
            var brand = Columns(12, new[] { 36, -1 }, new StudioMark(), name);
            brand.Padding = Theme.Pad(7, 0, 0, 0);
            for (int i = 0; i < Titles.Length; i++)
            {
                var page = (StudioPage)i;
                var button = new NavButton { Text = Titles[i], Page = page };
                button.Click += delegate { SwitchPage(page); };
                _tips.SetToolTip(button, Titles[i] + "    Alt + " + (i + 1));
                _nav.Add(button);
            }
            _streamStatus = Hint("采集未启动", ContentAlignment.MiddleCenter);
            _streamShortcut = ActionButton("打开预览", delegate
            {
                if (_captureEngine.IsRunning) TogglePreviewStream();
                else SwitchPage(StudioPage.Preview);
            });
            var workspace = Hint("    工作台");
            var tools = Hint("    高级工具");
            var rail = Rows(4, new[] { 52, 24, 26, 41, 41, 41, 14, 26, 41, 41, 41, 41, 41, -1, 26, 36 },
                brand, null, workspace, _nav[0], _nav[1], _nav[2], null,
                tools, _nav[3], _nav[4], _nav[5], _nav[6], _nav[7], null, _streamStatus, _streamShortcut);
            rail.Padding = Theme.Pad(14, 22, 14, 20);
            rail.BackColor = Theme.BgSidebar;
            rail.SizeChanged += delegate
            {
                bool compact = rail.Height < Theme.S(640);
                rail.Padding = compact ? Theme.Pad(14, 8, 14, 8) : Theme.Pad(14, 22, 14, 20);
                rail.RowStyles[2].Height = Theme.S(compact ? 2 : 24);
                rail.RowStyles[12].Height = Theme.S(compact ? 0 : 14);
                workspace.Visible = tools.Visible = !_narrow;
                name.Visible = !_narrow;
            };
            return rail;
        }

        private void SwitchPage(StudioPage next)
        {
            if (_currentPage == StudioPage.Latency && next != _currentPage && _latency.IsRunning)
            {
                Notify("测试进行中，请先停止测试再切换页面。", Theme.Warning);
                return;
            }
            if (next == StudioPage.Latency && !Offline)
            {
                if (Busy) { Notify("设备任务结束后可开始延迟测试。", Theme.Warning); return; }
                if (_captureEngine.IsRunning)
                {
                    if (!Confirm("切换采集任务", "延迟测试需要独占视频源，是否停止当前采集？", "停止采集")) return;
                    TogglePreviewStream();
                }
                _latency.EnsureInitialized(_sources.SelectedIndex, _formats.SelectedIndex);
            }
            if (_currentPage == StudioPage.Preview && next != _currentPage && _stopOnLeave.Checked && _captureEngine.IsRunning)
                TogglePreviewStream();
            _currentPage = next;
            _pageTitle.Text = Titles[(int)next];
            _pageDescription.Text = Descriptions[(int)next];
            for (int i = 0; i < _pages.Count; i++)
            {
                bool active = i == (int)next;
                _pages[i].Visible = active;
                _nav[i].Active = active;
                _nav[i].Invalidate();
            }
            UpdateActions();
            if (!Offline && next == StudioPage.Preview && !_videoEnumerated && !FlashBusy) RefreshCaptureDevices();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            int index = (int)(keyData & Keys.KeyCode) - (int)Keys.D1;
            if ((keyData & Keys.Modifiers) == Keys.Alt && index >= 0 && index < _pages.Count)
            {
                SwitchPage((StudioPage)index);
                return true;
            }
            if (keyData == Keys.F5)
            {
                if (_currentPage == StudioPage.Latency)
                {
                    if (!Offline && !Busy) _latency.InitializeDevices(_sources.SelectedIndex, _formats.SelectedIndex);
                }
                else if (_currentPage == StudioPage.Preview) _refreshVideo.PerformClick();
                else _refresh.PerformClick();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F) && _currentPage == StudioPage.Logs)
            {
                _logFilter.Focus();
                _logFilter.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void UpdateActions()
        {
            if (!_ready) return;
            bool connected = Device != null;
            bool canUseHid = connected && !Busy;
            bool running = _captureEngine.IsRunning;
            _latency.Enabled = !Busy;
            bool benchPage = _currentPage == StudioPage.Latency;
            _hidSelector.Enabled = !Busy && connected && !benchPage;
            _refresh.Enabled = !Busy;
            _refresh.Text = _operation == Operation.Scan ? "扫描中…" : benchPage ? "刷新视频源" : "刷新设备";
            _probe.Enabled = canUseHid;
            _backup.Enabled = _overviewBackup.Enabled = canUseHid && !running;
            _sharpenOff.Enabled = _sharpenOn.Enabled = canUseHid;
            _snapshotA.Enabled = _snapshotB.Enabled = _regRead.Enabled = _regWrite.Enabled = canUseHid;
            _diff.Enabled = _snapA != null && _snapB != null;
            _livePan.Enabled = canUseHid;
            _applyCrop.Enabled = canUseHid && _cropValid;
            _regAddress.Enabled = _regValue.Enabled = _operation != Operation.Hid;
            UpdateStreamShortcut();
            UpdatePreviewActions();
            UpdateFileActions();
        }

        private void UpdateStreamShortcut()
        {
            bool running = _captureEngine.IsRunning;
            _streamShortcut.Text = running ? (_narrow ? "停止" : "停止采集") : (_narrow ? "预览" : "打开预览");
            _streamShortcut.Glyph = running ? ActionGlyph.Stop : ActionGlyph.Play;
            _streamShortcut.Variant = running ? ButtonVariant.Danger : ButtonVariant.Secondary;
            _streamStatus.ForeColor = running ? Theme.Accent : Theme.TextMuted;
            _streamStatus.Text = running ? (_benchmark.Checked ? "压测运行中" : "预览运行中") : "采集未启动";
        }

        // Serialize device requests. Only the UI thread reads or changes form state.
        private void RunTask<T>(Operation operation, string title, Func<T> work, Action<T> complete)
        {
            if (Busy) return;
            _operation = operation;
            UpdateActions();
            Notify(title + "…", Theme.Blue);
            Task.Factory.StartNew(work, System.Threading.CancellationToken.None,
                TaskCreationOptions.None, TaskScheduler.Default).ContinueWith(delegate(Task<T> task)
            {
                Exception error = task.IsFaulted ? task.Exception.GetBaseException() : null;
                if (IsDisposed || Disposing) return;
                _operation = Operation.None;
                if (error != null || task.IsCanceled)
                {
                    string message = error == null || error is OperationCanceledException
                        ? "操作已取消" : title + "失败 · " + error.Message;
                    if (operation == Operation.Backup || operation == Operation.Flash) _flashStatus.Text = message;
                    if (operation == Operation.Scan) SetDevices(new List<Ms2133HidDeviceInfo>(), null);
                    if (operation == Operation.Probe || operation == Operation.Scan)
                        _hidBadge.SetBadge("检测失败", Theme.Danger);
                    Notify(message, error is OperationCanceledException ? Theme.Warning : Theme.Danger);
                }
                else complete(task.Result);
                UpdateActions();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void Notify(string message, Color color)
        {
            _status.Text = message;
            _status.ForeColor = color;
            _tips.SetToolTip(_status, message);
            AppendLog(message);
        }

        private void TryFileAction(Action action)
        {
            try { action(); }
            catch (Exception ex) { Notify("操作失败 · " + ex.Message, Theme.Danger); }
        }

        private void CopyText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            TryFileAction(delegate
            {
                Clipboard.SetText(text);
                Notify("已复制到剪贴板", Theme.Accent);
            });
        }

        private void ExportText(string text, string name)
        {
            TryFileAction(delegate
            {
                using (var dialog = new SaveFileDialog { Filter = "文本文件|*.txt",
                    FileName = "MS2133-" + name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    File.WriteAllText(dialog.FileName, text, Encoding.UTF8);
                    Notify("已导出到 " + dialog.FileName, Theme.Accent);
                }
            });
        }

        private static StudioDialog Confirmation(string title, string body, string action)
        {
            int textHeight = TextRenderer.MeasureText(body, Theme.FontBody, Theme.Sz(434, 1000),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            int height = Math.Max(190, Math.Min(470, (int)Math.Ceiling(textHeight / Theme.Scale) + 172));
            var dialog = new StudioDialog(title, 542, height, true);
            var cancel = ActionButton("取消", delegate { dialog.DialogResult = DialogResult.Cancel; });
            var proceed = ActionButton(action, delegate { dialog.DialogResult = DialogResult.Yes; }, ButtonVariant.Danger);
            var message = new StudioReport { Font = Theme.FontBody, Text = body, ForeColor = Theme.TextPrimary,
                TabStop = false, AccessibleName = title };
            var content = Card(Rows(16, new[] { -1, 38 }, ConsoleBox(message),
                Columns(10, new[] { -1, 94, 112 }, null, cancel, proceed)));
            content.Dock = DockStyle.Fill;
            dialog.Controls.Add(content);
            dialog.CancelButton = cancel;
            dialog.AcceptButton = cancel;
            dialog.Shown += delegate { cancel.Focus(); };
            return dialog;
        }

        private bool Confirm(string title, string body, string action = "确认写入")
        {
            using (var dialog = Confirmation(title, body, action))
                return dialog.ShowDialog(this) == DialogResult.Yes;
        }

        private readonly List<string> _logLines = new List<string>();
        private int _matchingLogs;
        private StudioReport _logs;
        private TextBox _logFilter;
        private Label _logCount;
        private ModernButton _copyLogs, _exportLogs, _clearLogs;

        private Control LogsPage()
        {
            _logs = Output();
            _logFilter = Edit("", "搜索日志");
            _logFilter.TextChanged += delegate { FilterLogs(); };
            _logCount = Hint("");
            _copyLogs = ActionButton("复制结果", delegate { CopyText(_logs.Text); }, glyph: ActionGlyph.Copy);
            _exportLogs = ActionButton("导出文本", delegate { ExportText(_logs.Text, "log"); }, ButtonVariant.Primary, glyph: ActionGlyph.Download);
            _clearLogs = ActionButton("清空全部", delegate
            {
                if (!Confirm("清空本次日志", "将清除全部记录，包括筛选后隐藏的内容。确定继续吗？", "清空全部")) return;
                _logLines.Clear();
                _logFilter.Clear();
                FilterLogs();
                _status.Text = "已清空日志";
                _status.ForeColor = Theme.TextMuted;
                _tips.SetToolTip(_status, _status.Text);
            }, ButtonVariant.Ghost);
            var tools = Columns(10, new[] { 76, -1, 114, 100, 100, 92 }, Hint("搜索日志"), new InputFrame(_logFilter, true),
                _logCount, _copyLogs, _exportLogs, _clearLogs);
            FilterLogs();
            return Card(Rows(16, new[] { 36, -1, 22 }, tools, ConsoleBox(_logs),
                Hint("Ctrl + F 聚焦搜索框，复制和导出仅包含当前显示的记录。")));
        }

        private void AppendLog(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "    " + message;
            _logLines.Add(line);
            if (line.IndexOf(_logFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _matchingLogs++;
                _logs.AppendText(line + Environment.NewLine);
                _logs.ScrollToCaret();
            }
            UpdateLogCount();
        }

        private void FilterLogs()
        {
            var sb = new StringBuilder();
            _matchingLogs = 0;
            string query = _logFilter.Text.Trim();
            foreach (var line in _logLines)
            {
                if (line.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _matchingLogs++;
                sb.AppendLine(line);
            }
            _logs.Text = sb.ToString();
            _logs.SelectionStart = _logs.TextLength;
            _logs.ScrollToCaret();
            UpdateLogCount();
        }

        private void UpdateLogCount()
        {
            _logCount.Text = string.Format("{0} / {1} 条", _matchingLogs, _logLines.Count);
            _copyLogs.Enabled = _exportLogs.Enabled = _matchingLogs != 0;
            _clearLogs.Enabled = _logLines.Count != 0;
        }

        // Positive tracks use logical pixels. Negative tracks share the remaining space by weight.
        private static TableLayoutPanel Grid(bool rows, int gap, int[] sizes, Control[] cells)
        {
            if (sizes.Length != cells.Length) throw new ArgumentException("布局尺寸与控件数量不一致");
            int tracks = sizes.Length * 2 - 1;
            var grid = new TableLayoutPanel { ColumnCount = rows ? 1 : tracks, RowCount = rows ? tracks : 1 };
            grid.SuspendLayout();
            if (rows) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            else grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < tracks; i++)
            {
                int size = (i % 2 == 1) ? gap : sizes[i / 2];
                var type = size < 0 ? SizeType.Percent : SizeType.Absolute;
                int value = size < 0 ? -size : Theme.S(size);
                if (rows) grid.RowStyles.Add(new RowStyle(type, value));
                else grid.ColumnStyles.Add(new ColumnStyle(type, value));
                if (i % 2 == 1 || cells[i / 2] == null) continue;
                var child = cells[i / 2];
                child.Dock = DockStyle.Fill;
                child.Margin = Padding.Empty;
                child.TabIndex = i / 2;
                grid.Controls.Add(child, rows ? 0 : i, rows ? i : 0);
            }
            grid.ResumeLayout(false);
            return grid;
        }

        private static TableLayoutPanel Rows(int gap, int[] heights, params Control[] cells)
        {
            return Grid(true, gap, heights, cells);
        }

        private static TableLayoutPanel Columns(int gap, int[] widths, params Control[] cells)
        {
            return Grid(false, gap, widths, cells);
        }

        private static Control Centered(Control child)
        {
            return Rows(0, new[] { -1, 34, -1 }, null, child, null);
        }

        private static ModernCard Card(Control content, int padding = 18)
        {
            var card = new ModernCard { Padding = Theme.Pad(padding) };
            content.Dock = DockStyle.Fill;
            card.Controls.Add(content);
            return card;
        }

        private static Control ConsoleBox(StudioReport text)
        {
            return new ReportViewport(text);
        }

        private static Control ReportSurface(StudioReport text, StudioPage icon, string title, string description,
            ModernButton action = null)
        {
            var panel = ConsoleBox(text);
            var empty = new ReportPrompt(icon, title, description) { Dock = DockStyle.Fill };
            if (action != null)
            {
                empty.Cursor = Cursors.Hand;
                empty.Click += delegate { action.PerformClick(); };
            }
            panel.Controls.Add(empty);
            text.Visible = false;
            text.TextChanged += delegate
            {
                text.Visible = text.TextLength > 0;
                empty.Visible = text.TextLength == 0;
            };
            return panel;
        }

        private static Label LabelFor(string text, Font font, ContentAlignment alignment = ContentAlignment.MiddleLeft)
        {
            return new Label { Text = text, Font = font, TextAlign = alignment, AutoEllipsis = true,
                UseMnemonic = false, ForeColor = Theme.TextPrimary };
        }

        private static Label Hint(string text, ContentAlignment alignment = ContentAlignment.MiddleLeft)
        {
            var label = LabelFor(text, Theme.FontSmall, alignment);
            label.ForeColor = Theme.TextMuted;
            return label;
        }

        private static Label Heading(string text) { return LabelFor(text, Theme.FontH2); }

        private static ModernButton ActionButton(string text, Action click, ButtonVariant style = ButtonVariant.Secondary, ActionGlyph glyph = ActionGlyph.None)
        {
            var button = new ModernButton { Text = text, Variant = style, Glyph = glyph };
            button.Click += delegate { click(); };
            return button;
        }

        private static ModernComboBox Combo(string name)
        {
            return new ModernComboBox { AccessibleName = name, DropDownWidth = Theme.S(420), MaxDropDownItems = 12 };
        }

        private static TextBox Edit(string text, string name)
        {
            return new TextBox { AccessibleName = name, Text = text, BorderStyle = BorderStyle.None,
                BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, Font = Theme.FontMono };
        }

        private static StudioReport Output()
        {
            return new StudioReport();
        }

        private static StudioStepper Number(int value, int min, int max, int step)
        {
            return new StudioStepper(value, min, max, step);
        }

        private static Control Field(string label, Control editor)
        {
            editor.AccessibleName = label;
            return Rows(4, new[] { 20, -1 }, Hint(label), editor is TextBox ? new InputFrame(editor) : editor);
        }
    }
}
