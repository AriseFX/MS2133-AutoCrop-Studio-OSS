using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace MS2133Studio
{
    public partial class MainForm
    {
        private static readonly Size[] Presets = {
            new Size(640, 480), new Size(640, 640), new Size(512, 512), new Size(416, 416),
            new Size(320, 320), new Size(256, 256)
        };
        private StudioStepper _inW, _inH, _cropW, _cropH, _cropX, _cropY;
        private ModernComboBox _cropPreset;
        private ModernButton _applyCrop, _togglePlan, _exportPlan;
        private FluentToggleSwitch _panOnly, _disableSharp, _livePan;
        private Label _cropHint, _cropHeading;
        private CropCanvas _canvas;
        private StudioReport _planText;
        private Control _planBox;
        private bool _cropValid, _editingCrop, _showPlan;

        private Control CropPage()
        {
            _cropHeading = Heading("选区预览");
            _togglePlan = ActionButton("查看写入表", TogglePlan);
            _exportPlan = ActionButton("导出", delegate { ExportText(CropPlan(Selection, _panOnly.Checked, _disableSharp.Checked), "ROI"); }, ButtonVariant.Ghost, glyph: ActionGlyph.Download);
            _canvas = new CropCanvas { Dock = DockStyle.Fill };
            _canvas.Moved += MoveCrop;
            _canvas.Nudged += Nudge;
            _planText = Output();
            _planBox = ConsoleBox(_planText);
            _planBox.Dock = DockStyle.Fill;
            _planBox.Visible = false;
            var viewport = new Panel();
            viewport.Controls.AddRange(new[] { _canvas, _planBox });
            var arrows = Columns(7, new[] { -1, 48, 48, 48, 48, 84 },
                Hint("微调 16 px"),
                ActionButton("←", delegate { Nudge(-16, 0); }),
                ActionButton("↑", delegate { Nudge(0, -16); }),
                ActionButton("↓", delegate { Nudge(0, 16); }),
                ActionButton("→", delegate { Nudge(16, 0); }),
                ActionButton("居中", CenterCrop, glyph: ActionGlyph.Center));
            _livePan = new FluentToggleSwitch { Text = "方向键实时写入设备" };
            _livePan.CheckedChanged += delegate
            {
                _livePan.ForeColor = _livePan.Checked ? Theme.Warning : Theme.TextPrimary;
                UpdateCrop();
            };
            var preview = Card(Rows(12, new[] { 34, -1, 36, 26 },
                Columns(8, new[] { -1, 106, 58 }, _cropHeading, _togglePlan, _exportPlan),
                viewport, arrows, Columns(6, new[] { -1, 174 }, Hint("拖动选区或点击画布定位"), _livePan)));

            _inW = Number(1920, 160, 4096, 16);
            _inH = Number(1080, 120, 2160, 8);
            _cropW = Number(640, 64, 1920, 8);
            _cropH = Number(480, 64, 1080, 4);
            _cropX = Number(640, 0, 4096, 4);
            _cropY = Number(300, 0, 2160, 2);
            _cropPreset = Combo("输出预设");
            foreach (var size in Presets) _cropPreset.Items.Add(size.Width + " × " + size.Height);
            _cropPreset.Items.Add("自定义");
            _cropPreset.SelectedIndex = 0;
            _cropPreset.SelectedIndexChanged += delegate
            {
                int index = _cropPreset.SelectedIndex;
                if (_editingCrop || index < 0 || index >= Presets.Length) return;
                _editingCrop = true;
                _cropW.Value = Presets[index].Width;
                _cropH.Value = Presets[index].Height;
                _editingCrop = false;
                CenterCrop();
            };
            foreach (var number in new[] { _inW, _inH, _cropW, _cropH, _cropX, _cropY })
                number.ValueChanged += delegate { UpdateCrop(); };
            _panOnly = new FluentToggleSwitch { LabelOnLeft = true, Text = "仅平移，不更改输出时序" };
            _disableSharp = new FluentToggleSwitch { LabelOnLeft = true, Text = "应用时同时关闭锐化", Checked = true };
            _panOnly.CheckedChanged += delegate { UpdateCrop(); };
            _disableSharp.CheckedChanged += delegate { UpdateCrop(); };
            _cropHint = Hint("");
            _applyCrop = ActionButton("应用到设备", delegate { ApplyCrop(false); }, ButtonVariant.Primary, glyph: ActionGlyph.Crop);
            var settings = Card(Rows(8, new[] { 32, 58, 34, 58, 58, 26, 26, -1, 42, 40 },
                Heading("裁剪参数"), Pair("输入宽度", _inW, "输入高度", _inH),
                Columns(8, new[] { 78, -1 }, Hint("输出预设"), _cropPreset),
                Pair("输出宽度", _cropW, "输出高度", _cropH), Pair("起点 X", _cropX, "起点 Y", _cropY),
                _panOnly, _disableSharp, null, _cropHint, _applyCrop));
            return Columns(16, new[] { -1, 334 }, preview, settings);
        }

        private static Control Pair(string left, Control first, string right, Control second)
        {
            return Columns(12, new[] { -1, -1 }, Field(left, first), Field(right, second));
        }

        private Size InputSize { get { return new Size((int)_inW.Value, (int)_inH.Value); } }
        private Rectangle Selection
        {
            get { return new Rectangle((int)_cropX.Value, (int)_cropY.Value, (int)_cropW.Value, (int)_cropH.Value); }
        }

        private void TogglePlan()
        {
            _showPlan = !_showPlan;
            _canvas.Visible = !_showPlan;
            _planBox.Visible = _showPlan;
            _togglePlan.Text = _showPlan ? "返回画布" : "查看写入表";
            _cropHeading.Text = _showPlan ? "寄存器写入表" : "选区预览";
            UpdateCrop();
        }

        private void CenterCrop()
        {
            MoveCrop((InputSize.Width - Selection.Width) / 2, (InputSize.Height - Selection.Height) / 2);
        }

        private void MoveCrop(int x, int y)
        {
            var input = InputSize;
            var roi = Selection;
            _editingCrop = true;
            _cropX.Value = Math.Max(0, Math.Min(input.Width - roi.Width, x)) & ~3;
            _cropY.Value = Math.Max(0, Math.Min(input.Height - roi.Height, y)) & ~1;
            _editingCrop = false;
            UpdateCrop();
        }

        private void Nudge(int dx, int dy)
        {
            if (_livePan.Checked && Busy) return;
            var before = Selection;
            MoveCrop(before.X + dx, before.Y + dy);
            if (_livePan.Checked && before != Selection) ApplyCrop(true);
        }

        internal static string CropError(Size input, Rectangle roi)
        {
            if (roi.Width > input.Width || roi.Height > input.Height)
                return "输出尺寸不能超过输入尺寸。";
            if (roi.X < 0 || roi.Y < 0 || roi.Right > input.Width || roi.Bottom > input.Height)
                return "选区超出输入范围，请居中或调整起点。";
            if ((roi.X & 3) != 0 || (roi.Y & 1) != 0)
                return "起点 X 需为 4 的倍数，Y 需为偶数。";
            if (roi.Width <= 0 || roi.Height <= 0 || roi.Width % 8 != 0 || roi.Height % 4 != 0)
                return "输出宽度应为 8 的倍数，高度为 4 的倍数。";
            return null;
        }

        private void UpdateCrop()
        {
            if (!_ready || _editingCrop) return;
            var roi = Selection;
            int preset = Array.IndexOf(Presets, roi.Size);
            _editingCrop = true;
            _cropPreset.SelectedIndex = preset < 0 ? Presets.Length : preset;
            _editingCrop = false;
            string error = CropError(InputSize, roi);
            _cropValid = error == null;
            _canvas.SetViewport(InputSize, roi, _cropValid);
            _cropHint.ForeColor = !_cropValid || _livePan.Checked ? Theme.Warning : Theme.TextSecondary;
            _cropHint.Text = error ?? (_livePan.Checked ? "使用方向键会立即下发平移，不改变锐化。" :
                Device == null ? "离线编辑中，连接设备后可应用。" : "请确认采集格式与输出尺寸一致。");
            _applyCrop.Enabled = _cropValid && !Busy && Device != null;
            _exportPlan.Enabled = _cropValid;
            if (_showPlan) _planText.Text = error ?? CropPlan(roi, _panOnly.Checked, _disableSharp.Checked);
        }

        private string CropPlan(Rectangle roi, bool pan, bool sharp)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("{0}    ({1}, {2})    {3} × {4}\r\n\r\n",
                pan ? "仅平移" : "硬件裁剪", roi.X, roi.Y, roi.Width, roi.Height);
            sb.AppendLine("离线估算按半宽采集、裁剪尺寸输出。实际写入时读取 HDMI 与 UVC 状态。");
            if (!pan) sb.AppendLine("B6  0xF604  = (原值 & 0xC3) | 0x04\r\nB6  0xF605  = (原值 & 0x0F) | 0x30");
            foreach (var step in Ms2133HidBackend.ComputeLiveRoiPlan(roi.X, roi.Y, roi.Width, roi.Height, pan,
                InputSize.Width, InputSize.Height, true, roi.Width, roi.Height))
                sb.AppendFormat("B6  0x{0:X4}  = 0x{1:X2}    {2}\r\n", step.Address, step.Value, step.Note);
            if (!pan) sb.AppendLine("B6  0xF632  = 0x80    H-Scaler 2x\r\nB6  0xF633  = 0x82    V-Scaler 1:1\r\nB6  0xF635 |= 0x01");
            if (sharp) sb.AppendLine("B6  0xFC8E &= 0xEE    关闭锐化\r\nB6  0xFC8F &= 0xFE");
            sb.AppendLine("B6  0xF65E  = 0x00    提交前清零\r\nB6  0xF600 |= 0x01    提交");
            if (!pan) sb.AppendLine("B6  0xF620 |= 0x01    重载缩放系数");
            return sb.ToString();
        }

        private void ApplyCrop(bool nudge)
        {
            var device = Device;
            var roi = Selection;
            if (device == null || Busy || CropError(InputSize, roi) != null) return;
            bool pan = nudge || _panOnly.Checked, sharp = !nudge && _disableSharp.Checked;
            RunTask(Operation.Hid, pan ? "应用平移" : "应用裁剪", delegate
            {
                return Ms2133HidBackend.ApplyLiveRoiCrop(device, roi.X, roi.Y, roi.Width, roi.Height, pan, sharp);
            }, message => Notify(message, Theme.Accent));
        }

        private RegisterSnapshot _snapA, _snapB;
        private ModernButton _copyReg, _exportReg, _snapshotA, _snapshotB, _diff, _regRead, _regWrite;
        private Label _infoA, _infoB;
        private TextBox _regAddress, _regValue;
        private StudioReport _regOutput;

        private Control RegistersPage()
        {
            _snapshotA = ActionButton("采集 A", delegate { TakeSnapshot(true); });
            _snapshotB = ActionButton("采集 B", delegate { TakeSnapshot(false); });
            _infoA = Hint("未采集");
            _infoB = Hint("未采集");
            _diff = ActionButton("对比 A 和 B", ShowDiff, ButtonVariant.Primary, glyph: ActionGlyph.Compare);
            var snapshots = Card(Rows(10, new[] { 28, 36, 36, 36, -1 }, Heading("寄存器快照"),
                Columns(12, new[] { 92, -1 }, _snapshotA, _infoA),
                Columns(12, new[] { 92, -1 }, _snapshotB, _infoB), _diff,
                Hint("切换采集格式后再采集 B，查看变化。")));
            _regAddress = Edit("F632", "寄存器地址");
            _regValue = Edit("82", "字节");
            _regRead = ActionButton("读取  B5", delegate { RegisterAccess(false); });
            _regWrite = ActionButton("写入  B6", delegate { RegisterAccess(true); }, ButtonVariant.Danger);
            var single = Card(Rows(12, new[] { 28, 58, 36, -1 }, Heading("单个寄存器"),
                Pair("地址  0x", _regAddress, "字节  0x", _regValue),
                Columns(12, new[] { -1, -1 }, _regRead, _regWrite),
                Hint("使用十六进制输入。写入将直接更改设备状态，请先核对地址和字节。")));
            _regOutput = Output();
            _regOutput.TextChanged += delegate
            {
                _copyReg.Enabled = _exportReg.Enabled = _regOutput.TextLength > 0;
            };
            _copyReg = ActionButton("复制", delegate { CopyText(_regOutput.Text); }, ButtonVariant.Ghost, glyph: ActionGlyph.Copy);
            _exportReg = ActionButton("导出", delegate { ExportText(_regOutput.Text, "registers"); }, glyph: ActionGlyph.Download);
            ResetSnapshots();
            var report = Card(Rows(12, new[] { 34, -1 },
                Columns(8, new[] { -1, 66, 76 }, Heading("操作结果"),
                    _copyReg, _exportReg), ReportSurface(_regOutput, StudioPage.RegisterLab,
                        "等待寄存器数据", "连接设备后采集快照，或输入地址读取单个字节。")));
            return Columns(16, new[] { 320, -1 }, Rows(14, new[] { 236, -1 }, snapshots, single), report);
        }

        private void ResetSnapshots()
        {
            _snapA = _snapB = null;
            _infoA.Text = _infoB.Text = "未采集";
            _regOutput.Clear();
            _copyReg.Enabled = _exportReg.Enabled = false;
        }

        private void TakeSnapshot(bool first)
        {
            var device = Device;
            if (device == null || Busy) return;
            string label = first ? "A" : "B";
            RunTask(Operation.Hid, "采集快照 " + label,
                () => Ms2133HidBackend.DumpRegisterSnapshot(device, label), delegate(RegisterSnapshot snap)
                {
                    if (first) _snapA = snap;
                    else _snapB = snap;
                    var info = first ? _infoA : _infoB;
                    info.Text = snap.Timestamp;
                    var v = snap.Decoded;
                    _regOutput.Text = string.Format(
                        "快照 {0}    {1} 字节\r\n\r\nDMA 起点       ({2}, {3})\r\n抓取宽 / 步幅   {4} / {5}\r\n" +
                        "有效窗口       {6} × {7}\r\n缩放输入       {8} × {9}\r\n缩放输出       {10} × {11}\r\n" +
                        "水平 / 垂直旁路  {12} / {13}\r\n输出时序       {14} × {15}\r\n精裁区间       [{16}, {17}]\r\nFC8E           0x{18:X2}",
                        label, snap.Registers.Count, v.DmaCh0XStart, v.DmaCh0YStart, v.DmaCh0FetchW, v.DmaCh0StrideW,
                        v.ActiveInW, v.ActiveInH, v.ScalerSrcW, v.ScalerSrcH, v.ScalerDstW, v.ScalerDstH,
                        v.HScalerBypass, v.VScalerBypass, v.OutHTotal, v.OutVTotal, v.FineCropHStart, v.FineCropHEnd, v.SharpeningFC8E);
                    Notify("已采集快照 " + label, Theme.Accent);
                });
        }

        private void ShowDiff()
        {
            if (_snapA == null || _snapB == null) return;
            var diffs = Ms2133HidBackend.DiffSnapshots(_snapA, _snapB);
            var sb = new StringBuilder();
            sb.AppendFormat("A   {0}\r\nB   {1}\r\n\r\n共 {2} 处变化\r\n\r\n", _snapA.Timestamp, _snapB.Timestamp, diffs.Count);
            foreach (var d in diffs)
                sb.AppendFormat("0x{0:X4}    0x{1:X2} ({1,3})  →  0x{2:X2} ({2,3})    {3}\r\n", d.Address, d.ValueA, d.ValueB, d.Note);
            _regOutput.Text = sb.ToString();
        }

        private void RegisterAccess(bool write)
        {
            var device = Device;
            if (device == null || Busy) return;
            ushort address;
            byte value = 0;
            if (_regAddress.Text.Trim().Length != 4 || !ushort.TryParse(_regAddress.Text.Trim(),
                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address))
            {
                Notify("地址需要四位十六进制数字，例如 F632。", Theme.Warning);
                _regAddress.Focus();
                return;
            }
            if (write && (_regValue.Text.Trim().Length != 2 || !byte.TryParse(_regValue.Text.Trim(),
                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)))
            {
                Notify("字节需要两位十六进制数字，例如 82。", Theme.Warning);
                _regValue.Focus();
                return;
            }
            if (write && !Confirm("确认写入寄存器", string.Format("{0}\r\n\r\n将 0x{1:X2} 写入地址 0x{2:X4}，立即生效。继续吗？",
                device, value, address))) return;
            RunTask(Operation.Hid, write ? "写入寄存器" : "读取寄存器",
                () => write ? Ms2133HidBackend.WriteSingleRegister(device, address, value) : Ms2133HidBackend.ReadSingleRegister(device, address),
                delegate(byte result)
                {
                    _regValue.Text = result.ToString("X2");
                    string message = string.Format("{0}  0x{1:X4}  →  0x{2:X2} ({2})    {3}",
                        write ? "B6 写入后回读" : "B5 读取", address, result, Ms2133HidBackend.GetRegisterNote(address));
                    if (write && value != result) message += "  ·  回读与写入值不一致";
                    _regOutput.Text = message + "\r\n" + _regOutput.Text;
                    Notify(message, write && value != result ? Theme.Warning : Theme.Accent);
                });
        }
    }
}
