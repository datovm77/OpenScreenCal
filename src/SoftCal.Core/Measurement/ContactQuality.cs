using SoftCal.Core.Instruments;

namespace SoftCal.Core.Measurement;

/// <summary>Contact-only limits in the statistics scale (255 = full scale). A failure is never a calibration.</summary>
public static class ContactQuality
{
    public static List<FrameStats> Filter(IReadOnlyList<FrameStats> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count < 5) throw new MeasurementException("Too few sensor frames.");
        static double Median(IEnumerable<double> values)
        {
            var ordered = values.Order().ToArray();
            return (ordered[ordered.Length / 2] + ordered[(ordered.Length - 1) / 2]) / 2;
        }

        static Func<FrameStats, bool> Inliers(IReadOnlyList<FrameStats> samples, Func<FrameStats, double> value)
        {
            var center = Median(samples.Select(value));
            var mad = Median(samples.Select(f => Math.Abs(value(f) - center)));
            var bound = Math.Max(0.4, mad * 4.45);
            return f => Math.Abs(value(f) - center) <= bound;
        }

        var red = Inliers(frames, f => f.Red.Mean);
        var green = Inliers(frames, f => f.Green.Mean);
        var blue = Inliers(frames, f => f.Blue.Mean);
        return [.. frames.Where(f => red(f) && green(f) && blue(f))];
    }

    public static void CheckPlacement(Reading white, Reading black, Reading gray, Reading repeated, bool linear)
    {
        ArgumentNullException.ThrowIfNull(white);
        ArgumentNullException.ThrowIfNull(black);
        ArgumentNullException.ThrowIfNull(gray);
        ArgumentNullException.ThrowIfNull(repeated);
        for (var i = 0; i < 3; i++)
        {
            var w = white.Mean[i];
            var b = black.Mean[i];
            var g = gray.Mean[i];
            var span = w - b;
            if (!double.IsFinite(span + g + repeated.Mean[i]) || span < 24 || w < 35)
                throw new MeasurementException("Lens blocked or too dark. Align the lens with the circle.");
            if (white.MaxClippedFraction > .001 || w > 245)
                throw new MeasurementException("White is clipped. Reduce brightness or switch camera.");
            if (b > w * (linear ? .04 : .22))
                throw new MeasurementException("High black level. Shield ambient light and check phone screen glow.");
            if (g < b + .06 * span || g > w - .06 * span || Math.Abs(repeated.Mean[i] - g) > Math.Max(.7, .018 * span))
                throw new MeasurementException("Unstable response. Hold still and turn off dynamic contrast.");
        }
    }
}
