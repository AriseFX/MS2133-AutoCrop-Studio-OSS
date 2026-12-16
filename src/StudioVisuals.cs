using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MS2133Studio
{
    internal static class StudioArt
    {
        public static void DrawAction(Graphics g, ActionGlyph glyph, Rectangle rect, Color color)
        {
            if (glyph == ActionGlyph.Crop || glyph == ActionGlyph.Firmware || glyph == ActionGlyph.Display)
            {
                NavButton.DrawNavIcon(g, glyph == ActionGlyph.Crop ? StudioPage.Crop :
                    glyph == ActionGlyph.Firmware ? StudioPage.Firmware : StudioPage.Edid, rect, color);
                return;
            }
            var state = g.Save();
            g.TranslateTransform(rect.X, rect.Y);
            g.ScaleTransform(rect.Width / 16f, rect.Height / 16f);
            using (var pen = new Pen(color, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (glyph)
                {
                    case ActionGlyph.Refresh:
                        g.DrawArc(pen, 2, 2, 12, 12, 25, 294);
                        g.DrawLines(pen, new[] { new Point(14, 1), new Point(14, 5), new Point(10, 5) });
                        break;
                    case ActionGlyph.Play:
                        g.DrawPolygon(pen, new[] { new Point(4, 2), new Point(14, 8), new Point(4, 14) });
                        break;
                    case ActionGlyph.Stop:
                        g.DrawRectangle(pen, 3, 3, 10, 10);
                        break;
                    case ActionGlyph.Camera:
                        g.DrawPolygon(pen, new[] { new Point(1, 5), new Point(4, 5), new Point(6, 2), new Point(10, 2),
                            new Point(12, 5), new Point(15, 5), new Point(15, 14), new Point(1, 14) });
                        g.DrawEllipse(pen, 5.5f, 6.5f, 5, 5);
                        break;
                    case ActionGlyph.Download:
                    case ActionGlyph.Upload:
                        bool down = glyph == ActionGlyph.Download;
                        g.DrawLine(pen, 8, 1, 8, 10);
                        g.DrawLines(pen, new[] { new Point(4, down ? 6 : 5), new Point(8, down ? 10 : 1), new Point(12, down ? 6 : 5) });
                        g.DrawLines(pen, new[] { new Point(1, 11), new Point(1, 14), new Point(15, 14), new Point(15, 11) });
                        break;
                    case ActionGlyph.Copy:
                        g.DrawRectangle(pen, 5, 5, 9, 10);
                        g.DrawLines(pen, new[] { new Point(2, 11), new Point(2, 1), new Point(11, 1) });
                        break;
                    case ActionGlyph.Folder:
                        g.DrawPolygon(pen, new[] { new Point(1, 3), new Point(6, 3), new Point(8, 5), new Point(15, 5),
                            new Point(15, 14), new Point(1, 14) });
                        break;
                    case ActionGlyph.Probe:
                        g.DrawEllipse(pen, 1, 1, 10, 10);
                        g.DrawLine(pen, 10, 10, 15, 15);
                        break;
                    case ActionGlyph.Center:
                        g.DrawEllipse(pen, 2, 2, 12, 12);
                        g.DrawLine(pen, 8, 5, 8, 11);
                        g.DrawLine(pen, 5, 8, 11, 8);
                        break;
                    case ActionGlyph.Compare:
                        g.DrawLines(pen, new[] { new Point(1, 5), new Point(14, 5), new Point(10, 1) });
                        g.DrawLines(pen, new[] { new Point(15, 11), new Point(2, 11), new Point(6, 15) });
                        break;
                }
            }
            g.Restore(state);
        }

        public static void DrawGrid(Graphics g, Rectangle bounds)
        {
            int pitch = Theme.S(24);
            using (var b = new SolidBrush(Color.FromArgb(60, Theme.TextMuted)))
                for (int x = bounds.Left + bounds.Width % pitch / 2; x < bounds.Right; x += pitch)
                    for (int y = bounds.Top + bounds.Height % pitch / 2; y < bounds.Bottom; y += pitch)
                        g.FillRectangle(b, x, y, Theme.Sf(1.2f), Theme.Sf(1.2f));
        }

        public static void DrawMark(Graphics g, Rectangle rect, Color color)
        {
            var saved = g.Save();
            g.TranslateTransform(rect.X, rect.Y);
            g.ScaleTransform(rect.Width / 32f, rect.Height / 32f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(color, 2.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 4; i++)
                {
                    g.DrawLines(p, new[] { new Point(12, 5), new Point(5, 5), new Point(5, 12) });
                    g.TranslateTransform(32, 0);
                    g.RotateTransform(90);
                }
                g.DrawEllipse(p, 12, 12, 8, 8);
            }
            g.Restore(saved);
        }
    }

    internal sealed class StudioMark : Control
    {
        public StudioMark() { TabStop = false; ResizeRedraw = true; DoubleBuffered = true; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int side = Math.Min(Width, Height) - 2;
            if (side < 1) return;
            var r = new Rectangle(1, (Height - side) / 2, side, side);
            using (var path = Theme.RoundedRect(r, Theme.S(9)))
            using (var b = new SolidBrush(Theme.Accent))
                g.FillPath(b, path);
            r.Inflate(-Theme.S(2), -Theme.S(2));
            StudioArt.DrawMark(g, r, Theme.Ink);
        }
    }

    // Vector illustration. The same artwork stays sharp at the system's display scale.
    internal sealed class ChipDiagram : Control
    {
        public ChipDiagram() { TabStop = false; ResizeRedraw = true; DoubleBuffered = true; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            StudioArt.DrawGrid(g, ClientRectangle);
            float scale = Math.Min(Width / 340f, Height / 130f);
            if (scale <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.ScaleTransform(scale, scale);
            using (var line = new Pen(Color.FromArgb(130, Theme.Accent), 1.2f))
            using (var dim = new Pen(Color.FromArgb(90, Theme.Blue), 1f))
            using (var solder = new SolidBrush(Theme.Accent))
            {
                for (int side = 0; side < 2; side++)
                {
                    for (int i = -4; i <= 4; i++)
                    {
                        int y = i * 7, x = 66 + (4 - Math.Abs(i)) * 10;
                        int end = 152 - (Math.Abs(i) % 3) * 16;
                        var pen = (i + side) % 3 == 0 ? line : dim;
                        g.DrawLines(pen, new[] { new Point(50, y), new Point(x, y),
                            new Point(x + Math.Abs(y), y * 2), new Point(end, y * 2) });
                        g.DrawEllipse(pen, end, y * 2 - 2, 4, 4);
                        if (pen == line) g.FillEllipse(solder, x + Math.Abs(y) - 2, y * 2 - 2, 4, 4);
                    }
                    g.RotateTransform(180);
                }

                for (int side = 0; side < 4; side++)
                {
                    for (int i = -5; i <= 5; i++)
                    {
                        if (side % 2 == 1 && Math.Abs(i) > 4) continue;
                        g.DrawLine(line, i * 7, -46, i * 7, -52);
                        g.DrawLine(dim, i * 7, -53, i * 7, -61);
                    }
                    g.RotateTransform(90);
                }
                using (var body = Theme.RoundedRect(new Rectangle(-46, -46, 92, 92), 10))
                using (var fill = new LinearGradientBrush(new Point(-46, -46), new Point(46, 46),
                    Color.FromArgb(34, 82, 83), Color.FromArgb(22, 36, 50)))
                using (var font = new Font("Consolas", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(fill, body);
                    g.DrawPath(line, body);
                    g.DrawRectangle(dim, -39, -39, 78, 78);
                    g.FillEllipse(solder, -35, -35, 4, 4);
                    StudioArt.DrawMark(g, new Rectangle(-13, -25, 26, 26), Theme.Accent);
                    g.DrawString("MS2133", font, solder, new PointF(0, 16), format);
                }
            }
        }
    }

    internal sealed class ReportPrompt : Control
    {
        private readonly StudioPage _icon;
        private readonly string _title, _description;

        public ReportPrompt(StudioPage icon, string title, string description)
        {
            _icon = icon;
            _title = title;
            _description = description;
            TabStop = false;
            ResizeRedraw = DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cy = Height / 2;
            StudioArt.DrawGrid(g, ClientRectangle);
            int side = Theme.S(34);
            NavButton.DrawNavIcon(g, _icon, new Rectangle((Width - side) / 2, cy - Theme.S(50), side, side), Theme.Accent);
            TextRenderer.DrawText(g, _title, Theme.FontH2, new Rectangle(0, cy, Width, Theme.S(30)), Theme.TextPrimary, Theme.Center);
            TextRenderer.DrawText(g, _description, Theme.FontSmall, new Rectangle(0, cy + Theme.S(32), Width, Theme.S(24)), Theme.TextMuted, Theme.Center);
        }
    }

    internal sealed class CropCanvas : Control
    {
        public event Action<int, int> Moved;
        public event Action<int, int> Nudged;
        private Size _input;
        private Rectangle _roi;
        private bool _valid;
        private Point _grab;

        public CropCanvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.BgInput;
            Cursor = Cursors.SizeAll;
            AccessibleName = "裁剪选区，用方向键移动";
            TabStop = true;
        }

        public void SetViewport(Size input, Rectangle roi, bool valid)
        {
            _input = input;
            _roi = roi;
            _valid = valid;
            Invalidate();
        }

        private float Ratio
        {
            get
            {
                return Math.Min((Width - Theme.S(52)) / (float)_input.Width,
                    (Height - Theme.S(80)) / (float)_input.Height);
            }
        }

        private RectangleF Frame
        {
            get
            {
                float w = _input.Width * Ratio, h = _input.Height * Ratio;
                return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
            }
        }

        private Point ToPixels(Point client)
        {
            var frame = Frame;
            return new Point((int)Math.Round((client.X - frame.X) / Ratio), (int)Math.Round((client.Y - frame.Y) / Ratio));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Ratio <= 0 || !Frame.Contains(e.Location)) return;
            Focus();
            var at = ToPixels(e.Location);
            _grab = _roi.Contains(at) ? new Point(at.X - _roi.X, at.Y - _roi.Y) : new Point(_roi.Width / 2, _roi.Height / 2);
            Capture = true;
            MoveTo(at);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left && Ratio > 0) MoveTo(ToPixels(e.Location));
        }

        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void MoveTo(Point at)
        {
            if (Moved != null) Moved(at.X - _grab.X, at.Y - _grab.Y);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return (key >= Keys.Left && key <= Keys.Down) || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Nudged == null) return;
            switch (e.KeyCode)
            {
                case Keys.Left: Nudged(-16, 0); break;
                case Keys.Right: Nudged(16, 0); break;
                case Keys.Up: Nudged(0, -16); break;
                case Keys.Down: Nudged(0, 16); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_input.IsEmpty || Ratio <= 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var frame = Frame;
            var color = _valid ? Theme.Accent : Theme.Warning;
            var roi = new RectangleF(frame.X + _roi.X * Ratio, frame.Y + _roi.Y * Ratio,
                _roi.Width * Ratio, _roi.Height * Ratio);
            using (var bg = new SolidBrush(Theme.BgCard))
            using (var line = new Pen(Theme.Border))
            using (var axis = new Pen(Color.FromArgb(100, Theme.TextMuted)) { DashStyle = DashStyle.Dash })
            {
                g.FillRectangle(bg, frame);
                StudioArt.DrawGrid(g, Rectangle.Round(frame));
                g.DrawRectangle(line, frame.X, frame.Y, frame.Width, frame.Height);
                g.DrawLine(axis, frame.X, Height / 2f, frame.Right, Height / 2f);
                g.DrawLine(axis, Width / 2f, frame.Top, Width / 2f, frame.Bottom);
            }
            var state = g.Save();
            g.SetClip(frame);
            using (var tint = new SolidBrush(Color.FromArgb(46, color)))
            using (var edge = new Pen(color, Theme.Sf(1.5f)))
            using (var corners = new Pen(color, Theme.Sf(4f)))
            {
                g.FillRectangle(tint, roi);
                g.DrawRectangle(edge, roi.X, roi.Y, roi.Width, roi.Height);
                float d = Math.Min(Theme.S(12), Math.Min(roi.Width, roi.Height) / 3f);
                foreach (int x in new[] { -1, 1 })
                    foreach (int y in new[] { -1, 1 })
                    {
                        float cx = x < 0 ? roi.Left : roi.Right, cy = y < 0 ? roi.Top : roi.Bottom;
                        g.DrawLines(corners, new[] { new PointF(cx - x * d, cy), new PointF(cx, cy), new PointF(cx, cy - y * d) });
                    }
                if (roi.Width > Theme.S(84) && roi.Height > Theme.S(22))
                    TextRenderer.DrawText(g, _roi.Width + " × " + _roi.Height, Theme.FontCode, Rectangle.Round(roi), color, Theme.Center);
            }
            g.Restore(state);
            var top = new Rectangle((int)frame.X, (int)frame.Y - Theme.S(30), (int)frame.Width, Theme.S(24));
            string input = string.Format("{0} × {1}", _input.Width, _input.Height);
            TextRenderer.DrawText(g, input, Theme.FontCode, top, Theme.TextMuted, Theme.Line);
            var bottom = new Rectangle(0, (int)frame.Bottom + Theme.S(6), Width, Theme.S(24));
            TextRenderer.DrawText(g, string.Format("X {0}     Y {1}     /     {2} × {3}", _roi.X, _roi.Y, _roi.Width, _roi.Height),
                Theme.FontMono, bottom, color, Theme.Center);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Theme.Accent)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}
