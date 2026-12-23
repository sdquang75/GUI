using System;
using System.Windows.Forms;

namespace GUI.Utils
{
    /// <summary>
    /// TrackBar whose mouse wheel stops at multiples of 5: from 63 one notch up gives 65 and one down 60, then steps
    /// of 5. Dragging and the arrow keys still reach every value.
    /// </summary>
    public class StepTrackBar : TrackBar
    {
        private const int WheelStep = 5;
        private const int WheelNotch = 120;
        // Touchpads and high-resolution wheels send parts of a notch
        private int _wheelRemainder;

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
