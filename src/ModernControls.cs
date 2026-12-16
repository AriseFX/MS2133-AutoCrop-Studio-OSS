using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MS2133Studio
{
    internal static class Theme
    {
        public static readonly Color BgWindow      = Color.FromArgb(15, 19, 25);
        public static readonly Color BgSidebar     = Color.FromArgb(20, 25, 32);
        public static readonly Color BgCard        = Color.FromArgb(25, 31, 40);
        public static readonly Color BgCardAlt     = Color.FromArgb(36, 44, 55);
        public static readonly Color BgInput       = Color.FromArgb(17, 22, 29);
        public static readonly Color Border        = Color.FromArgb(57, 68, 82);
        public static readonly Color BorderSubtle  = Color.FromArgb(41, 50, 62);
        public static readonly Color TextPrimary   = Color.FromArgb(239, 244, 249);
        public static readonly Color TextSecondary = Color.FromArgb(179, 192, 207);
        public static readonly Color TextMuted     = Color.FromArgb(141, 158, 178);
        public static readonly Color Accent        = Color.FromArgb(87, 222, 195);
        public static readonly Color AccentHover   = Color.FromArgb(129, 236, 216);
        public static readonly Color Ink           = Color.FromArgb(10, 36, 35);
        public static readonly Color SuccessBg     = Color.FromArgb(24, 59, 58);
        public static readonly Color Warning       = Color.FromArgb(255, 197, 112);
        public static readonly Color WarningBg     = Color.FromArgb(65, 49, 30);
        public static readonly Color Danger        = Color.FromArgb(255, 144, 145);
        public static readonly Color DangerBg      = Color.FromArgb(64, 34, 41);
        public static readonly Color Blue          = Color.FromArgb(140, 183, 255);

        public static readonly Font FontTitle = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
        public static readonly Font FontH2    = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
        public static readonly Font FontBody  = new Font("Microsoft YaHei UI", 9.5f);
        public static readonly Font FontBodyB = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        public static readonly Font FontSmall = new Font("Microsoft YaHei UI", 8.8f);
        public static readonly Font FontBrand = new Font("Segoe UI", 14f, FontStyle.Bold);
        public static readonly Font FontBig   = new Font("Segoe UI", 26f, FontStyle.Bold);
        public static readonly Font FontMono  = new Font("Consolas", 10f);
        public static readonly Font FontCode  = new Font("Consolas", 9f);
        public const TextFormatFlags Line = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        public const TextFormatFlags Center = Line | TextFormatFlags.HorizontalCenter;
        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        public static float Scale { get; private set; }

        static Theme()
        {
            Scale = 1.0f;
            InitDpi();
        }

        public static void InitDpi()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 96 && dpi <= 480)
                {
                    Scale = dpi / 96.0f;
                    return;
                }
            }
            catch { }

            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                    Scale = Math.Max(1.0f, g.DpiX / 96.0f);
            }
            catch { Scale = 1.0f; }
        }

        public static int LineWidth(Graphics graphics, string text, Font font)
        {
            // Measure without ellipsis or a constrained width, then lay out the icon and label separately.
            return TextRenderer.MeasureText(graphics, text, font, new Size(32767, 32767),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        public static Color ResolveOpaqueBg(Control parent)
        {
            while (parent != null && parent.BackColor.A != 255) parent = parent.Parent;
            return parent == null ? BgWindow : parent.BackColor;
        }

        public static int S(int px) { return (int)Math.Round(px * Scale); }
        public static float Sf(float px) { return px * Scale; }
        public static Size Sz(int w, int h) { return new Size(S(w), S(h)); }
        public static Point Pt(int x, int y) { return new Point(S(x), S(y)); }
        public static Padding Pad(int all) { int v = S(all); return new Padding(v); }
        public static Padding Pad(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }

        public static void ApplyDarkScrollbars(Control ctrl)
        {
            if (ctrl == null) return;
            ctrl.HandleCreated += (s, e) =>
            {
                try { SetWindowTheme(ctrl.Handle, "DarkMode_Explorer", null); } catch { }
            };
            if (ctrl.IsHandleCreated)
            {
                try { SetWindowTheme(ctrl.Handle, "DarkMode_Explorer", null); } catch { }
            }
        }

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal class ModernCard : Panel
    {
        public ModernCard()
        {
            BackColor = Theme.BgCard;
            Padding = Theme.Pad(18);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            Graphics g = e.Graphics;
            g.Clear(Parent == null ? Theme.BgWindow : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(11)))
            using (var fill = new SolidBrush(BackColor))
            using (var pen = new Pen(Theme.BorderSubtle))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            base.OnPaint(e);
        }
    }

    internal enum ButtonVariant { Primary, Danger, Secondary, Ghost }

    internal enum ActionGlyph { None, Refresh, Play, Stop, Crop, Display, Camera, Download, Upload, Copy, Folder, Probe, Firmware, Compare, Center }

    internal class ModernButton : Button
    {
        private bool _hover, _down;
        private ButtonVariant _variant;
        private ActionGlyph _glyph;
        public ActionGlyph Glyph
        {
            get { return _glyph; }
            set { if (_glyph != value) { _glyph = value; Invalidate(); } }
        }
        public ButtonVariant Variant
        {
            get { return _variant; }
            set { _variant = value; Invalidate(); }
        }

        public ModernButton()
        {
            Variant = ButtonVariant.Secondary;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = Theme.FontBodyB;
            UseMnemonic = false;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = _down = false; base.OnEnabledChanged(e); }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color surface = Theme.ResolveOpaqueBg(Parent);
            Color bg = Theme.BgCardAlt, fg = Theme.TextPrimary, border = Theme.Border;
            switch (Variant)
            {
                case ButtonVariant.Primary:
                    bg = _down ? Color.FromArgb(64, 190, 165) : (_hover ? Theme.AccentHover : Theme.Accent);
                    border = bg;
                    fg = Theme.Ink;
                    break;
                case ButtonVariant.Danger:
                    bg = _hover ? Color.FromArgb(95, 42, 49) : Theme.DangerBg;
                    border = Color.FromArgb(116, 56, 65);
                    fg = Theme.Danger;
                    break;
                case ButtonVariant.Ghost:
                    bg = _hover ? Theme.BgCardAlt : surface;
                    fg = _hover ? Theme.AccentHover : Theme.TextSecondary;
                    border = bg;
                    break;
                default:
                    if (_hover) bg = Theme.Border;
                    if (_down) bg = Theme.BgInput;
                    break;
            }
            if (!Enabled)
            {
                border = bg = Theme.BorderSubtle;
                fg = Theme.TextMuted;
            }
            if (Focused && ShowFocusCues) border = Theme.TextPrimary;
            var g = e.Graphics;
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < 3 || Height < 3) return;
            var rect = new Rectangle(1, 1, Width - 2, Height - 2);
            using (var path = Theme.RoundedRect(rect, Theme.S(7)))
            using (var fill = new SolidBrush(bg))
            using (var pen = new Pen(border, Focused && ShowFocusCues ? 2f : 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            if (Glyph != ActionGlyph.None)
            {
                int width = Theme.LineWidth(g, Text, Font);
                int icon = Theme.S(15), gap = Theme.S(7);
                int x = (Width - width - gap - icon) / 2;
                if (x >= Theme.S(6))
                {
                    StudioArt.DrawAction(g, Glyph, new Rectangle(x, (Height - icon) / 2, icon, icon), fg);
                    rect.X = x + icon + gap;
                    rect.Width = Width - rect.X - Theme.S(4);
                    TextRenderer.DrawText(g, Text, Font, rect, fg, Theme.Line);
                    return;
                }
            }
            TextRenderer.DrawText(g, Text, Font, rect, fg, Theme.Center);
        }
    }

    internal class ModernCheckBox : CheckBox
    {
        public ModernCheckBox()
        {
            AutoSize = false;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int size = Theme.S(16);
            var rect = new Rectangle(1, (Height - size) / 2, size, size);
            Color color = Enabled && Checked ? Theme.Accent : Theme.Border;
            using (var path = Theme.RoundedRect(rect, Theme.S(4)))
            using (var fill = new SolidBrush(Checked ? color : Theme.BgInput))
            using (var pen = new Pen(Focused ? Theme.TextPrimary : color, Theme.Sf(1.3f)))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            if (Checked)
            {
                using (var pen = new Pen(Theme.Ink, Theme.Sf(2f)) { LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] {
                        new PointF(rect.X + size * .2f, rect.Y + size * .48f),
                        new PointF(rect.X + size * .42f, rect.Y + size * .72f),
                        new PointF(rect.X + size * .8f, rect.Y + size * .28f) });
            }
            int x = Theme.S(26);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height),
                Enabled ? Theme.TextPrimary : Theme.TextMuted, Theme.Line);
        }
    }

    internal class StatusPill : Control
    {
        public StatusPill()
        {
            Font = Theme.FontSmall;
            TabStop = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetBadge("未连接", Theme.TextMuted);
        }

        public void SetBadge(string text, Color fg)
        {
            Text = text;
            ForeColor = fg;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int h = Math.Min(Height - 2, Theme.S(26)), dot = Theme.S(6);
            var rect = new Rectangle(1, (Height - h) / 2, Width - 2, h);
            using (var path = Theme.RoundedRect(rect, h / 2))
            using (var fill = new SolidBrush(Color.FromArgb(27, ForeColor)))
            using (var point = new SolidBrush(ForeColor))
            {
                g.FillPath(fill, path);
                int tw = Theme.LineWidth(g, Text, Font);
                int x = Math.Max(Theme.S(8), (Width - tw - dot - Theme.S(7)) / 2);
                g.FillEllipse(point, x, (Height - dot) / 2, dot, dot);
                x += dot + Theme.S(7);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - Theme.S(6), Height), ForeColor, Theme.Line);
            }
        }
    }

    internal enum StudioPage { Dashboard, Preview, Crop, RegisterLab, Edid, Firmware, Logs, Latency }

    internal class NavButton : Button
    {
        public bool Active { get; set; }
        public StudioPage Page { get; set; }
        private bool _hover;

        public NavButton()
        {
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.BgSidebar;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.BgSidebar);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = Active ? Theme.SuccessBg : (_hover ? Theme.BgCardAlt : Theme.BgSidebar);
            Color fg = Active ? Theme.Accent : (_hover ? Theme.TextPrimary : Theme.TextSecondary);
            var rect = new Rectangle(1, 1, Width - 2, Height - 2);
            using (var path = Theme.RoundedRect(rect, Theme.S(8)))
            using (var fill = new SolidBrush(bg))
            using (var pen = new Pen(ShowFocusCues && Focused ? Theme.TextSecondary : bg))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            int size = Theme.S(17), x = Theme.S(46);
            bool compact = Width < Theme.S(90);
            DrawNavIcon(g, Page, new Rectangle(compact ? (Width - size) / 2 : Theme.S(15), (Height - size) / 2, size, size), fg);
            if (compact) return;
            TextRenderer.DrawText(g, Text, Active ? Theme.FontBodyB : Theme.FontBody,
                new Rectangle(x, 0, Width - x - Theme.S(10), Height), fg, Theme.Line);
            if (Active)
                using (var b = new SolidBrush(fg))
                    g.FillEllipse(b, Width - Theme.S(21), (Height - Theme.S(5)) / 2, Theme.S(5), Theme.S(5));
        }
        internal static void DrawNavIcon(Graphics g, StudioPage kind, Rectangle r, Color col)
        {
            float s = r.Width / 16f;
            Func<float, float> X = v => r.X + v * s;
            Func<float, float> Y = v => r.Y + v * s;

            using (var pen = new Pen(col, Theme.Sf(1.5f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                switch (kind)
                {
                    case StudioPage.Dashboard:
                        g.DrawRectangle(pen, X(0.5f), Y(0.5f), 6 * s, 6 * s);
                        g.DrawRectangle(pen, X(9.5f), Y(0.5f), 6 * s, 6 * s);
                        g.DrawRectangle(pen, X(0.5f), Y(9.5f), 6 * s, 6 * s);
                        g.DrawRectangle(pen, X(9.5f), Y(9.5f), 6 * s, 6 * s);
                        break;
                    case StudioPage.Preview:
                        g.DrawRectangle(pen, X(0.5f), Y(2), 15 * s, 12 * s);
                        g.DrawPolygon(pen, new[] { new PointF(X(6.5f), Y(5.5f)), new PointF(X(10.5f), Y(8)), new PointF(X(6.5f), Y(10.5f)) });
                        break;
                    case StudioPage.Crop:
                        g.DrawLines(pen, new[] { new PointF(X(3), Y(0)), new PointF(X(3), Y(13)), new PointF(X(16), Y(13)) });
                        g.DrawLines(pen, new[] { new PointF(X(0), Y(3)), new PointF(X(13), Y(3)), new PointF(X(13), Y(16)) });
                        break;
                    case StudioPage.Edid:
                        g.DrawRectangle(pen, X(0.5f), Y(1.5f), 15 * s, 10 * s);
                        g.DrawLine(pen, X(4.5f), Y(14.5f), X(11.5f), Y(14.5f));
                        g.DrawLine(pen, X(8), Y(11.5f), X(8), Y(14.5f));
                        break;
                    case StudioPage.RegisterLab:
                        g.DrawRectangle(pen, X(1.5f), Y(1.5f), 13 * s, 13 * s);
                        g.DrawRectangle(pen, X(4.5f), Y(4.5f), 7 * s, 7 * s);
                        g.DrawLine(pen, X(8), Y(1.5f), X(8), Y(4.5f));
                        g.DrawLine(pen, X(8), Y(11.5f), X(8), Y(14.5f));
                        break;
                    case StudioPage.Firmware:
                        g.DrawRectangle(pen, X(3.5f), Y(3.5f), 9 * s, 9 * s);
                        g.DrawLine(pen, X(6), Y(0.5f), X(6), Y(3.5f));
                        g.DrawLine(pen, X(10), Y(0.5f), X(10), Y(3.5f));
                        g.DrawLine(pen, X(6), Y(12.5f), X(6), Y(15.5f));
                        g.DrawLine(pen, X(10), Y(12.5f), X(10), Y(15.5f));
                        g.DrawLine(pen, X(0.5f), Y(6), X(3.5f), Y(6));
                        g.DrawLine(pen, X(0.5f), Y(10), X(3.5f), Y(10));
                        g.DrawLine(pen, X(12.5f), Y(6), X(15.5f), Y(6));
                        g.DrawLine(pen, X(12.5f), Y(10), X(15.5f), Y(10));
                        break;
                    case StudioPage.Latency:
                        g.DrawEllipse(pen, X(1.5f), Y(2.5f), 13 * s, 13 * s);
                        g.DrawLine(pen, X(6), Y(0), X(10), Y(0));
                        g.DrawLine(pen, X(8), Y(9), X(11), Y(6));
                        break;
                    case StudioPage.Logs:
                        g.DrawRectangle(pen, X(1.5f), Y(1), 13 * s, 14 * s);
                        g.DrawLine(pen, X(4.5f), Y(5), X(11.5f), Y(5));
                        g.DrawLine(pen, X(4.5f), Y(8), X(11.5f), Y(8));
                        g.DrawLine(pen, X(4.5f), Y(11), X(9.5f), Y(11));
                        break;
                }
            }
        }
    }

    internal class FrametimeGraph : Control
    {
        private double[] _samples = new double[0];
        public double TargetMs { get; set; }

        public FrametimeGraph()
        {
            TargetMs = 4.167;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.BgInput;
        }

        public void UpdateSamples(double[] samples)
        {
            _samples = samples ?? new double[0];
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.BgInput);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);

            using (var bg = new SolidBrush(Theme.BgInput))
            using (var border = new Pen(Theme.BorderSubtle))
            {
                g.FillRectangle(bg, rect);
                g.DrawRectangle(border, rect);
            }

            int padL = Theme.S(8), padR = Theme.S(8), padT = Theme.S(24), padB = Theme.S(8);
            int plotW = Math.Max(10, Width - padL - padR);
            int plotH = Math.Max(10, Height - padT - padB);
            double maxScale = Math.Max(12, Math.Ceiling(TargetMs * 1.6));
            if (TargetMs <= 0 && _samples.Length == 0)
            {
                StudioArt.DrawGrid(g, rect);
                TextRenderer.DrawText(g, "等待采集数据", Theme.FontSmall, rect, Theme.TextMuted, Theme.Center);
                return;
            }
            float target = padT + (float)(plotH * (1.0 - TargetMs / maxScale));
            using (var dash = new Pen(Color.FromArgb(135, Theme.Accent)) { DashStyle = DashStyle.Dash })
                g.DrawLine(dash, padL, target, padL + plotW, target);
            TextRenderer.DrawText(g, "目标 " + TargetMs.ToString("0.00") + " ms", Theme.FontSmall,
                new Rectangle(padL, 0, plotW, padT), Theme.TextSecondary, Theme.Line);
            TextRenderer.DrawText(g, maxScale + " ms", Theme.FontSmall,
                new Rectangle(padL, 0, plotW, padT), Theme.TextMuted, Theme.Line | TextFormatFlags.Right);

            if (_samples == null || _samples.Length < 2)
            {
                TextRenderer.DrawText(g, "等待采集数据", Theme.FontSmall, rect, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            int n = _samples.Length;
            var pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                double val = Math.Max(0, Math.Min(maxScale, _samples[i]));
                float x = padL + (float)i * plotW / (n - 1);
                float y = padT + (float)(plotH * (1.0 - val / maxScale));
                pts[i] = new PointF(x, y);
            }

            using (var areaPath = new GraphicsPath())
            {
                areaPath.AddLines(pts);
                areaPath.AddLine(pts[n - 1].X, padT + plotH, pts[0].X, padT + plotH);
                areaPath.CloseFigure();
                using (var grad = new LinearGradientBrush(new Rectangle(padL, padT, plotW, plotH),
                    Color.FromArgb(85, Theme.Accent), Color.FromArgb(5, Theme.Accent), LinearGradientMode.Vertical))
                    g.FillPath(grad, areaPath);
            }
            using (var linePen = new Pen(Theme.AccentHover, Theme.Sf(1.5f)))
                g.DrawLines(linePen, pts);
        }
    }

    internal class VideoPreviewBox : Control
    {
        private Bitmap _frame;
        public bool ShowCrosshair { get; set; }
        public bool IsRunning { get; set; }
        public bool IsBenchmarkOnly { get; set; }
        public bool HasFrame { get { return _frame != null; } }
        public string Hint { get; set; }
        public string HudText { get; set; }

        public VideoPreviewBox()
        {
            ShowCrosshair = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(10, 12, 18);
        }

        public void SetFrame(Bitmap bmp)
        {
            var old = _frame;
            _frame = bmp;
            if (old != null) old.Dispose();
            Invalidate();
        }

        public Bitmap CloneCurrentFrame()
        {
            return _frame != null ? (Bitmap)_frame.Clone() : null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _frame != null) { _frame.Dispose(); _frame = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(10, 12, 18));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;

            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var bg = new SolidBrush(Color.FromArgb(10, 12, 18)))
                g.FillRectangle(bg, bounds);

            if (_frame != null && IsRunning && !IsBenchmarkOnly)
            {
                int pad = Theme.S(8);
                float scale = Math.Min((float)(Width - pad) / _frame.Width, (float)(Height - pad) / _frame.Height);
                int dw = Math.Max(1, (int)(_frame.Width * scale));
                int dh = Math.Max(1, (int)(_frame.Height * scale));
                int dx = (Width - dw) / 2;
                int dy = (Height - dh) / 2;
                var dst = new Rectangle(dx, dy, dw, dh);
                g.DrawImage(_frame, dst);

                using (var frameBorder = new Pen(Color.FromArgb(110, Theme.Accent), 1f))
                    g.DrawRectangle(frameBorder, dst);

                if (ShowCrosshair)
                {
                    float cx = dx + dw / 2f;
                    float cy = dy + dh / 2f;
                    float arm = Theme.Sf(18f);
                    float gap = Theme.Sf(5f);
                    float dot = Theme.Sf(2.2f);
                    using (var chPen = new Pen(Color.FromArgb(220, Theme.Accent), Theme.Sf(1.2f)))
                    {
                        g.DrawLine(chPen, cx - arm, cy, cx - gap, cy);
                        g.DrawLine(chPen, cx + gap, cy, cx + arm, cy);
                        g.DrawLine(chPen, cx, cy - arm, cx, cy - gap);
                        g.DrawLine(chPen, cx, cy + gap, cx, cy + arm);
                        g.DrawEllipse(chPen, cx - dot, cy - dot, dot * 2, dot * 2);
                    }
                }
            }
            else
            {
                StudioArt.DrawGrid(g, bounds);
                bool benchmark = IsRunning && IsBenchmarkOnly;
                int cy = Height / 2;
                StudioArt.DrawMark(g, new Rectangle(Width / 2 - Theme.S(22), cy - Theme.S(52), Theme.S(44), Theme.S(44)), Theme.Accent);
                string title = benchmark ? "正在压测" : IsRunning ? "等待视频帧" : "尚未开始采集";
                string hint = benchmark ? "只统计帧率和帧间隔，画面渲染已暂停" :
                    IsRunning ? "请检查 HDMI 信号与采集格式" : Hint;
                TextRenderer.DrawText(g, title, Theme.FontH2, new Rectangle(0, cy, Width, Theme.S(28)), Theme.TextPrimary, Theme.Center);
                TextRenderer.DrawText(g, hint, Theme.FontSmall, new Rectangle(0, cy + Theme.S(30), Width, Theme.S(24)), Theme.TextMuted, Theme.Center);
            }

            if (!string.IsNullOrEmpty(HudText))
            {
                Size textSz = TextRenderer.MeasureText(HudText, Theme.FontMono);
                int hudW = Math.Min(Width - Theme.S(20), textSz.Width + Theme.S(18));
                int hudH = Theme.S(26);
                var hudRect = new Rectangle(Theme.S(10), Theme.S(10), hudW, hudH);
                using (var path = Theme.RoundedRect(hudRect, Theme.S(6)))
                using (var hudBg = new SolidBrush(Color.FromArgb(205, 13, 18, 28)))
                    g.FillPath(hudBg, path);
                TextRenderer.DrawText(g, HudText, Theme.FontMono, new Rectangle(hudRect.X + Theme.S(8), hudRect.Y, hudRect.Width - Theme.S(16), hudRect.Height),
                    Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            using (var border = new Pen(Theme.Border, 1f))
                g.DrawRectangle(border, bounds);
        }
    }


    internal class FluentToggleSwitch : Control
    {
        private bool _checked;
        private bool _hover;
        private bool _labelOnLeft;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public bool LabelOnLeft
        {
            get { return _labelOnLeft; }
            set { if (_labelOnLeft != value) { _labelOnLeft = value; Invalidate(); } }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        public FluentToggleSwitch()
        {
            AccessibleRole = AccessibleRole.CheckButton;
            TabStop = true;
            Font = Theme.FontBody;
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Hand;
            Size = Theme.Sz(120, 24);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            if (Enabled) Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ResolveOpaqueBg(Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int trackW = Theme.S(32);
            int trackH = Theme.S(18);
            int trackY = (Height - trackH) / 2;
            int gap = Theme.S(8);
            bool hasText = !string.IsNullOrEmpty(Text);

            int trackX;
            Rectangle textRect;
            TextFormatFlags flags;

            if (!hasText)
            {
                trackX = Math.Max(0, (Width - trackW) / 2);
                textRect = Rectangle.Empty;
                flags = TextFormatFlags.Left;
            }
            else if (_labelOnLeft)
            {
                trackX = Math.Max(0, Width - trackW - 1);
                textRect = new Rectangle(0, 0, Math.Max(10, trackX - gap), Height);
                flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            }
            else
            {
                trackX = 1;
                textRect = new Rectangle(trackX + trackW + gap, 0, Math.Max(10, Width - trackW - gap - 2), Height);
                flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            }

            var trackRect = new Rectangle(trackX, trackY, trackW, trackH);

            Color trackFill;
            Color trackBorder;
            Color thumbFill;
            if (!Enabled)
            {
                trackFill = Theme.BgInput;
                trackBorder = Theme.BorderSubtle;
                thumbFill = Theme.TextMuted;
            }
            else if (_checked)
            {
                trackFill = _hover ? Theme.AccentHover : Theme.Accent;
                trackBorder = trackFill;
                thumbFill = Theme.Ink;
            }
            else
            {
                trackFill = _hover ? Theme.BgCardAlt : Theme.BgInput;
                trackBorder = _hover ? Theme.TextSecondary : Color.FromArgb(88, 96, 114);
                thumbFill = _hover ? Theme.TextPrimary : Theme.TextSecondary;
            }

            if (Focused && ShowFocusCues) trackBorder = Theme.TextPrimary;
            using (var path = Theme.RoundedRect(trackRect, trackH / 2))
            using (var fill = new SolidBrush(trackFill))
            using (var pen = new Pen(trackBorder, Theme.Sf(1.1f)))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            int pad = Math.Max(2, Theme.S(3));
            int thumbD = Math.Max(6, trackH - pad * 2);
            int thumbX = _checked ? (trackRect.Right - pad - thumbD) : (trackRect.X + pad);
            int thumbY = trackRect.Y + (trackH - thumbD) / 2;
            using (var tb = new SolidBrush(thumbFill))
                g.FillEllipse(tb, thumbX, thumbY, thumbD, thumbD);

            if (hasText && textRect.Width > 4)
            {
                TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? ForeColor : Theme.TextMuted, flags);
            }
        }
    }

    internal class FluentProgressBar : Control
    {
        private int _minimum;
        private int _maximum = 100;
        private int _value;
        private Color _fillColor = Theme.Accent;

        public int Minimum { get { return _minimum; } set { _minimum = value; Invalidate(); } }
        public int Maximum { get { return _maximum; } set { _maximum = Math.Max(_minimum + 1, value); Invalidate(); } }
        public int Value
        {
            get { return _value; }
            set
            {
                int v = Math.Max(_minimum, Math.Min(_maximum, value));
                if (_value != v) { _value = v; Invalidate(); }
            }
        }
        public Color FillColor { get { return _fillColor; } set { _fillColor = value; Invalidate(); } }

        public FluentProgressBar()
        {
            Height = Theme.S(6);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ResolveOpaqueBg(Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int h = Math.Max(4, Math.Min(Height, Theme.S(8)));
            int y = (Height - h) / 2;
            var track = new Rectangle(0, y, Math.Max(4, Width - 1), h - 1);
            using (var tp = Theme.RoundedRect(track, h / 2))
            using (var tb = new SolidBrush(Theme.BgInput))
            using (var bp = new Pen(Theme.BorderSubtle, 1f))
            {
                g.FillPath(tb, tp);
                g.DrawPath(bp, tp);
            }

            double ratio = (double)(_value - _minimum) / Math.Max(1, _maximum - _minimum);
            if (ratio > 0.001)
            {
                int fw = Math.Max(h, (int)Math.Round(track.Width * ratio));
                var fillRect = new Rectangle(0, y, Math.Min(track.Width, fw), h - 1);
                using (var fp = Theme.RoundedRect(fillRect, h / 2))
                using (var fb = new SolidBrush(_value >= _maximum ? Theme.Accent : _fillColor))
                    g.FillPath(fb, fp);
            }
        }
    }

    internal class LatencyHistogram : Control
    {
        private double[] _samples = new double[0];
        private double _avgMs;
        private double _p99Ms;

        public LatencyHistogram()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.BgInput;
        }

        public void SetData(double[] samples, double avgMs, double p99Ms)
        {
            _samples = samples ?? new double[0];
            _avgMs = avgMs;
            _p99Ms = p99Ms;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.BgInput);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var bg = new SolidBrush(Theme.BgInput))
            using (var border = new Pen(Theme.BorderSubtle))
            {
                g.FillRectangle(bg, rect);
                g.DrawRectangle(border, rect);
            }

            if (_samples == null || _samples.Length < 2)
            {
                TextRenderer.DrawText(g, "开始端到端延迟测速后，自动绘制样本延迟分布直方图", Theme.FontSmall, rect, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            double minVal = _samples[0];
            double maxVal = _samples[0];
            for (int i = 1; i < _samples.Length; i++)
            {
                if (_samples[i] < minVal) minVal = _samples[i];
                if (_samples[i] > maxVal) maxVal = _samples[i];
            }
            double axisMin = Math.Floor(Math.Max(0, minVal - 0.5));
            double axisMax = Math.Ceiling(Math.Max(axisMin + 2.0, maxVal + 0.5));
            double span = axisMax - axisMin;

            int bins = 14;
            int[] counts = new int[bins];
            int maxCount = 1;
            for (int i = 0; i < _samples.Length; i++)
            {
                int b = (int)Math.Floor((_samples[i] - axisMin) / span * bins);
                if (b < 0) b = 0;
                if (b >= bins) b = bins - 1;
                counts[b]++;
                if (counts[b] > maxCount) maxCount = counts[b];
            }

            int padL = Theme.S(12), padR = Theme.S(12), padT = Theme.S(26), padB = Theme.S(24);
            int plotW = Math.Max(20, Width - padL - padR);
            int plotH = Math.Max(20, Height - padT - padB);

            float binW = (float)plotW / bins;
            int gap = Math.Max(2, Theme.S(4));
            for (int i = 0; i < bins; i++)
            {
                if (counts[i] == 0) continue;
                float bh = (float)counts[i] / maxCount * (plotH - Theme.S(6));
                int bx = (int)Math.Round(padL + i * binW) + gap / 2;
                int bw = Math.Max(3, (int)Math.Round(binW) - gap);
                int by = padT + plotH - (int)Math.Round(bh);
                double binCenter = axisMin + (i + 0.5) * span / bins;
                Color barCol = binCenter >= _p99Ms ? Color.FromArgb(196, 140, 52) : (Math.Abs(binCenter - _avgMs) <= span / bins ? Theme.Accent : Color.FromArgb(72, 128, 198));
                var br = new Rectangle(bx, by, bw, Math.Max(2, padT + plotH - by));
                using (var fill = new SolidBrush(barCol))
                    g.FillRectangle(fill, br);
            }

            // Baseline
            using (var basePen = new Pen(Theme.Border, 1f))
                g.DrawLine(basePen, padL, padT + plotH, padL + plotW, padT + plotH);

            // Avg & P99 markers
            float avgX = padL + (float)((_avgMs - axisMin) / span * plotW);
            float p99X = padL + (float)((_p99Ms - axisMin) / span * plotW);
            using (var avgPen = new Pen(Theme.Accent, 1.2f) { DashStyle = DashStyle.Dash })
                g.DrawLine(avgPen, avgX, padT - Theme.S(4), avgX, padT + plotH);
            using (var p99Pen = new Pen(Theme.Warning, 1.2f) { DashStyle = DashStyle.Dash })
                g.DrawLine(p99Pen, p99X, padT - Theme.S(4), p99X, padT + plotH);

            TextRenderer.DrawText(g, string.Format("Avg {0:0.0}ms", _avgMs), Theme.FontCode,
                new Rectangle(Theme.S(8), Theme.S(4), Theme.S(95), Theme.S(16)), Theme.Accent, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, string.Format("P99 {0:0.0}ms", _p99Ms), Theme.FontCode,
                new Rectangle(Theme.S(105), Theme.S(4), Theme.S(95), Theme.S(16)), Theme.Warning, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, string.Format("N={0}", _samples.Length), Theme.FontCode,
                new Rectangle(Width - Theme.S(64), Theme.S(4), Theme.S(56), Theme.S(16)), Theme.TextMuted, TextFormatFlags.Right | TextFormatFlags.NoPrefix);

            // X-axis ticks (5 evenly spaced, clamped inside bounds)
            for (int t = 0; t <= 4; t++)
            {
                double tv = axisMin + span * t / 4.0;
                int tx = padL + (int)Math.Round(plotW * t / 4.0);
                int tw = Theme.S(44);
                int lx = Math.Max(Theme.S(4), Math.Min(Width - tw - Theme.S(4), tx - tw / 2));
                var tr = new Rectangle(lx, padT + plotH + Theme.S(3), tw, Theme.S(16));
                TextRenderer.DrawText(g, string.Format("{0:0.0}ms", tv), Theme.FontCode, tr, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}
