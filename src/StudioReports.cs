using System;
using System.Drawing;
using System.Windows.Forms;

namespace MS2133Studio
{
    // Keep RichEdit selection, accessibility and clipboard support inside a clipped, custom-scrolled view.
    internal sealed class StudioReport : RichTextBox
    {
        public StudioReport()
        {
            Multiline = ReadOnly = ShortcutsEnabled = true;
            WordWrap = true;
            DetectUrls = false;
            BackColor = Theme.BgInput;
            ForeColor = Theme.TextSecondary;
            BorderStyle = BorderStyle.None;
            ScrollBars = RichTextBoxScrollBars.None;
            Font = Theme.FontMono;
        }

        internal ReportViewport Viewport { get; set; }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Viewport == null) { base.OnMouseWheel(e); return; }
            Viewport.Wheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Viewport != null && !e.Shift && Viewport.Navigate(e.KeyData))
            {
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        public new void ScrollToCaret()
        {
            if (Viewport != null) Viewport.RevealCaret();
            else base.ScrollToCaret();
        }
    }

    internal sealed class ReportViewport : Panel
    {
        private readonly StudioReport _text;
        private readonly Panel _clip = new Panel { BackColor = Theme.BgInput };
        private readonly ScrollRail _vertical = new ScrollRail();
        private readonly ScrollRail _horizontal = new ScrollRail(true);
        private bool _sizing;
        private int _lineHeight, _width;
        private bool _followEnd;

        public ReportViewport(StudioReport text)
        {
            _text = text;
            _text.Viewport = this;
            DoubleBuffered = ResizeRedraw = true;
            BackColor = Theme.BgInput;
            _clip.Controls.Add(text);
            Controls.AddRange(new Control[] { _clip, _vertical, _horizontal });
            _vertical.Scrolled += delegate { _text.Top = -_vertical.Offset; };
            _horizontal.Scrolled += delegate { _text.Left = -_horizontal.Offset; };
            _vertical.MouseWheel += delegate(object sender, MouseEventArgs e) { Wheel(e); };
            _horizontal.MouseWheel += delegate(object sender, MouseEventArgs e) { Wheel(e); };
            _text.TextChanged += delegate
            {
                _followEnd = false;
                _width = 0;
                _vertical.Offset = _horizontal.Offset = 0;
                MeasureContent();
            };
            _text.FontChanged += delegate { _width = 0; MeasureContent(); };
            _text.VisibleChanged += delegate { MeasureContent(); };
            _text.HandleCreated += delegate { MeasureContent(); };
            _text.SelectionChanged += delegate
            {
                if (_text.Focused && _text.SelectionLength == 0) RevealCaret();
            };
            _text.GotFocus += delegate { Invalidate(); };
            _text.LostFocus += delegate { Invalidate(); };
            _text.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                int y = e.Y - _vertical.Offset;
                if (y < 0) _vertical.Offset -= _lineHeight;
                else if (y > _clip.Height) _vertical.Offset += _lineHeight;
            };
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            MeasureContent();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            FieldArt.Paint(this, e.Graphics, false, ContainsFocus);
        }

        private void MeasureContent()
        {
            if (_sizing || _text == null || IsDisposed || Disposing || Width < Theme.S(36) || Height < Theme.S(36)) return;
            _sizing = true;
            try
            {
                int pad = Theme.S(12), rail = Theme.S(12);
                int w = Width - pad - rail - Theme.S(3);
                _lineHeight = _text.Font.Height;
                if (!_text.WordWrap && _width == 0)
                {
                    foreach (string line in _text.Lines)
                        _width = Math.Max(_width, TextRenderer.MeasureText(line, _text.Font, Size.Empty,
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + Theme.S(18));
                }
                int contentWidth = _text.WordWrap ? w : Math.Max(w, _width);
                int h = Height - pad * 2 - (contentWidth > w ? rail : 0);
                _clip.SetBounds(pad, pad, w, h);
                _text.Width = contentWidth;
                int contentHeight = h;
                if (_text.IsHandleCreated && _text.TextLength > 0)
                {
                    int last = _text.TextLength - 1;
                    int dy = _text.GetPositionFromCharIndex(last).Y - _text.GetPositionFromCharIndex(0).Y;
                    contentHeight = Math.Max(h, dy + _lineHeight + Theme.S(6));
                }
                _text.Height = contentHeight;
                _vertical.SetBounds(Width - rail - 2, Theme.S(7), rail, Height - Theme.S(14));
                _horizontal.SetBounds(pad, Height - rail - 2, w, rail);
                _vertical.Configure(contentHeight, h);
                _horizontal.Configure(contentWidth, w);
                if (_followEnd) _vertical.Offset = contentHeight;
                _text.Location = new Point(-_horizontal.Offset, -_vertical.Offset);
            }
            finally { _sizing = false; }
        }

        internal void RevealCaret()
        {
            if (_sizing || !_text.IsHandleCreated) return;
            _followEnd = _text.SelectionStart >= _text.TextLength;
            if (_followEnd) { _vertical.Offset = _text.Height; return; }
            var point = _text.GetPositionFromCharIndex(_text.SelectionStart);
            if (point.Y < _vertical.Offset) _vertical.Offset = point.Y;
            else if (point.Y + _lineHeight > _vertical.Offset + _clip.Height)
                _vertical.Offset = point.Y + _lineHeight - _clip.Height;
            if (point.X < _horizontal.Offset) _horizontal.Offset = point.X;
            else if (point.X > _horizontal.Offset + _clip.Width) _horizontal.Offset = point.X - _clip.Width + Theme.S(12);
        }

        internal void Wheel(MouseEventArgs e)
        {
            _followEnd = false;
            int delta = Math.Sign(e.Delta) * _lineHeight * 3;
            if ((ModifierKeys & Keys.Shift) != 0 && _horizontal.Visible) _horizontal.Offset -= delta;
            else _vertical.Offset -= delta;
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
        }

        internal bool Navigate(Keys key)
        {
            _followEnd = false;
            switch (key)
            {
                case Keys.Down: _vertical.Offset += _lineHeight; break;
                case Keys.Up: _vertical.Offset -= _lineHeight; break;
                case Keys.PageDown: _vertical.Offset += _clip.Height; break;
                case Keys.PageUp: _vertical.Offset -= _clip.Height; break;
                case Keys.Home: _vertical.Offset = 0; break;
                case Keys.End: _vertical.Offset = _text.Height; break;
                default: return false;
            }
            return true;
        }
    }
}
