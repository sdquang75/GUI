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
    ///   they are. Gamma and Black Boost come first and lift part of the shadows above that limit.
    /// - Key: + moves the midtones up (high key), - down (low key). Unlike gamma, which works hardest right above
    ///   black, it leaves the darkest and brightest parts alone.
    /// - Highlights: - eases the bright part down, white included; + brightens it, white stays.
    /// - Shadows: - deepens the dark part, + lifts it. Black stays black.
    /// - Split: + teal shadows with orange highlights, - the other way round. Black, mid-grey and white stay neutral
    ///   and the brightness of the picture hardly changes.
    /// - Fade (0..100): black lifted to a dark grey and the highlights eased down a little, like old film.
    /// </summary>
    public readonly record struct ColorTone(int Temperature, int Tint, int Contrast, int Split = 0, int Fade = 0, int Highlights = 0,
        int Shadows = 0, int Key = 0)
    {
        private const double ShadowEnd = 0.20;
        // At 100 the slope is 1.35 at the center (0.60), at least 0.72 elsewhere: the ramp never runs backwards
        private const double ContrastStrength = 2.8;

        // Channel offsets of Split at 100, times y(1-y)(1-2y). Green takes back the brightness red and blue change.
        // Below 1 the ramp never runs backwards.
        private const double SplitRedBlue = 0.50;
        private const double SplitGreen = 0.10;
        // At 100 mid-grey moves by 0.12 and the slope stays at 0.63 or more
        private const double KeyStrength = 1.9;
        // Shadows reach up to ShadowsTo, highlights down to HighlightsFrom. With these strengths the slope stays at
        // 0.3 or more at 100, also where the two overlap.
        private const double ShadowsTo = 0.60;
        private const double HighlightsFrom = 0.40;
        private const double RangeStrength = 0.70;
        private const double WhiteDrop = 0.14;
        // Output for black and for white at Fade 100
        private const double FadeBlack = 0.12;
        private const double FadeWhite = 0.94;

        public bool IsNeutral => this == default;

        public static ColorTone Create(int temperature, int tint, int contrast, int split, int fade,
            int highlights, int shadows, int key) =>
            new(Math.Clamp(temperature, -100, 100), Math.Clamp(tint, -100, 100), Math.Clamp(contrast, -100, 100),
                Math.Clamp(split, -100, 100), Math.Clamp(fade, 0, 100),
                Math.Clamp(highlights, -100, 100), Math.Clamp(shadows, -100, 100),
                Math.Clamp(key, -100, 100));

        /// <summary>The whole filter for one curve value y 0..1, `gains` from Gains().</summary>
        public (double R, double G, double B) Apply(double y, (double R, double G, double B) gains)
        {
            y = Math.Clamp(y, 0.0, 1.0);
            y += Key / 100.0 * KeyStrength * y * y * (1.0 - y) * (1.0 - y);
            y = Math.Clamp(ApplyContrast(ApplyRanges(y)), 0.0, 1.0);
            double split = Split / 100.0 * y * (1.0 - y) * (1.0 - 2.0 * y);
            return (ApplyFade(y - SplitRedBlue * split) * gains.R,
                    ApplyFade(y + SplitGreen * split) * gains.G,
                    ApplyFade(y + SplitRedBlue * split) * gains.B);
        }

        private double ApplyRanges(double y)
        {
            double result = y;
            if (y < ShadowsTo)
            {
                double u = 1.0 - y / ShadowsTo;
                result += Shadows / 100.0 * RangeStrength * y * u * u;
            }
            if (y > HighlightsFrom)
            {
                double t = (y - HighlightsFrom) / (1.0 - HighlightsFrom);
                double amount = Highlights > 0 ? RangeStrength * (1.0 - y) : WhiteDrop;
                result += Highlights / 100.0 * amount * t * t;
            }
            return result;
        }

        // Black is lifted by a curve that fades out towards white, so the midtones keep most of their contrast
        private double ApplyFade(double y)
        {
            double f = Fade / 100.0;
            return y * (1.0 - (1.0 - FadeWhite) * f) + FadeBlack * f * (1.0 - y) * (1.0 - y);
        }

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
        private double ApplyContrast(double y)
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
