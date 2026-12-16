using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MS2133Studio
{
    internal sealed class SegmentBar : Control
    {
        private readonly string[] _labels;
        private int _index = -1, _hot = -1;
        public event EventHandler SelectedIndexChanged;

        public SegmentBar(string name, params string[] labels)
        {
            _labels = labels;
            AccessibleName = name;
            AccessibleRole = AccessibleRole.PageTabList;
            TabStop = true;
            Cursor = Cursors.Hand;
            DoubleBuffered = ResizeRedraw = true;
            Font = Theme.FontBody;
        }

        public int SelectedIndex
        {
            get { return _index; }
            set
            {
                if (value == _index || value < 0 || value >= _labels.Length) return;
                _index = value;
                Text = _labels[value];
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        private int IndexAt(int x)
        {
            return Math.Min(_labels.Length - 1, Math.Max(0, x * _labels.Length / Math.Max(1, Width)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexAt(e.X);
            if (_hot != index) { _hot = index; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Focus(); SelectedIndex = IndexAt(e.X); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            switch (keys)
            {
                case Keys.Home: SelectedIndex = 0; return true;
                case Keys.End: SelectedIndex = _labels.Length - 1; return true;
                case Keys.Left: case Keys.Up: SelectedIndex--; return true;
                case Keys.Right: case Keys.Down: SelectedIndex++; return true;
                case Keys.Space: SelectedIndex = (_index + 1) % _labels.Length; return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            FieldArt.Paint(this, g, false, Focused && ShowFocusCues);
            int pad = Theme.S(4);
            for (int i = 0; i < _labels.Length; i++)
            {
                int x = pad + (Width - pad * 2) * i / _labels.Length;
                var box = new Rectangle(x, pad, (Width - 2 * pad) / _labels.Length - 1, Height - pad * 2);
                bool selected = i == _index;
                if (selected || _hot == i)
                    FieldArt.Fill(g, box, 5, selected && Enabled ? Theme.SuccessBg : Theme.BgCardAlt);
                TextRenderer.DrawText(g, _labels[i], selected ? Theme.FontBodyB : Font, box, !Enabled ? Theme.TextMuted :
                    selected ? Theme.Accent : _hot == i ? Theme.TextPrimary : Theme.TextSecondary, Theme.Center);
            }
        }
    }

    // The same header, close target and keyboard behavior for every in-app dialog.
    internal sealed class StudioDialog : Form
    {
        private readonly bool _warning;
        private bool _dragging, _hot;
        private Point _offset;
        private int Header { get { return Theme.S(54); } }
        private Rectangle CloseTarget { get { return new Rectangle(Width - Theme.S(52), Theme.S(10), Theme.S(36), Theme.S(34)); } }

        public StudioDialog(string title, int width, int height, bool warning = false)
        {
            _warning = warning;
            Text = title;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            DoubleBuffered = ResizeRedraw = true;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontBody;
            ShowInTaskbar = false;
            Padding = Theme.Pad(16, 54, 16, 16);
            ClientSize = Theme.Sz(width, height + 38);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int HitTest = 0x84, Client = 1, BottomRight = 17;
            if (m.Msg == HitTest && m.Result.ToInt32() == Client)
            {
                Point point = PointToClient(Cursor.Position);
                if (point.X >= Width - Theme.S(16) && point.Y >= Height - Theme.S(16))
                    m.Result = new IntPtr(BottomRight);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || e.Y > Header) return;
            if (CloseTarget.Contains(e.Location)) { DialogResult = DialogResult.Cancel; Close(); return; }
            _offset = e.Location;
            _dragging = true;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && Capture && e.Button == MouseButtons.Left)
            {
                var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(Math.Max(screen.Left, Math.Min(screen.Right - Width, Cursor.Position.X - _offset.X)),
                    Math.Max(screen.Top, Math.Min(screen.Bottom - Header, Cursor.Position.Y - _offset.Y)));
                return;
            }
            bool hot = CloseTarget.Contains(e.Location);
            if (_hot == hot) return;
            _hot = hot;
            Cursor = hot ? Cursors.Hand : Cursors.Default;
            Invalidate(CloseTarget);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) _dragging = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = false;
            Cursor = Cursors.Default;
            Invalidate(CloseTarget);
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Border))
            {
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                for (int i = 0; i < 3; i++)
                {
                    int d = Theme.S(6 + i * 4);
                    g.DrawLine(pen, Width - d, Height - 4, Width - 4, Height - d);
                }
            }
            var icon = new Rectangle(Theme.S(20), Theme.S(16), Theme.S(22), Theme.S(22));
            if (_warning)
            {
                using (var p = FieldArt.Stroke(Theme.Warning))
                {
                    g.DrawEllipse(p, icon);
                    g.DrawLine(p, icon.X + icon.Width / 2, icon.Y + Theme.S(5), icon.X + icon.Width / 2, icon.Y + Theme.S(12));
                    g.DrawEllipse(p, icon.X + icon.Width / 2 - 1, icon.Y + Theme.S(16), 1, 1);
                }
            }
            else StudioArt.DrawMark(g, icon, Theme.Accent);
            TextRenderer.DrawText(g, Text, Theme.FontH2, new Rectangle(Theme.S(54), 0, Width - Theme.S(118), Header),
                Theme.TextPrimary, Theme.Line);
            var box = CloseTarget;
            if (_hot) FieldArt.Fill(g, box, 7, Theme.DangerBg);
            int x = box.Left + box.Width / 2, y = box.Top + box.Height / 2, r = Theme.S(5);
            using (var p = FieldArt.Stroke(_hot ? Theme.Danger : Theme.TextSecondary))
            {
                g.DrawLine(p, x - r, y - r, x + r, y + r);
                g.DrawLine(p, x - r, y + r, x + r, y - r);
            }
        }
    }
}
