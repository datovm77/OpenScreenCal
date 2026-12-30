using SoftCal.Core.Analysis;
using SoftCal.Core.Measurement;

namespace SoftCal.Core.Calibration;

/// <summary>RMS error of the measured response in equivalent input codes at fixed light fractions.</summary>
public static class TrialQuality
{
    public static double Error(DisplayMeasurement measurement, DisplayMeasurement baseline, CalibrationTarget target)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(target);
        static ChannelCurve Tone(DisplayMeasurement m) =>
            new(DisplayAnalysis.ChannelResponse(m.GrayTree).Select(p => (p.Code, p.Fraction)), 0);
        var native = Tone(baseline);
        var curves = target.NeutralGrays ? ChannelCurve.Measured(measurement) : [Tone(measurement)];
        var errors = new List<double>();
        foreach (var level in new[] { .5, .25, .125, .0625, .03125 })
        {
            var aim = target.Tone switch
            {
                ToneTarget.KeepNative => native.Inverse(level),
                ToneTarget.Srgb => 255 * ToneCurves.SrgbCurve.Instance.ToEncoded(level),
                _ => 255 * Math.Pow(level, 1 / target.Gamma),
            };
            foreach (var curve in curves) errors.Add(Math.Pow(curve.Inverse(level) - aim, 2));
        }
        var error = Math.Sqrt(errors.Average());
        return double.IsFinite(error) ? error : throw new MeasurementException("Invalid gray response.");
    }

    public static bool Better(double previous, double trial) =>
        double.IsFinite(trial) && trial >= 0 && trial + .05 < previous;

    public static CalibrationCurves Dampen(CalibrationCurves current, CalibrationCurves proposed)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(proposed);
        double[] Channel(int c) => [.. current[c].Zip(proposed[c], (a, b) => .25 * a + .75 * b)];
        return new CalibrationCurves(Channel(0), Channel(1), Channel(2), current.AnchorCrush);
    }
}
