using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GUI.Utils
{
    /// <summary>
    /// TrackBar whose mouse wheel stops at multiples of 5: from 63 one notch up gives 65 and one down 60, then steps
    /// of 5. Dragging and the arrow keys still reach every value. The thumb is green (custom draw, the rest is native).
    /// </summary>
    public class StepTrackBar : TrackBar
    {
        private const int WheelStep = 5;
        private const int WheelNotch = 120;
        // Touchpads and high-resolution wheels send parts of a notch
        private int _wheelRemainder;

        [StructLayout(LayoutKind.Sequential)]
        private struct NMHDR
        {
            public IntPtr HwndFrom;
            public IntPtr IdFrom;
            public int Code;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NMCUSTOMDRAW
        {
            // Nested, not flattened: on x64 the header is padded to 24 bytes
            public NMHDR Header;
            public int DrawStage;
            public IntPtr Hdc;
            public int Left, Top, Right, Bottom;
            public IntPtr ItemSpec;
            public int ItemState;
            public IntPtr ItemParam;
        }

        private const int WM_REFLECT_NOTIFY = 0x2000 + 0x004E;
        private const int NM_CUSTOMDRAW = -12;
        private const int CDDS_PREPAINT = 0x1, CDDS_ITEMPREPAINT = 0x10001;
        private const int CDRF_SKIPDEFAULT = 0x4, CDRF_NOTIFYITEMDRAW = 0x20;
        private const int TBCD_THUMB = 2;
        private const int CDIS_SELECTED = 0x1, CDIS_HOT = 0x40;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_REFLECT_NOTIFY && m.LParam != IntPtr.Zero)
            {
                var draw = Marshal.PtrToStructure<NMCUSTOMDRAW>(m.LParam);
                if (draw.Header.Code == NM_CUSTOMDRAW)
                {
                    if (draw.DrawStage == CDDS_PREPAINT)
                    {
                        m.Result = (IntPtr)CDRF_NOTIFYITEMDRAW;
                        return;
                    }
                    if (draw.DrawStage == CDDS_ITEMPREPAINT && draw.ItemSpec == (IntPtr)TBCD_THUMB)
                    {
                        DrawThumb(draw);
                        m.Result = (IntPtr)CDRF_SKIPDEFAULT;
                        return;
                    }
                }
            }
            base.WndProc(ref m);
        }

        // Same shape as the native one: a bar pointing down at the ticks
        private void DrawThumb(in NMCUSTOMDRAW draw)
        {
            using var g = Graphics.FromHdc(draw.Hdc);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float l = draw.Left, t = draw.Top, r = draw.Right - 1, b = draw.Bottom - 1, tip = (r - l) / 2;
            Color color = !Enabled ? Theme.Disabled
                : (draw.ItemState & (CDIS_SELECTED | CDIS_HOT)) != 0 ? Theme.GreenDark : Theme.Green;
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, new[]
            {
                new PointF(l, t), new PointF(r, t), new PointF(r, b - tip), new PointF(l + tip, b), new PointF(l, b - tip)
            });
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // Handled: neither the built-in scrolling (3 per notch) nor a parent acts on it too
            if (e is HandledMouseEventArgs handled) handled.Handled = true;

            if (Math.Sign(e.Delta) != Math.Sign(_wheelRemainder)) _wheelRemainder = 0;
            _wheelRemainder += e.Delta;
            int notches = _wheelRemainder / WheelNotch;
            if (notches == 0) return;
            _wheelRemainder -= notches * WheelNotch;

            // Next multiple in the scroll direction (floor / ceiling, so negative values work the same way)
            double position = Value / (double)WheelStep;
            double from = notches > 0 ? Math.Floor(position) : Math.Ceiling(position);
            Value = Math.Clamp(((int)from + notches) * WheelStep, Minimum, Maximum);
        }
    }
}
