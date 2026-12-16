using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MS2133Studio
{
    // Shared by the option list and report viewers. Values can be rows or pixels.
    internal sealed class ScrollRail : Control
    {
        private int _extent, _page, _offset, _grab = -1;
        private bool _hot;
        private readonly bool _horizontal;
        public event EventHandler Scrolled;

        public ScrollRail(bool horizontal = false)
        {
            _horizontal = horizontal;
            TabStop = false;
            DoubleBuffered = ResizeRedraw = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.ScrollBar;
        }

        private int Length { get { return _horizontal ? Width : Height; } }
        private int Range { get { return Math.Max(0, _extent - _page); } }
        private int Grip { get { return Math.Min(Length, Math.Max(Theme.S(28), Length * _page / Math.Max(1, _extent))); } }
        private int Start { get { return (int)((long)(Length - Grip) * _offset / Math.Max(1, Range)); } }

        public int Offset
        {
            get { return _offset; }
            set
            {
                int next = Math.Max(0, Math.Min(Range, value));
                if (_offset == next) return;
                _offset = next;
                Invalidate();
                if (Scrolled != null) Scrolled(this, EventArgs.Empty);
            }
        }

        public void Configure(int extent, int page)
        {
            _extent = extent;
            _page = page;
            Offset = _offset;
            Visible = Range > 0;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int pos = _horizontal ? e.X : e.Y;
            if (pos < Start) Offset -= _page;
            else if (pos >= Start + Grip) Offset += _page;
            else { _grab = pos - Start; Capture = true; }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Capture || _grab < 0) return;
            int pos = (_horizontal ? e.X : e.Y) - _grab;
            Offset = (int)Math.Round((double)pos * Range / Math.Max(1, Length - Grip));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) _grab = -1;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int w = Theme.S(_hot || _grab >= 0 ? 7 : 5);
            var box = _horizontal ? new Rectangle(Start, (Height - w) / 2, Grip, w)
                                  : new Rectangle((Width - w) / 2, Start, w, Grip);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            FieldArt.Fill(e.Graphics, box, 4, _grab >= 0 ? Theme.Accent : _hot ? Theme.TextMuted : Theme.Border);
        }
    }

    internal sealed class ModernComboBox : Control
    {
        internal sealed class Options : Collection<object>
        {
            private readonly ModernComboBox _owner;
            public Options(ModernComboBox owner) { _owner = owner; }
            public void AddRange(object[] values) { foreach (var value in values) Add(value); }
            protected override void ClearItems()
            {
                _owner.DroppedDown = false;
                base.ClearItems();
                _owner.SelectedIndex = -1;
                _owner.Invalidate();
            }
        }

        private int _selected = -1;
        private bool _hot;
        private string _prefix = "";
        private DateTime _lastTyped;
        private Popup _popup;
        public readonly Options Items;
        public int DropDownWidth { get; set; }
        public int MaxDropDownItems { get; set; }
        public event EventHandler SelectedIndexChanged;
        public object SelectedItem { get { return _selected < 0 ? null : Items[_selected]; } }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                if (value < -1 || value >= Items.Count) throw new ArgumentOutOfRangeException("value");
                if (value == _selected) return;
                _selected = value;
                Text = SelectedItem == null ? "" : SelectedItem.ToString();
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public ModernComboBox()
        {
            Items = new Options(this);
            DoubleBuffered = ResizeRedraw = true;
            TabStop = true;
            Font = Theme.FontBody;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.ComboBox;
            MaxDropDownItems = 9;
            Size = Theme.Sz(200, 34);
        }

        public bool DroppedDown
        {
            get { return _popup != null && _popup.Visible; }
            set
            {
                if (value == DroppedDown) return;
                if (!value) { _popup.Close(); return; }
                if (!Enabled || Items.Count == 0) return;
                if (_popup == null) _popup = new Popup(this);
                _popup.Open();
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) DroppedDown = false;
            base.OnVisibleChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) DroppedDown = false;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            DroppedDown = !DroppedDown;
        }

        private void MoveTo(int index)
        {
            if (Items.Count == 0) return;
            index = Math.Max(0, Math.Min(Items.Count - 1, index));
            if (DroppedDown) _popup.Highlight(index);
            else SelectedIndex = index;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (DroppedDown) _popup.ScrollOptions(e.Delta);
            else if (Focused) MoveTo(_selected - Math.Sign(e.Delta));
            else base.OnMouseWheel(e);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (char.IsControl(e.KeyChar) || e.KeyChar == ' ') return;
            if ((DateTime.UtcNow - _lastTyped).TotalSeconds > 1) _prefix = "";
            _prefix += e.KeyChar;
            _lastTyped = DateTime.UtcNow;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].ToString().StartsWith(_prefix, StringComparison.CurrentCultureIgnoreCase))
                {
                    MoveTo(i);
                    break;
                }
            e.Handled = true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (DroppedDown)
            {
                if (_popup.HandleKey(keyData)) return true;
                if (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab)) DroppedDown = false;
            }
            switch (keyData)
            {
                case Keys.F4: case Keys.Alt | Keys.Down: case Keys.Space: case Keys.Enter:
                    DroppedDown = true;
                    return true;
                case Keys.Up: MoveTo(_selected - 1); return true;
                case Keys.Down: MoveTo(_selected + 1); return true;
                case Keys.Home: MoveTo(0); return true;
                case Keys.End: MoveTo(Items.Count - 1); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool active = Focused || DroppedDown;
            FieldArt.Paint(this, g, _hot, active);
            int right = Theme.S(32), left = Theme.S(11);
            if (Width < right + left) return;
            string label = _selected < 0 ? (Items.Count == 0 ? "暂无可选项" : "请选择") : Text;
            TextRenderer.DrawText(g, label, Font, new Rectangle(left, 0, Width - left - right, Height),
                Enabled && _selected >= 0 ? Theme.TextPrimary : Theme.TextMuted, Theme.Line);
            float x = Width - right / 2f, y = Height / 2f, a = Theme.Sf(4f), dy = DroppedDown ? -a / 2 : a / 2;
            using (var pen = FieldArt.Stroke(active || _hot ? Theme.Accent : Theme.TextMuted))
                g.DrawLines(pen, new[] { new PointF(x - a, y - dy), new PointF(x, y + dy), new PointF(x + a, y - dy) });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _popup != null) { _popup.Dispose(); _popup = null; }
            base.Dispose(disposing);
        }

        // A single painted viewport keeps mouse, keyboard and scroll state consistent for large device lists.
        private sealed class Popup : ToolStripDropDown
        {
            private readonly ModernComboBox _owner;
            private readonly ToolStripControlHost _host;
            private readonly ScrollRail _scroll = new ScrollRail();
            private readonly OptionPanel _list = new OptionPanel();
            private readonly int _row = Theme.S(34);
            private int _hotIndex, _rows;

            private sealed class OptionPanel : Panel
            {
                public OptionPanel() { DoubleBuffered = ResizeRedraw = true; }
            }

            public Popup(ModernComboBox owner)
            {
                _owner = owner;
                AutoSize = false;
                Padding = Margin = Padding.Empty;
                BackColor = _list.BackColor = _scroll.BackColor = Theme.BgCard;
                DropShadowEnabled = true;
                _list.Cursor = Cursors.Hand;
                _list.Controls.Add(_scroll);
                _host = new ToolStripControlHost(_list) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false };
                Items.Add(_host);
                _list.Paint += DrawOptions;
                _list.MouseMove += delegate(object sender, MouseEventArgs e)
                {
                    int index = IndexAt(e.Y);
                    if (index >= 0 && index != _hotIndex) { _hotIndex = index; _list.Invalidate(); }
                };
                _list.MouseUp += delegate(object sender, MouseEventArgs e)
                {
                    int index = IndexAt(e.Y);
                    if (index >= 0 && e.Button == MouseButtons.Left) Choose(index);
                };
                _scroll.Scrolled += delegate
                {
                    _hotIndex = Math.Max(_scroll.Offset, Math.Min(_hotIndex, _scroll.Offset + _rows - 1));
                    _list.Invalidate();
                };
                _scroll.MouseWheel += delegate(object sender, MouseEventArgs e) { ScrollOptions(e.Delta); };
                _list.MouseWheel += delegate(object sender, MouseEventArgs e) { ScrollOptions(e.Delta); };
                Closed += delegate { _owner.Invalidate(); };
            }

            public void Open()
            {
                var area = Screen.FromControl(_owner).WorkingArea;
                var below = _owner.PointToScreen(new Point(0, _owner.Height + Theme.S(5)));
                int above = _owner.PointToScreen(Point.Empty).Y - Theme.S(5);
                int width = _owner.Width;
                foreach (object option in _owner.Items)
                    width = Math.Max(width, Math.Min(_owner.DropDownWidth > 0 ? _owner.DropDownWidth : Theme.S(460),
                        TextRenderer.MeasureText(option.ToString(), _owner.Font).Width + Theme.S(60)));
                int space = Math.Max(area.Bottom - below.Y, above - area.Top);
                _rows = Math.Max(1, Math.Min((_owner.MaxDropDownItems > 0 ? _owner.MaxDropDownItems : 9),
                    Math.Min(_owner.Items.Count, (space - Theme.S(12)) / _row)));
                Size = _host.Size = _list.Size = new Size(Math.Min(width, area.Width), _rows * _row + Theme.S(12));
                _scroll.SetBounds(Width - Theme.S(14), Theme.S(6), Theme.S(12), _rows * _row);
                _scroll.Configure(_owner.Items.Count, _rows);
                Highlight(Math.Max(0, _owner.SelectedIndex));
                Show(new Point(Math.Max(area.Left, Math.Min(below.X, area.Right - Width)),
                    below.Y + Height <= area.Bottom ? below.Y : above - Height));
                _list.Bounds = _host.Bounds;
            }

            private int IndexAt(int y)
            {
                y -= Theme.S(6);
                return y < 0 || y >= _row * _rows ? -1 : _scroll.Offset + y / _row;
            }

            public void Highlight(int index)
            {
                _hotIndex = Math.Max(0, Math.Min(_owner.Items.Count - 1, index));
                if (_hotIndex < _scroll.Offset) _scroll.Offset = _hotIndex;
                else if (_hotIndex >= _scroll.Offset + _rows) _scroll.Offset = _hotIndex - _rows + 1;
                _list.Invalidate();
            }

            public void ScrollOptions(int delta)
            {
                _scroll.Offset -= Math.Sign(delta) * 3;
                Highlight(Math.Max(_scroll.Offset, Math.Min(_scroll.Offset + _rows - 1, _hotIndex)));
            }

            protected override void OnMouseWheel(MouseEventArgs e) { ScrollOptions(e.Delta); }

            private void Choose(int index)
            {
                Close();
                _owner.SelectedIndex = index;
                _owner.Focus();
            }

            public bool HandleKey(Keys key)
            {
                switch (key)
                {
                    case Keys.Up: Highlight(_hotIndex - 1); break;
                    case Keys.Down: Highlight(_hotIndex + 1); break;
                    case Keys.PageUp: Highlight(_hotIndex - _rows); break;
                    case Keys.PageDown: Highlight(_hotIndex + _rows); break;
                    case Keys.Home: Highlight(0); break;
                    case Keys.End: Highlight(_owner.Items.Count - 1); break;
                    case Keys.Enter: case Keys.Space: Choose(_hotIndex); break;
                    case Keys.Escape: case Keys.F4: case Keys.Alt | Keys.Up: Close(); break;
                    default: return false;
                }
                return true;
            }

            protected override bool ProcessCmdKey(ref Message m, Keys key)
            {
                return HandleKey(key) || base.ProcessCmdKey(ref m, key);
            }

            private void DrawOptions(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Theme.Border)) g.DrawRectangle(pen, 0, 0, _list.Width - 1, _list.Height - 1);
                int left = Theme.S(6);
                for (int i = 0; i < _rows; i++)
                {
                    int index = _scroll.Offset + i;
                    if (index >= _owner.Items.Count) break;
                    bool selected = index == _owner.SelectedIndex;
                    int y = left + i * _row;
                    int width = _list.Width - 2 * left - (_scroll.Visible ? Theme.S(10) : 0);
                    if (_hotIndex == index || selected)
                        FieldArt.Fill(g, new Rectangle(left, y, width, _row - 1), 6,
                            selected ? Theme.SuccessBg : Theme.BgCardAlt);
                    TextRenderer.DrawText(g, _owner.Items[index].ToString(), _owner.Font,
                        new Rectangle(left + Theme.S(9), y, width - Theme.S(38), _row),
                        selected ? Theme.Accent : Theme.TextPrimary, Theme.Line);
                    if (!selected) continue;
                    int cx = left + width - Theme.S(16), cy = y + _row / 2;
                    using (var p = FieldArt.Stroke(Theme.Accent))
                        g.DrawLines(p, new[] { new Point(cx - Theme.S(5), cy), new Point(cx - 1, cy + Theme.S(4)),
                            new Point(cx + Theme.S(6), cy - Theme.S(4)) });
                }
            }
        }
    }
}
