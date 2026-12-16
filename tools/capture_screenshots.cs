using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace MS2133Studio
{
    // Exercise the shipped executable without enumerating capture devices or writing to hardware.
    internal sealed class ScreenshotWindow : MainForm
    {
        protected override bool Offline { get { return true; } }

        private object Call(string method, params object[] args)
        {
            return typeof(MainForm).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(this, args);
        }

        private void SelectWorkspace(int number)
        {
            var msg = new Message();
            if (!ProcessCmdKey(ref msg, Keys.Alt | (Keys)((int)Keys.D0 + number)))
                throw new InvalidOperationException("Missing workspace " + number);
        }

        // Windows RichEdit leaves its client area blank in DrawToBitmap. Paint only visible
        // report lines, at the positions calculated by the editor, respecting the scroll viewport.
        private static void DrawReports(Form form, Control root, Graphics graphics)
        {
            foreach (Control child in root.Controls)
            {
                if (!child.Visible) continue;
                var report = child as RichTextBox;
                if (report == null) { DrawReports(form, child, graphics); continue; }
                if (report.TextLength == 0) continue;
                var clip = new Rectangle(form.PointToClient(root.PointToScreen(Point.Empty)), root.ClientSize);
                var origin = form.PointToClient(report.PointToScreen(Point.Empty));
                var state = graphics.Save();
                graphics.SetClip(clip);
                string text = report.Text;
                for (int n = 0; n < text.Length; n++)
                {
                    int start = report.GetFirstCharIndexFromLine(n);
                    if (start < 0 || start >= text.Length) break;
                    var pos = report.GetPositionFromCharIndex(start);
                    pos.Offset(origin);
                    if (pos.Y >= clip.Bottom) break;
                    if (pos.Y + report.Font.Height < clip.Top) continue;
                    int end = report.GetFirstCharIndexFromLine(n + 1);
                    if (end < 0 || end > text.Length) end = text.Length;
                    string line = text.Substring(start, end - start).TrimEnd('\r', '\n');
                    TextRenderer.DrawText(graphics, line, report.Font, pos, report.ForeColor,
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                        TextFormatFlags.PreserveGraphicsClipping);
                }
                graphics.Restore(state);
            }
        }

        private static void SaveScreenshot(Form form, string path)
        {
            form.Activate();
            form.Refresh();
            for (int i = 0; i < 3; i++)
            {
                Application.DoEvents();
                Thread.Sleep(50);
            }
            using (var bmp = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
            {
                // CI may use a non-interactive Windows desktop.
                if (Environment.OSVersion.Platform == PlatformID.Win32NT && !(form is MainForm))
                    form.DrawToBitmap(bmp, form.ClientRectangle);
                else if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    foreach (Control child in form.Controls)
                        if (child.Visible) child.DrawToBitmap(bmp, child.Bounds);
                }
                else
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(form.PointToScreen(Point.Empty), Point.Empty, bmp.Size);
                if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                    using (var g = Graphics.FromImage(bmp)) DrawReports(form, form, g);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string output = args.Length > 0 ? args[0] : "screenshots";
            Directory.CreateDirectory(output);
            using (var window = new ScreenshotWindow())
            {
                window.StartPosition = FormStartPosition.Manual;
                window.Location = new Point(16, 16);
                // Capture the full sidebar even on small CI displays.
                window.FormBorderStyle = FormBorderStyle.None;
                window.MaximumSize = new Size(1600, 1050);
                window.ClientSize = new Size(1280, 800);
                window.Show();
                string[] names = { "01-dashboard", "02-preview", "07-crop", "08-registers",
                    "09-edid", "03-firmware", "04-logs", "05-latency" };
                for (int i = 0; i < names.Length; i++)
                {
                    window.SelectWorkspace(i + 1);
                    if (i == 5)
                    {
                        using (var mode = (Form)window.Call("ModeDialog"))
                        {
                            mode.Show(window);
                            SaveScreenshot(mode, Path.Combine(output, "10-firmware-mode.png"));
                            mode.AcceptButton.PerformClick();
                            if (mode.DialogResult != DialogResult.OK)
                                throw new InvalidOperationException("Bundled firmware generation failed in the packaged application.");
                            mode.Close();
                        }
                    }
                    SaveScreenshot(window, Path.Combine(output, names[i] + ".png"));
                    if (i == 5)
                    {
                        using (var dialog = (Form)window.Call("FirmwareDetails"))
                        {
                            dialog.Show(window);
                            SaveScreenshot(dialog, Path.Combine(output, "06-firmware-modal.png"));
                            dialog.Close();
                        }
                    }
                }
                window.Close();
            }
        }
    }
}
