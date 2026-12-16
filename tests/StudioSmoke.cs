using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MS2133Studio
{
    // Compiled only for the test executable. No native device discovery, capture or writes.
    public partial class MainForm
    {
        private sealed class OfflineWindow : MainForm
        {
            protected override bool Offline { get { return true; } }
        }

        private static int _checks;

        private static void Check(bool value, string description)
        {
            if (!value) throw new InvalidOperationException(description);
            _checks++;
        }

        private static void CheckAssembly(string path)
        {
            int count = 0;
            foreach (var line in File.ReadLines(path))
            {
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var fields = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var symbols = new Dictionary<string, int>();
                for (int i = 3; i < fields.Length; i++)
                {
                    var pair = fields[i].Split('=');
                    symbols.Add(pair[0], Convert.ToInt32(pair[1], 16));
                }
                var bytes = Assembler8051.Assemble(fields[0], Convert.ToInt32(fields[1], 16), symbols);
                Check(Ms2133HidBackend.ComputeSha256Hex(bytes) == fields[2], "8051 output mismatch: " + line);
                count++;
            }
            Check(count != 0, "Missing 8051 test vectors");
        }

        [STAThread]
        public static void Main(string[] args)
        {
            CheckAssembly(args[0]);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (MainForm window = new OfflineWindow())
            {
                // Use the same STA message loop and synchronization context as the desktop app.
                Exception failure = null;
                window.Shown += delegate
                {
                    window.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            window.CheckNavigation();
                            window.CheckCrop();
                            window.CheckControls();
                            window.CheckFiles();
                            window.CheckDeviceStates();
                            window.CheckLogs();
                        }
                        catch (Exception ex) { failure = ex; }
                        finally { Application.ExitThread(); }
                    }));
                };
                Application.Run(window);
                if (failure != null) throw new InvalidOperationException("Studio checks failed", failure);
            }
            Console.WriteLine("Studio offline checks passed: " + _checks);
        }

        private void CheckNavigation()
        {
            Check(_pages.Count == 8 && _nav.Count == _pages.Count, "All workspaces are present");
            ClientSize = Theme.Sz(950, 590);
            Application.DoEvents();
            Check(_narrow && !_pageDescription.Visible && _refresh.Right <= _refresh.Parent.ClientSize.Width,
                "Compact window keeps refresh in reach");
            SwitchPage(StudioPage.Crop);
            Check(_canvas.Width > Theme.S(320) && _applyCrop.Height >= Theme.S(34), "Compact crop editor");
            foreach (Size size in new[] { Theme.Sz(1050, 680), Theme.Sz(1280, 800) })
            {
                ClientSize = size;
                for (int i = 0; i < _nav.Count; i++)
                {
                    _nav[i].PerformClick();
                    Application.DoEvents();
                    Check(_pageTitle.Text == Titles[i] && _pages[i].Visible && _nav[i].Active, "Navigate to " + Titles[i]);
                    Check(_pages.FindAll(page => page.Visible).Count == 1, "One visible page");
                    Check(_pages[i].Width >= Theme.S(800) && _pages[i].Height >= Theme.S(530), "Workspace usable at " + size);
                }
            }
            var message = new Message();
            Check(ProcessCmdKey(ref message, Keys.Alt | Keys.D2) && _currentPage == StudioPage.Preview, "Shortcut to preview");
            Check(!_startStop.Enabled && !_snapshot.Enabled, "Video actions need a source and frame");
            _benchmark.Checked = true;
            Check(!_crosshair.Enabled && _startStop.Text == "开始压测", "Benchmark suppresses rendering controls");
            _benchmark.Checked = false;
            _formats.Items.Add(new CaptureFormatItem { Width = 1920, Height = 1080, MaxFps = 60 });
            _formats.SelectedIndex = 0;
            Check(Math.Abs(_graph.TargetMs - 1000.0 / 60) < 0.01, "Graph matches selected format");
        }

        private void CheckCrop()
        {
            SwitchPage(StudioPage.Crop);
            Check(Selection == new Rectangle(640, 300, 640, 480), "Default center");
            Check(_cropValid && !_applyCrop.Enabled && !_livePan.Checked, "Offline editing only");
            _cropPreset.SelectedIndex = 2;
            Check(Selection == new Rectangle(704, 284, 512, 512), "Preset recenters");
            MoveCrop(203, 33);
            Check(Selection.Location == new Point(200, 32), "Drag snaps to four pixels horizontally and two vertically");
            MoveCrop(4000, -20);
            Nudge(16, 16);
            Check(Selection.Location == new Point(1408, 16), "Clamp to input");
            _togglePlan.PerformClick();
            Check(_planText.Text.Contains("0xF614") && _planText.Text.Contains("0xF600"), "Full offline plan");
            _panOnly.Checked = true;
            _disableSharp.Checked = false;
            Check(!_planText.Text.Contains("0xF614") && !_planText.Text.Contains("0xFC8E") &&
                _planText.Text.Contains("0xF59C"), "Pan plan follows switches");
            _cropX.Value = 1409;
            Check(!_cropValid && !_exportPlan.Enabled && !_planText.Text.Contains("0xF600"), "No stale plan on overflow");
            _cropX.Value = 2;
            Check(!_cropValid, "Reject offsets not aligned to four pixels");
            _cropX.Value = 1;
            Check(!_cropValid, "Reject odd offsets");
            CenterCrop();
            _cropW.Value = 513;
            Check(!_cropValid && !_applyCrop.Enabled, "Reject unaligned width");
            _cropPreset.SelectedIndex = 0;
            _inW.Value = 320;
            Check(!_cropValid, "Reject output larger than input");
            _inW.Value = 1920;
            CenterCrop();
            _togglePlan.PerformClick();
            Check(_canvas.Visible && _cropValid, "Back to canvas");
        }

        private static bool PressKey(Control target, Keys key)
        {
            const int KeyDownMessage = 0x0100;
            var msg = Message.Create(target.Handle, KeyDownMessage, (IntPtr)(int)key, IntPtr.Zero);
            return target.PreProcessMessage(ref msg);
        }

        private static void Mouse(Control control, string handler, int x, int y)
        {
            var method = control.GetType().GetMethod(handler,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            method.Invoke(control, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
        }

        private void CheckControls()
        {
            SwitchPage(StudioPage.Crop);
            _cropX.Value = 640;
            Mouse(_cropX, "OnMouseDown", _cropX.Width - 9, _cropX.Height / 2);
            Mouse(_cropX, "OnMouseUp", _cropX.Width - 9, _cropX.Height / 2);
            _cropX.Capture = false;
            Check(Selection.X == 644 && _cropValid, "Stepper adds four pixels on click");
            _cropX.Step(-1);
            Check(Selection.X == 640, "Stepper subtracts the configured increment");
            _cropX.Value = -1;
            Check(_cropX.Value == 0, "Stepper enforces lower limit");
            _cropX.Value = 640;

            SwitchPage(StudioPage.Edid);
            _timings.Focus();
            _timings.MaxDropDownItems = 4;
            int initial = _timings.SelectedIndex;
            Check(PressKey(_timings, Keys.F4) && _timings.DroppedDown, "Expand dropdown");
            PressKey(_timings, Keys.End);
            PressKey(_timings, Keys.Escape);
            Check(!_timings.DroppedDown && _timings.SelectedIndex == initial, "Escape preserves selection");
            _timings.DroppedDown = true;
            PressKey(_timings, Keys.End);
            PressKey(_timings, Keys.Enter);
            Check(!_timings.DroppedDown && _timings.SelectedIndex == _timings.Items.Count - 1, "Select past first list page");
            PressKey(_timings, Keys.Home);
            PressKey(_timings, Keys.Down);
            Check(_lateScan.Checked && _timings.SelectedIndex == 1, "Distinct low-latency timing preset");
            _timings.MaxDropDownItems = 12;
            _timings.SelectedIndex = 0;
            Check(!_lateScan.Checked, "Standard timing clears low-latency option");
            PressKey(_edidView, Keys.Right);
            Check(_hexView && !_edidReport.WordWrap, "Switch to HEX via keyboard");
            PressKey(_edidView, Keys.Left);
            Check(!_hexView && _edidReport.WordWrap, "Switch back to summary");

            SwitchPage(StudioPage.Logs);
            var sample = new string[180];
            for (int i = 0; i < sample.Length; i++) sample[i] = "Line " + i;
            _logs.Text = string.Join(Environment.NewLine, sample);
            Application.DoEvents();
            _logs.Viewport.Navigate(Keys.End);
            Check(_logs.Top < 0 && _logs.Bottom == _logs.Parent.ClientSize.Height, "Scroll to last report line");
            int bottom = _logs.Top;
            _logs.Viewport.Wheel(new MouseEventArgs(MouseButtons.None, 0, 0, 0, 120));
            Check(_logs.Top > bottom, "Scroll report by wheel");
            _logs.Viewport.Navigate(Keys.Home);
            _logs.Select(0, 6);
            Check(_logs.Top == 0 && _logs.SelectedText == "Line 0", "Report preserves text selection");
            FilterLogs();

            using (var dialog = Confirmation("确认", "离线测试", "确认操作"))
            {
                dialog.Show(this);
                Application.DoEvents();
                Check(dialog.AcceptButton == dialog.CancelButton, "Confirm defaults to cancel");
                dialog.Close();
            }
            using (var dialog = ModeDialog())
            {
                dialog.Show(this);
                Application.DoEvents();
                Check(dialog.Visible && dialog.AcceptButton != null, "Mode chooser opens offline");
                var source = (ModernComboBox)dialog.Controls.Find("FirmwareSource", true)[0];
                Check(source.SelectedIndex == 0 && source.Items.Count == 1 &&
                    ((Control)dialog.AcceptButton).Enabled, "Bundled source ready without local files");
                source.SelectedIndex = -1;
                Check(!((Control)dialog.AcceptButton).Enabled, "No silent fallback from invalid selection");
                source.SelectedIndex = 0;
                dialog.AcceptButton.PerformClick();
                Check(dialog.DialogResult == DialogResult.OK && _inspection.IsPureRoiDescriptors &&
                    _inspection.HasUltraFastScanoutV6 && !_flash.Enabled, "Generate from the built-in source offline");
                dialog.Close();
            }
        }

        private void CheckFiles()
        {
            SwitchPage(StudioPage.Edid);
            for (int i = 0; i < EdidEngine.TimingPresets.Length; i++)
            {
                var timing = EdidEngine.TimingPresets[i];
                if (timing.IsCustom) continue;
                _timings.SelectedIndex = i;
                Check(_activeEdid != null && EdidEngine.ValidateForMs2133(_activeEdid) == null, "Valid preset " + timing.Label);
            }
            _timings.SelectedIndex = 0;
            _lateScan.Checked = true;
            Check(Math.Abs(EdidEngine.Parse(_activeEdid).MaxTimingPclkMHz - 595.20) < 0.01, "Late-scan timing");
            _lateScan.Checked = false;
            for (int i = 0; i < _monitors.Items.Count; i++)
            {
                _monitors.SelectedIndex = i;
                Check(EdidEngine.Parse(_activeEdid).ProductCode == EdidEngine.MonitorPresets[i].ProductCode, "Monitor identity");
            }
            _edidView.SelectedIndex = 1;
            Check(_edidReport.Text.Contains("Block 0") && _edidReport.Text.Contains("Block 1"), "Inspect both EDID blocks");
            _edidView.SelectedIndex = 0;
            Check(_edidReport.Text.Contains("SHA-256") && !_hexView, "Return to summary");
            Check(_strict.Checked && !_fallback.Enabled, "Single mode excludes 60 Hz fallback");
            _strict.Checked = false;
            _fallback.Checked = true;
            Check(EdidEngine.Parse(_activeEdid).Timings.Count > 1, "Fallback emitted");
            _edidHz.Value = 60;
            Check(!_fallback.Enabled && !_fallback.Checked && _timings.SelectedIndex == _timings.Items.Count - 1,
                "Manual edit selects custom and prevents duplicate fallback");
            _manufacturer.Text = "1AB";
            Check(!_saveEdid.Enabled && !_inject.Enabled && _activeEdid == null, "Invalid manufacturer clears export");
            _manufacturer.Text = "HJW";
            byte[] draft = _activeEdid;
            byte[] imported = EdidEngine.BuildEdid(new EdidBuildOptions());
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".edid");
            try
            {
                File.WriteAllBytes(path, imported);
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                var drop = new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
                OnDragEnter(drop);
                Check(drop.Effect == DragDropEffects.Copy, "EDID page accepts .edid");
                OnDragDrop(drop);
                Check(EdidEngine.ComputeSha256(_activeEdid) == EdidEngine.ComputeSha256(imported) &&
                    !_edidEditor.Enabled, "Read-only import is active");
                byte[] block = new byte[128];
                Array.Copy(imported, block, block.Length);
                File.WriteAllBytes(path, block);
                OnDragDrop(drop);
                Check(_activeEdid != null && _activeEdid.Length == 256 && _edidSummary.Contains("适配原因") &&
                    EdidEngine.Parse(_activeEdid).Manufacturer == EdidEngine.Parse(imported).Manufacturer, "Adapt monitor base block");
                File.WriteAllBytes(path, new byte[4097]);
                OnDragDrop(drop);
                Check(_activeEdid == null && !_saveEdid.Enabled && !_edidView.Enabled, "Oversized input has no stale payload");
                SwitchPage(StudioPage.Firmware);
                OnDragEnter(drop);
                Check(drop.Effect == DragDropEffects.None, "Firmware page rejects .edid");
                SwitchPage(StudioPage.Edid);
            }
            finally { File.Delete(path); }
            ShowEdid(new byte[128], "short.bin");
            Check(_activeEdid == null && !_saveEdid.Enabled && !_inject.Enabled, "Short import clears previous bytes");
            imported[10] ^= 1;
            ShowEdid(imported, "broken.bin");
            Check(_activeEdid == null && !_inject.Enabled, "Invalid checksum blocks injection");
            _returnEditor.PerformClick();
            Check(_edidEditor.Enabled && _activeEdid != null &&
                EdidEngine.ComputeSha256(draft) == EdidEngine.ComputeSha256(_activeEdid), "Draft restored");

            SwitchPage(StudioPage.Firmware);
            var image = SampleContainer.Create(draft, false);
            LoadFirmware(image, "fixture.bin");
            Check(_inspection.IsValidContainer && _inject.Enabled && !_flash.Enabled, "Valid local image without device");
            Check(!CanBuildFrom(_inspection), "Unknown layout rejected for automatic patching");
            bool rejected = false;
            try { StageMode(image, "fixture.bin", false, "", false); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && _firmware == image, "Unsupported input leaves current image unchanged");
            using (var dialog = FirmwareDetails())
            {
                dialog.Show(this);
                Application.DoEvents();
                Check(dialog.Visible, "Firmware report opens");
                dialog.Close();
            }
            _usbName.Text = "XYZ";
            Check(_saveUsb.Enabled, "USB rename allowed");
            _usbName.Text = "long";
            Check(!_saveUsb.Enabled, "USB length checked");
            _usbName.Text = "中文";
            Check(!_saveUsb.Enabled, "Reject lossy USB names");

            var sample = SampleContainer.Create(draft, true);
            string samplePath = Path.Combine(Path.GetTempPath(), "local.bin");
            LoadFirmware(sample, samplePath);
            string before = _inspection.FullSha256;
            using (var dialog = ModeDialog())
            {
                dialog.Show(this);
                Application.DoEvents();
                var source = (ModernComboBox)dialog.Controls.Find("FirmwareSource", true)[0];
                Check(source.Items.Count == 2 && source.SelectedIndex == 0, "Compatible local source and built-in source");
                source.SelectedIndex = 1;
                ((SegmentBar)dialog.Controls.Find("OutputMode", true)[0]).SelectedIndex = 1;
                dialog.AcceptButton.PerformClick();
                Check(dialog.DialogResult == DialogResult.OK && _firmware.Length == sample.Length,
                    "Use selected local image including its tail");
                dialog.Close();
            }
            bool protectedInput = false;
            try { CheckFirmwareDestination(samplePath.ToUpperInvariant()); }
            catch (IOException) { protectedInput = true; }
            Check(protectedInput, "Export cannot overwrite original input after staging");
            CheckFirmwareDestination(Path.Combine(Path.GetTempPath(), "export.bin"));
            Check(_inspection.IsValidContainer && _inspection.HasMjpg240Patch &&
                _inspection.HeaderDynamicName == Ms2133FirmwareEngine.DefaultEsportsUsbName, "Generate standard firmware offline");
            Check(_inspection.EmbeddedEdid.Sha256 == EdidEngine.ComputeSha256(draft) &&
                _firmware[_firmware.Length - 1] == 0xAB, "Preserve EDID and image tail");
            Check(before == Ms2133FirmwareEngine.Inspect(sample).FullSha256 && _firmware != sample, "Never mutate supplied bytes");
            Check(!_flash.Enabled && _exportImage.Enabled && _details.Enabled, "Offline generation cannot flash");
            var core = BundledFirmware.Load();
            var info = Ms2133FirmwareEngine.Inspect(core);
            Check(CanBuildFrom(info) && info.HasMjpg240Patch && info.VariantHex == "1A07170E" &&
                info.FileLength == Ms2133FirmwareEngine.ContainerSize, "Bundled standard AutoCap firmware");
            CheckFirmwareModes(core, BundledFirmware.Label, draft);
            core[0] ^= 0xff;
            Check(BundledFirmware.Load()[0] == 0x3c, "Each generation starts with a fresh embedded copy");
            string local = Environment.GetEnvironmentVariable("MS2133_TEST_FIRMWARE");
            if (!string.IsNullOrWhiteSpace(local)) CheckFirmwareModes(File.ReadAllBytes(local), local, draft);
            LoadFirmware(new byte[10], "short.bin");
            Check(!_saveUsb.Enabled && !_inject.Enabled && !_flash.Enabled && _strings.Items.Count == 0,
                "Bad image clears patch and flash state");
        }

        private void CheckFirmwareModes(byte[] source, string path, byte[] draft)
        {
            StageMode(source, path, true, "", false);
            var roi = _inspection.UvcFrames.FindAll(frame => frame.Width == frame.Height && frame.DefaultFps >= 239);
            Check(roi.Count == 5 && roi[0].Width == 640 && roi[4].Width == 256 && _inspection.HasLoopoutEdidLockPatch,
                "Default USB 3.0 esports profile");
            Check(!CanBuildFrom(_inspection), "Do not reapply mode patches over esports firmware");
            StageMode(source, path, false, "", false);
            Check(CanBuildFrom(_inspection) && _inspection.HeaderDynamicName == Ms2133FirmwareEngine.DefaultEsportsUsbName &&
                _inspection.EmbeddedEdid.Block0ChecksumOk && _inspection.EmbeddedEdid.Block1ChecksumOk, "Standard image and checksums");
            StageMode(_firmware, _firmwarePath, true, "Studio", true);
            Check(_inspection.IsValidContainer && _inspection.HasUltraFastScanoutV6 && _inspection.IsPureRoiDescriptors &&
                _inspection.HeaderDynamicName == "Studio" && _inspection.EmbeddedEdid.Sha256 == EdidEngine.ComputeSha256(draft),
                "Five-mode firmware, custom EDID and USB name");
            Check(!_flash.Enabled && _exportImage.Enabled && _details.Enabled, "Staging is offline");
        }

        private void CheckDeviceStates()
        {
            SwitchPage(StudioPage.Dashboard);
            _updatingDevices = true;
            _hidSelector.Items.Add(new Ms2133HidDeviceInfo { DevicePath = "test", ProductString = "Fixture" });
            _hidSelector.SelectedIndex = 1;
            _updatingDevices = false;
            ShowProbeResult(new Ms2133ProbeResult { Success = true, Mode = "roi", Summary = "ROI" });
            UpdateActions();
            Check(_backup.Enabled && _reportBox.Visible && !_guide.Visible, "Connected state");
            Check(!_sharpInfo.Text.Contains("0x00"), "Handshake-only device has no measured sharpness");
            ShowProbeResult(new Ms2133ProbeResult { Success = true, Mode = "stock", Summary = "OK",
                VideoState = new Ms2133VideoState(), JedecId = new byte[] { 1, 2, 3 }, FlashCapacityBytes = 131072 });
            Check(_metricValue[1].Text == "128 KiB", "Measured capacity");
            _livePan.Checked = true;
            _snapA = new RegisterSnapshot();
            _snapB = new RegisterSnapshot();
            int ui = Thread.CurrentThread.ManagedThreadId;
            bool completed = false;
            RunTask(Operation.Backup, "test", () => Thread.CurrentThread.ManagedThreadId, delegate(int worker)
            {
                completed = worker != ui && Thread.CurrentThread.ManagedThreadId == ui;
            });
            Check(!_applyCrop.Enabled && !_regRead.Enabled && !_hidSelector.Enabled && !_open.Enabled,
                "Backup excludes conflicting actions");
            var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
            OnFormClosing(closing);
            Check(closing.Cancel, "Protect in-progress device task on close");
            Stopwatch timer = Stopwatch.StartNew();
            while (Busy && timer.ElapsedMilliseconds < 5000) { Application.DoEvents(); Thread.Sleep(5); }
            Check(!Busy, "Device worker returned within 5 seconds");
            Check(completed, "Device worker finishes on UI thread");
            Check(_open.Enabled, "File picker re-enabled on completion");
            SetDevices(new List<Ms2133HidDeviceInfo>(), null);
            Check(Device == null && !_backup.Enabled && !_regWrite.Enabled && !_applyCrop.Enabled, "Disconnected actions");
            Check(!_livePan.Checked && _snapA == null && _snapB == null && !_diff.Enabled &&
                _metricValue[1].Text != "128 KiB", "Disconnect clears stale results and live mode");
        }

        private void CheckLogs()
        {
            SwitchPage(StudioPage.Logs);
            AppendLog("test-keyword");
            AppendLog("other record");
            _logFilter.Text = "KEYWORD";
            Check(_logs.Text.Contains("test-keyword") && !_logs.Text.Contains("other record"), "Filtered results");
            _logFilter.Text = "nothing-matches-this";
            Check(!_copyLogs.Enabled && !_exportLogs.Enabled, "Empty results disable actions");
            _logFilter.Clear();
            Check(_logs.Text.Contains("other record") && _exportLogs.Enabled, "Filter preserves records");
        }
    }
}
