using System;

namespace GUI.Engine
{
    /// <summary>
    /// Color filter on top of gamma / Black Boost, each value -100..100 with 0 = off. Everything here is per channel
    /// (a gamma ramp cannot mix channels), so hue shifts of a single color are not possible.
    /// - Temperature: + warm (less blue), - cool (less red).
    /// - Tint: + magenta (less green), - green (less red and blue).
    /// - Contrast: + steeper midtones, - flatter midtones. Black and white stay where they are.
    /// </summary>
    public readonly record struct ColorTone(int Temperature, int Tint, int Contrast)
    {
        // S-curve share at 100. The slope stays between 0.3 and 1.7, so the ramp never runs backwards.
        private const double MaxContrastBlend = 0.70;

        public bool IsNeutral => Temperature == 0 && Tint == 0 && Contrast == 0;

        public static ColorTone Create(int temperature, int tint, int contrast) =>
            new(Math.Clamp(temperature, -100, 100), Math.Clamp(tint, -100, 100), Math.Clamp(contrast, -100, 100));

        /// <summary>Channel gains 0..1. The strongest channel is always exactly 1: channels are only lowered, never
        /// raised, so highlights do not clip.</summary>
        public (double R, double G, double B) Gains()
        {
            double warm = Math.Max(0, Temperature) / 100.0, cool = Math.Max(0, -Temperature) / 100.0;
            double magenta = Math.Max(0, Tint) / 100.0, green = Math.Max(0, -Tint) / 100.0;

            double r = (1.0 - 0.25 * cool) * (1.0 - 0.15 * green);
            double g = (1.0 - 0.10 * warm - 0.08 * cool) * (1.0 - 0.15 * magenta);
            double b = (1.0 - 0.28 * warm) * (1.0 - 0.15 * green);
            double max = Math.Max(r, Math.Max(g, b));
            return (r / max, g / max, b / max);
        }

        /// <summary>Contrast S-curve around mid-grey for y 0..1 (before the gains).</summary>
        public double ApplyContrast(double y)
        {
            if (Contrast == 0) return y;
            y = Math.Clamp(y, 0.0, 1.0);
            double s = y * y * (3.0 - 2.0 * y);
            return y + Contrast / 100.0 * MaxContrastBlend * (s - y);
        }
    }
}
