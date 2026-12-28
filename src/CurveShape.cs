using System;

namespace KKS.LegSqueeze
{
    // Stable card bits, in the same order as CurveLab's guided parameters.
    internal static class CurveShape
    {
        internal const int Share = 1, TopRange = 2, BottomRange = 4, TopPeak = 8,
            BottomPeak = 16, TopRise = 32, BottomRise = 64, All = 127;

        private static double Limit(double x, double lo, double hi) => Math.Min(hi, Math.Max(lo, x));
        private static float Rounded(double x, int digits) =>
            (float)Math.Round(x, digits, MidpointRounding.AwayFromZero);

        // Work on a copy. Never bake generated values into the card during rendering.
        internal static LegSqueezeSettings Resolve(LegSqueezeSettings input)
        {
            var s = input.Clone();
            if (s.AutoShape == 0)
            {
                Mix(ref s.Reach, ref s.LowerReach, s.Gravity);
                Mix(ref s.PeakDist, ref s.LowerPeakDist, s.Gravity);
                Mix(ref s.Rise, ref s.LowerRise, s.Gravity);
                return s;
            }

            double width = Math.Sqrt(s.BandWidth / 0.10);
            double depth = Math.Sqrt(s.DepthPct / 10.0);
            double size = Limit(0.38 + 0.34 * width + 0.28 * depth, 0.60, 1.65);
            double tension = Limit(0.42 * (depth - 1) + 0.32 * (1 - width)
                + 0.5 * (s.EdgePress / 0.95 - 1), -0.65, 0.7);
            double top = ResolveSide(s, -1, size, tension, ref s.Reach, ref s.PeakDist, ref s.Rise);
            double bottom = ResolveSide(s, 1, size, tension, ref s.LowerReach, ref s.LowerPeakDist, ref s.LowerRise);
            if ((s.AutoShape & Share) != 0)
            {
                double lower = 0.5 + 0.04 * s.Gravity;
                top *= 1 - lower;
                bottom *= lower;
                s.LowerShare = !s.LowerBulgeEnabled ? 0 : !s.UpperBulgeEnabled ? 100 :
                    Rounded(100 * bottom / (top + bottom), 0);
            }
            return s;
        }

        private static double ResolveSide(LegSqueezeSettings s, int dir, double size, double tension,
            ref float reach, ref float peak, ref float rise)
        {
            double available = Math.Max(0, (dir < 0 ? s.BandCenter : 1.0 - s.BandCenter) - s.BandWidth / 2);
            double bias = dir * s.Gravity;
            double length = Limit(size * (0.179 + 0.031 * bias), 0.06, 0.40);
            if ((s.AutoShape & (dir < 0 ? TopRange : BottomRange)) != 0)
                reach = Rounded(Limit(Math.Min(available, length), 0.06, 0.40), 3);
            double span = Math.Min(available, reach);
            if ((s.AutoShape & (dir < 0 ? TopPeak : BottomPeak)) != 0)
                peak = Rounded(Limit(span * (0.255 + 0.079 * bias - 0.035 * tension),
                    0.004, Math.Min(0.14, reach * 0.72)), 3);
            if ((s.AutoShape & (dir < 0 ? TopRise : BottomRise)) != 0)
                rise = Rounded(Limit(3 - bias + tension, 2, 8), 1);
            return Limit(span / length, 0, 1);
        }

        private static void Mix(ref float top, ref float bottom, float gravity)
        {
            float mean = (top + bottom) * 0.5f;
            float offset = (bottom - top) * 0.5f * gravity;
            top = mean - offset;
            bottom = mean + offset;
        }
    }
}
