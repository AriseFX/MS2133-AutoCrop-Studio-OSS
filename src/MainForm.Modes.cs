using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MS2133Studio
{
    public partial class MainForm
    {
        private ModernButton _buildMode, _details, _exportImage;

        private static bool CanBuildFrom(Ms2133FirmwareReport report)
        {
            return report != null && report.IsValidContainer && report.SupportsAutoPatch &&
                   !report.HasNv12SquareRoiPatch && !report.IsPureRoiDescriptors;
        }

        // Building a candidate only updates the local workspace. RunFlash owns device access.
        private void StageMode(byte[] source, string path, bool esports, string name, bool includeEdid)
        {
            if (FlashBusy) throw new InvalidOperationException("请等待当前设备任务结束。");
            if (source == null || !CanBuildFrom(Ms2133FirmwareEngine.Inspect(source)))
                throw new InvalidDataException("请选择内置固件或支持自动补丁的普通版文件。");
            string label = Path.GetFileName(path);
            if (includeEdid && _activeEdid == null)
                throw new InvalidOperationException("请先在 EDID 编辑页生成或导入有效的 EDID。");

            var result = Ms2133FirmwareEngine.ApplyCustomPatch(source, new Ms2133PatchOptions {
                FixMjpeg240Clocks = true,
                DisableSharpening = esports,
                InjectNv12SquareRoi240 = esports,
                PureRoiDescriptors = esports,
                FastScanout = esports,
                LockLoopoutEdid = esports || includeEdid,
                ReplacementEdid256 = includeEdid ? _activeEdid : null,
                DynamicProductName = Ms2133FirmwareEngine.NormalizeEsportsUsbName(name)
            });
            if (!result.Report.IsValidContainer) throw new InvalidDataException(result.Report.ValidationSummary);
            string originalPath = source == _firmware ? _originalFirmwarePath : path;
            LoadFirmware(result.PatchedBytes, esports ? "MS2133-esports-240hz.bin" : "MS2133-standard.bin");
            _originalFirmwarePath = originalPath;
            _firmwareName.Text = "待保存  ·  " + _firmwareName.Text;
            _firmwareReport.AppendText("\r\n生成记录  ·  " + label + "\r\n" + string.Join("\r\n", result.Logs));
            _firmwareReport.SelectionStart = 0;
            _firmwareReport.ScrollToCaret();
            Notify("已生成" + (esports ? "电竞" : "普通") + "固件，可查看详情或导出。尚未写入设备。", Theme.Accent);
        }

        private void ChooseMode()
        {
            using (var dialog = ModeDialog()) dialog.ShowDialog(this);
        }

        private Form ModeDialog()
        {
            var dialog = new StudioDialog("生成固件", 560, 464);
            // Keep this selection local so cancelling never replaces a staged image.
            var source = Combo("基础固件");
            source.Name = "FirmwareSource";
            source.Items.Add(BundledFirmware.Label);
            if (CanBuildFrom(_inspection))
                source.Items.Add("当前文件  ·  " + Path.GetFileName(_firmwarePath));
            byte[] chosen = null;
            string chosenPath = null;
            int chosenIndex = source.Items.Count;
            var mode = new SegmentBar("输出模式", "电竞模式  ·  240 Hz 裁剪", "普通模式  ·  标准分辨率");
            mode.Name = "OutputMode";
            var description = Hint("");
            mode.SelectedIndexChanged += delegate
            {
                description.Text = mode.SelectedIndex == 0 ?
                    "640 / 512 / 416 / 320 / 256 五档方形 NV12，关闭锐化并启用低延迟扫描。" :
                    "保留标准分辨率和格式列表，修复 MJPEG 高刷新率冷启动问题。";
            };
            mode.SelectedIndex = 0;
            var name = Edit(Ms2133FirmwareEngine.DefaultEsportsUsbName, "USB 设备名称");
            name.MaxLength = 15;
            var include = new ModernCheckBox { Enabled = _activeEdid != null, Text = _activeEdid == null
                ? "EDID 不可用，请先在 EDID 编辑页检查参数"
                : "使用当前 EDID   ·   " + EdidEngine.Parse(_activeEdid).PreferredSummary };
            var message = Hint("");
            var generate = ActionButton("生成并检查", delegate
            {
                try
                {
                    if (source.SelectedIndex < 0) return;
                    bool bundled = source.SelectedIndex == 0;
                    bool local = source.SelectedIndex == chosenIndex;
                    byte[] bytes = bundled ? BundledFirmware.Load() : local ? chosen : _firmware;
                    string path = bundled ? BundledFirmware.Label : local ? chosenPath : _firmwarePath;
                    StageMode(bytes, path, mode.SelectedIndex == 0, name.Text, include.Checked);
                    dialog.DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { message.ForeColor = Theme.Danger; message.Text = ex.Message; }
            }, ButtonVariant.Primary);
            source.SelectedIndexChanged += delegate
            {
                generate.Enabled = source.SelectedIndex >= 0;
                message.ForeColor = Theme.TextMuted;
                message.Text = "仅生成预览，不会写入设备。刷写前请确认板卡兼容并备份。";
            };
            source.SelectedIndex = 0;
            var choose = ActionButton("选择文件", delegate
            {
                using (var open = new OpenFileDialog { Filter = FirmwareFilter })
                {
                    if (open.ShowDialog(dialog) != DialogResult.OK) return;
                    // Never fall back to the built-in image after rejecting a local file.
                    source.SelectedIndex = -1;
                    try
                    {
                        var bytes = File.ReadAllBytes(open.FileName);
                        var report = Ms2133FirmwareEngine.Inspect(bytes);
                        if (!CanBuildFrom(report))
                            throw new InvalidDataException(report.IsValidContainer
                                ? "无法从该镜像生成，请选择支持自动补丁的普通版固件。"
                                : report.ValidationSummary);
                        chosen = bytes;
                        chosenPath = open.FileName;
                        if (source.Items.Count > chosenIndex) source.Items.RemoveAt(chosenIndex);
                        source.Items.Add("本地文件  ·  " + Path.GetFileName(chosenPath));
                        source.SelectedIndex = chosenIndex;
                    }
                    catch (Exception ex) { message.ForeColor = Theme.Danger; message.Text = ex.Message; }
                }
            }, glyph: ActionGlyph.Folder);
            var body = Card(Rows(10, new[] { 58, 58, 44, 58, 28, -1, 38 },
                Field("基础固件", Columns(8, new[] { -1, 104 }, source, choose)),
                Field("输出模式", mode), description, Field("USB 设备名称  ·  最多 15 个 ASCII 字符", name),
                include, message, Columns(10, new[] { -1, 86, 120 }, null, ActionButton("取消", dialog.Close), generate)));
            body.Dock = DockStyle.Fill;
            dialog.Controls.Add(body);
            dialog.AcceptButton = generate;
            return dialog;
        }

        private void CheckFirmwareDestination(string destination)
        {
            foreach (string path in new[] { _firmwarePath, _originalFirmwarePath })
                if (!string.IsNullOrEmpty(path) && Path.IsPathRooted(path) &&
                    string.Equals(Path.GetFullPath(destination), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请使用新的文件名，保留当前文件和原始固件。");
        }

        private void ExportImage()
        {
            if (_inspection == null || !_inspection.IsValidContainer) return;
            using (var save = new SaveFileDialog { Filter = "MS2133 固件|*.bin", FileName = Path.GetFileName(_firmwarePath) })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                CheckFirmwareDestination(save.FileName);
                File.WriteAllBytes(save.FileName, _firmware);
                _firmwarePath = save.FileName;
                _firmwareName.Text = Path.GetFileName(_firmwarePath) + "    ·    " + _firmware.Length.ToString("N0") + " B";
                _tips.SetToolTip(_firmwareName, _firmwarePath);
                UpdateFileActions();
                Notify("已导出固件 · " + save.FileName, Theme.Accent);
            }
        }

        private Form FirmwareDetails()
        {
            var dialog = new StudioDialog("固件详情", 750, 530);
            var text = Output();
            var edid = _inspection.EmbeddedEdid;
            bool hasEdid = edid != null && edid.RawBytes != null;
            var view = hasEdid ? new SegmentBar("查看内容", "概览", "EDID", "HEX") : new SegmentBar("查看内容", "概览");
            view.SelectedIndexChanged += delegate
            {
                text.WordWrap = view.SelectedIndex != 2;
                text.Font = Theme.FontCode;
                if (view.SelectedIndex == 0) text.Text = _firmwareReport.Text;
                else if (view.SelectedIndex == 2) text.Text = EdidEngine.FormatHexDump(edid.RawBytes);
                else text.Text = string.Format("{0}  ·  {1}  ·  0x{2:X4}\r\n{3}\r\n\r\n{4}\r\n\r\nSHA-256\r\n{5}\r\n\r\n{6}",
                    edid.Manufacturer, edid.DisplayName, edid.ProductCode, edid.PreferredSummary,
                    string.Join("\r\n", edid.Timings), edid.Sha256, EdidEngine.ValidateForMs2133(edid.RawBytes) ?? "校验通过");
            };
            view.SelectedIndex = 0;
            var extract = ActionButton("在 EDID 页查看", delegate
            {
                ShowEdid(edid.RawBytes, Path.GetFileName(_firmwarePath) + ".edid");
                SwitchPage(StudioPage.Edid);
                dialog.Close();
            });
            extract.Enabled = hasEdid;
            var body = Card(Rows(12, new[] { 34, -1, 36 },
                Columns(12, new[] { -1, 242 }, Heading(Path.GetFileName(_firmwarePath)), view), ConsoleBox(text),
                Columns(10, new[] { 140, -1, 94, 94 }, extract, null,
                    ActionButton("复制内容", delegate { CopyText(text.Text); }), ActionButton("关闭", dialog.Close))));
            body.Dock = DockStyle.Fill;
            dialog.Controls.Add(body);
            return dialog;
        }
    }
}
