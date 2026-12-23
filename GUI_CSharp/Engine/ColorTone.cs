using System;

namespace GUI.Engine
{
    /// <summary>
    /// Color filter on top of gamma / Black Boost, each value -100..100 with 0 = off. Everything here is per channel
    /// (a gamma ramp cannot mix channels), so hue shifts of a single color are not possible.
    /// - Temperature: + warm (less blue), - cool (less red). Follows the color of daylight, about 5250 K to 8500 K at
    ///   the ends, so grey turns warmer or cooler without a yellow-green or cyan cast.
    /// - Tint: + magenta (less green), - green (less red and blue).
    /// - Contrast: + steeper midtones, - flatter midtones. Black, white and the shadows (below ShadowEnd) stay where
    ///   they are, so it does not work against Black Boost.
    /// </summary>
    public readonly record struct ColorTone(int Temperature, int Tint, int Contrast)
    {
        private const double ShadowEnd = 0.20;
        // At 100 the slope is 1.35 at the center (0.60), at least 0.72 elsewhere: the ramp never runs backwards
        private const double ContrastStrength = 2.8;

        public bool IsNeutral => Temperature == 0 && Tint == 0 && Contrast == 0;

        public static ColorTone Create(int temperature, int tint, int contrast) =>
            new(Math.Clamp(temperature, -100, 100), Math.Clamp(tint, -100, 100), Math.Clamp(contrast, -100, 100));

        /// <summary>Channel gains 0..1. The strongest channel is always exactly 1: channels are only lowered, never
        /// raised, so highlights do not clip.</summary>
        public (double R, double G, double B) Gains()
        {
            double warm = Math.Max(0, Temperature) / 100.0, cool = Math.Max(0, -Temperature) / 100.0;
            double magenta = Math.Max(0, Tint) / 100.0, green = Math.Max(0, -Tint) / 100.0;

            // Temperature: ratios of the Planckian locus relative to 6500 K, for gamma 2.2 encoded values. Green has to
            // drop 0.41x as much as blue when warming and 0.64x as much as red when cooling.
            double r = (1.0 - 0.145 * cool) * (1.0 - 0.08 * green);
            double g = (1.0 - 0.061 * warm - 0.093 * cool) * (1.0 - 0.08 * magenta);
            double b = (1.0 - 0.15 * warm) * (1.0 - 0.08 * green);
            double max = Math.Max(r, Math.Max(g, b));
            return (r / max, g / max, b / max);
        }

        /// <summary>Contrast S-curve above the shadows for y 0..1 (before the gains).</summary>
        public double ApplyContrast(double y)
        {
            if (Contrast == 0) return y;
            y = Math.Clamp(y, 0.0, 1.0);
            if (y <= ShadowEnd) return y;
            // Zero with zero slope at both ends, so it joins the untouched shadows and white smoothly
            double u = (y - ShadowEnd) / (1.0 - ShadowEnd);
            double bend = u * u * (1.0 - u) * (1.0 - u) * (2.0 * u - 1.0);
            return y + Contrast / 100.0 * ContrastStrength * (1.0 - ShadowEnd) * bend;
        }
    }
}
