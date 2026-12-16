using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MS2133Studio
{
    internal sealed class StudioToolTip : ToolTip
    {
        public StudioToolTip()
        {
            OwnerDraw = true;
            InitialDelay = 450;
            AutoPopDelay = 12000;
            Popup += delegate(object sender, PopupEventArgs e)
            {
                if (e.AssociatedControl == null) return;
                var size = TextRenderer.MeasureText(GetToolTip(e.AssociatedControl), Theme.FontSmall, Theme.Sz(380, 480),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                e.ToolTipSize = new Size(size.Width + Theme.S(24), size.Height + Theme.S(16));
            };
            Draw += delegate(object sender, DrawToolTipEventArgs e)
            {
                e.Graphics.Clear(Theme.BgCardAlt);
                using (var pen = new Pen(Theme.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                var bounds = e.Bounds;
                bounds.Inflate(-Theme.S(10), -Theme.S(6));
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, Theme.FontSmall, bounds, Theme.TextPrimary,
                    TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
        }
    }

    internal static class FieldArt
    {
        public static void Paint(Control control, Graphics g, bool hot, bool active)
        {
            g.Clear(Theme.ResolveOpaqueBg(control.Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (control.Width < 4 || control.Height < 4) return;
            var box = new Rectangle(1, 1, control.Width - 2, control.Height - 2);
            Color stroke = !control.Enabled ? Theme.BorderSubtle : active ? Theme.Accent :
                hot ? Theme.TextMuted : Theme.Border;
            using (var path = Theme.RoundedRect(box, Theme.S(7)))
            using (var fill = new SolidBrush(Theme.BgInput))
            using (var border = new Pen(stroke, active ? Theme.Sf(1.5f) : 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }

        public static Pen Stroke(Color color)
        {
            return new Pen(color, Theme.Sf(1.6f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        }

        public static void Fill(Graphics g, Rectangle bounds, int radius, Color color)
        {
            if (bounds.Width < 2 || bounds.Height < 2) return;
            using (var brush = new SolidBrush(color))
            using (var path = Theme.RoundedRect(bounds, Theme.S(radius)))
                g.FillPath(brush, path);
        }
    }

    // Leave caret, selection, IME composition and clipboard handling to the borderless text editor.
    internal sealed class InputFrame : Panel
    {
        private readonly Control _editor;
        private readonly bool _search;
        private bool _overClear;

        public InputFrame(Control editor, bool search = false)
        {
            _editor = editor;
            _search = search;
            BackColor = Theme.BgInput;
            Cursor = Cursors.IBeam;
            DoubleBuffered = ResizeRedraw = true;
            editor.GotFocus += delegate { Invalidate(); };
            editor.LostFocus += delegate { Invalidate(); };
            if (_search) editor.TextChanged += delegate { Invalidate(); };
            Controls.Add(editor);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_editor == null) return;
            int inset = Theme.S(_search ? 34 : 11);
            _editor.SetBounds(inset, Math.Max(0, (Height - _editor.Height) / 2),
                Math.Max(1, Width - 2 * inset), _editor.Height);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over = _search && e.X >= Width - Theme.S(32) && _editor.Text.Length > 0;
            if (_overClear == over) return;
            _overClear = over;
            Cursor = over ? Cursors.Hand : Cursors.IBeam;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _overClear = false;
            Cursor = Cursors.IBeam;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_search && e.X >= Width - Theme.S(32)) _editor.Text = "";
            _editor.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            FieldArt.Paint(this, g, _overClear, ContainsFocus);
            if (!_search) return;
            int x = Theme.S(16), y = Height / 2, r = Theme.S(5);
            using (var p = FieldArt.Stroke(ContainsFocus ? Theme.Accent : Theme.TextMuted))
            {
                g.DrawEllipse(p, x - r, y - r - 1, r * 2, r * 2);
                g.DrawLine(p, x + r - 1, y + r - 2, x + r * 2 - 1, y + r * 2 - 2);
            }
            if (_editor.Text.Length == 0) return;
            x = Width - Theme.S(17);
            using (var p = FieldArt.Stroke(_overClear ? Theme.Accent : Theme.TextSecondary))
            {
                g.DrawLine(p, x - r, y - r, x + r, y + r);
                g.DrawLine(p, x + r, y - r, x - r, y + r);
            }
        }
    }

    internal sealed class StudioStepper : UserControl
    {
        private readonly TextBox _edit;
        private readonly Timer _repeat = new Timer();
        private readonly int _min, _max, _step;
        private int _value, _hover, _pressed;
        private bool _sync;
        public event EventHandler ValueChanged;

        public StudioStepper(int value, int min, int max, int step)
        {
            _min = min;
            _max = max;
            _step = step;
            DoubleBuffered = ResizeRedraw = true;
            BackColor = Theme.BgInput;
            AccessibleRole = AccessibleRole.SpinButton;
            TabStop = false;
            Cursor = Cursors.Hand;
            _edit = new TextBox { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center,
                Font = Theme.FontMono, ForeColor = Theme.TextPrimary, BackColor = Theme.BgInput, MaxLength = max.ToString().Length,
                Cursor = Cursors.IBeam };
            _edit.GotFocus += delegate { Invalidate(); _edit.SelectAll(); };
            _edit.LostFocus += delegate { Commit(); Invalidate(); };
            _edit.KeyPress += delegate(object sender, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && (e.KeyChar < '0' || e.KeyChar > '9')) e.Handled = true;
            };
            _edit.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                switch (e.KeyCode)
                {
                    case Keys.Up: Step(1); break;
                    case Keys.Down: Step(-1); break;
                    case Keys.PageUp: Step(10); break;
                    case Keys.PageDown: Step(-10); break;
                    case Keys.Enter: Commit(); break;
                    case Keys.Escape: Value = _value; break;
                    default: return;
                }
                _edit.SelectAll();
                e.SuppressKeyPress = true;
            };
            _edit.TextChanged += delegate
            {
                int n;
                if (!_sync && int.TryParse(_edit.Text, out n) && n >= _min && n <= _max)
                    SetValue(n);
            };
            _edit.MouseWheel += delegate(object sender, MouseEventArgs e)
            {
                if (!_edit.Focused) return;
                Step(Math.Sign(e.Delta));
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            };
            _repeat.Tick += delegate
            {
                _repeat.Interval = 85;
                if (_pressed == _hover && _pressed != 0) Step(_pressed);
            };
            Controls.Add(_edit);
            Value = value;
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int next = Math.Max(_min, Math.Min(_max, value));
                _sync = true;
                _edit.Text = next.ToString();
                _sync = false;
                SetValue(next);
            }
        }

        private void SetValue(int next)
        {
            if (next == _value) return;
            _value = next;
            Invalidate();
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        private void Commit()
        {
            int n;
            Value = int.TryParse(_edit.Text, out n) ? n : _value;
        }

        internal void Step(int amount)
        {
            Commit();
            Value = _value + _step * amount;
            _edit.SelectAll();
        }

        private int ButtonWidth { get { return Math.Max(1, Math.Min(Theme.S(30), Width / 4)); } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_edit == null) return;
            int pad = ButtonWidth + Theme.S(2);
            _edit.SetBounds(pad, Math.Max(1, (Height - _edit.Height) / 2), Math.Max(1, Width - pad * 2), _edit.Height);
        }

        private int Hit(int x)
        {
            return x < ButtonWidth ? -1 : x >= Width - ButtonWidth ? 1 : 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hot = ClientRectangle.Contains(e.Location) ? Hit(e.X) : 0;
            if (_hover != hot) { _hover = hot; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = 0;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _edit.Focus();
            _edit.AccessibleName = AccessibleName;
            _hover = _pressed = Hit(e.X);
            if (_pressed == 0) return;
            Capture = true;
            Step(_pressed);
            _repeat.Interval = 410;
            _repeat.Start();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _repeat.Stop();
            _pressed = 0;
            Capture = false;
            base.OnMouseUp(e);
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            _repeat.Stop();
            _pressed = 0;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            FieldArt.Paint(this, g, _hover != 0, ContainsFocus);
            int w = ButtonWidth, inset = Theme.S(4);
            for (int direction = -1; direction <= 1; direction += 2)
            {
                bool available = Enabled && (direction > 0 ? _value < _max : _value > _min);
                bool hot = _hover == direction && available;
                var rect = new Rectangle(direction < 0 ? inset : Width - w, inset, w - inset, Height - inset * 2);
                FieldArt.Fill(g, rect, 5, hot ? (_pressed == direction ? Theme.Accent : Theme.SuccessBg) : Theme.BgCardAlt);
                int x = rect.Left + rect.Width / 2, y = Height / 2, r = Theme.S(4);
                using (var pen = FieldArt.Stroke(!available ? Theme.Border : hot && _pressed == direction ? Theme.Ink :
                    hot ? Theme.Accent : Theme.TextSecondary))
                {
                    g.DrawLine(pen, x - r, y, x + r, y);
                    if (direction > 0) g.DrawLine(pen, x, y - r, x, y + r);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _repeat.Dispose();
            base.Dispose(disposing);
        }
    }
}
