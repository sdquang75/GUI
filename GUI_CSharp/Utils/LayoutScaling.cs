using System;
using System.Drawing;
using System.Windows.Forms;

namespace GUI.Utils
{
    public static class LayoutScaling
    {
        // Ends the SuspendLayout of a form with AutoScaleMode.Dpi, which is when WinForms scales its controls.
        // Each container is laid out again afterwards: scaling also multiplies auto-sized check boxes, already measured
        // with the larger font, and they would stay too big and cover their neighbours.
        public static void Finish(Form form)
        {
            form.ResumeLayout(false);
            LayoutAll(form);
        }

        // Small or highly scaled screens (1366x768 at 150 %, 1080p at 200 %) are lower than some windows: the window is
        // cut to the screen and `content` (the form itself or a panel in it) scrolls. Back to `fullSize` once that fits.
        public static void FitToScreen(Form form, ScrollableControl content, Size fullSize, Rectangle area)
        {
            if (fullSize.Height > area.Height)
            {
                content.AutoScroll = true;
                // Room for the scroll bar, so it does not bring a horizontal one along
                int width = Math.Min(fullSize.Width + SystemInformation.VerticalScrollBarWidth, area.Width);
                form.Size = new Size(width, area.Height);
            }
            else if (content.AutoScroll)
            {
                content.AutoScrollPosition = Point.Empty;
                content.AutoScroll = false;
                form.Size = fullSize;
            }
            form.Location = new Point(
                Math.Clamp(form.Left, area.Left, Math.Max(area.Left, area.Right - form.Width)),
                Math.Clamp(form.Top, area.Top, Math.Max(area.Top, area.Bottom - form.Height)));
        }

        private static void LayoutAll(Control parent)
        {
            parent.PerformLayout();
            foreach (Control child in parent.Controls)
            {
                if (child.HasChildren) LayoutAll(child);
            }
        }
    }
}
