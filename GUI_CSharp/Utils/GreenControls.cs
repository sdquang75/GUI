using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GUI.Utils
{
    // The standard controls in the app's green. Windows draws checked boxes, slider thumbs, selections and the default
    // button in its own blue and offers no setting for it, so those parts are painted here.

    public static class Theme
    {
        public static readonly Color Green = Color.FromArgb(22, 163, 74);
        public static readonly Color GreenDark = Color.FromArgb(21, 128, 61);
        public static readonly Color GreenLight = Color.FromArgb(220, 252, 231);
        public static readonly Color Border = Color.FromArgb(190, 190, 190);
        public static readonly Color Disabled = Color.FromArgb(204, 204, 204);

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class GreenCheckBox : CheckBox
    {
        private bool _hover;

        protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); // text and focus cue; the box is painted over
            var g = e.Graphics;
            int size = CheckBoxRenderer.GetGlyphSize(g, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal).Width;
            int y = (Height - size) / 2;
            using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, 0, y - 1, size + 1, size + 2);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color accent = !Enabled ? Theme.Disabled : _hover ? Theme.GreenDark : Theme.Green;
            using var path = Theme.RoundRect(new RectangleF(0.5f, y + 0.5f, size - 1.5f, size - 1.5f), size / 6f);
            using (var fill = new SolidBrush(Checked ? accent : Enabled ? Color.White : BackColor)) g.FillPath(fill, path);
            Color edge = Checked || (_hover && Enabled) ? accent : Enabled ? Color.FromArgb(110, 110, 110) : Theme.Disabled;
            using (var pen = new Pen(edge)) g.DrawPath(pen, path);
            if (Checked)
            {
                using var tick = new Pen(Color.White, size / 8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(tick, new[]
                {
                    new PointF(size * 0.24f, y + size * 0.50f),
                    new PointF(size * 0.42f, y + size * 0.68f),
                    new PointF(size * 0.74f, y + size * 0.32f)
                });
            }
        }
    }

    public class GreenButton : Button
    {
        private bool _hover;
        private bool _down;

        protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; base.OnMouseUp(e); Invalidate(); }
        // A click that opened a dialog or disabled the button gets no mouse-up / leave
        protected override void OnMouseCaptureChanged(EventArgs e) { _down = false; base.OnMouseCaptureChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = _down = false; base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? SystemColors.Control);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool active = Enabled && (IsDefault || Focused || _hover);
            Color fill = !Enabled ? Color.FromArgb(244, 244, 244) : _hover ? Theme.GreenLight : Color.White;
            Color edge = !Enabled ? Theme.Disabled : _down ? Theme.GreenDark : active ? Theme.Green : Theme.Border;
            using (var path = Theme.RoundRect(new RectangleF(1, 1, Width - 3, Height - 3), 3.5f))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(edge, _down ? 1.6f : 1f)) g.DrawPath(pen, path);
            }

            g.SmoothingMode = SmoothingMode.Default;
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? SystemColors.ControlText : SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4));
        }
    }

    public class GreenComboBox : ComboBox
    {
        private const int WM_PAINT = 0x000F;
        private bool _hover;

        /// <summary>Text color of a list item (null = the normal one).</summary>
        public Func<string, Color?>? ItemColor { get; set; }

        public GreenComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat; // no themed frame, whose fade animation would paint blue over ours
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool inBox = (e.State & DrawItemState.ComboBoxEdit) != 0; // the closed box itself, not the list
            bool selected = !inBox && (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? Theme.Green : Enabled ? Color.White : SystemColors.Control))
                e.Graphics.FillRectangle(back, e.Bounds);

            if (e.Index >= 0 && e.Index < Items.Count)
            {
                string text = GetItemText(Items[e.Index]) ?? "";
                Color color = selected ? Color.White : !Enabled ? SystemColors.GrayText : ItemColor?.Invoke(text) ?? SystemColors.WindowText;
                TextRenderer.DrawText(e.Graphics, text, e.Font ?? Font, e.Bounds, color,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            base.OnDrawItem(e);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WM_PAINT) return;

            // Frame and arrow over what the flat style painted
            using var g = Graphics.FromHwnd(Handle);
            int arrowW = SystemInformation.HorizontalScrollBarArrowWidth;
            Color back = Enabled ? Color.White : SystemColors.Control;
            using (var brush = new SolidBrush(back)) g.FillRectangle(brush, Width - arrowW - 1, 1, arrowW, Height - 2);
            bool active = Enabled && (Focused || _hover || DroppedDown);
            using (var pen = new Pen(!Enabled ? Theme.Disabled : active ? Theme.Green : Theme.Border))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = arrowW / 17f, cx = Width - 1 - arrowW / 2f, cy = Height / 2f;
            using var arrow = new Pen(!Enabled ? Theme.Disabled : active ? Theme.Green : Color.FromArgb(90, 90, 90), 1.3f * s);
            g.DrawLines(arrow, new[] { new PointF(cx - 4 * s, cy - 2 * s), new PointF(cx, cy + 2 * s), new PointF(cx + 4 * s, cy - 2 * s) });
        }
    }

    public class GreenListBox : ListBox
    {
        public GreenListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            ItemHeight = Font.Height;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? Theme.Green : BackColor)) e.Graphics.FillRectangle(back, e.Bounds);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, e.Bounds, selected ? Color.White : ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Large-icon list whose selected tile is green.</summary>
    public class GreenTileList : ListView
    {
        public GreenTileList()
        {
            OwnerDraw = true;
            DoubleBuffered = true;
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            var g = e.Graphics;
            Rectangle icon = e.Item.GetBounds(ItemBoundsPortion.Icon);
            // The label is measured to the exact text width; the whole tile width keeps short names from being cut
            Rectangle label = e.Item.GetBounds(ItemBoundsPortion.Label);
            label = new Rectangle(e.Bounds.X, label.Y, e.Bounds.Width, label.Height);
            if (e.Item.Selected)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = Rectangle.Union(icon, label);
                using var path = Theme.RoundRect(new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), 4);
                using (var back = new SolidBrush(Theme.GreenLight)) g.FillPath(back, path);
                using (var pen = new Pen(Theme.Green)) g.DrawPath(pen, path);
                g.SmoothingMode = SmoothingMode.Default;
            }

            var images = LargeImageList;
            int index = e.Item.ImageIndex >= 0 ? e.Item.ImageIndex : images?.Images.IndexOfKey(e.Item.ImageKey) ?? -1;
            if (images != null && index >= 0 && index < images.Images.Count)
            {
                images.Draw(g, icon.X + (icon.Width - images.ImageSize.Width) / 2, icon.Y + (icon.Height - images.ImageSize.Height) / 2, index);
            }
            TextRenderer.DrawText(g, e.Item.Text, Font, label, e.Item.Selected ? Theme.GreenDark : ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Menu highlight of the tray menu.</summary>
    public class GreenMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Theme.GreenLight;
        public override Color MenuItemSelectedGradientBegin => Theme.GreenLight;
        public override Color MenuItemSelectedGradientEnd => Theme.GreenLight;
        public override Color MenuItemBorder => Theme.Green;
    }
}
