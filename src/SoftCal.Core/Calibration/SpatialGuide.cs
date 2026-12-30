using SoftCal.Core.Measurement;

namespace SoftCal.Core.Calibration;

/// <summary>Black-subtracted RAW green responses as fractions of each zone's own white. No camera RGB-to-XYZ assumption.</summary>
public sealed record SpatialGuide(int[] Codes, double[][] Zones)
{
    public const int Center = 4;

    public bool Reliable()
    {
        if (Codes.Length < 3 || Zones.Length != 9 || Zones.Any(z => z is null || z.Length != Codes.Length) || Codes[0] < 32 || Codes[^1] > 240 ||
            Codes.Zip(Codes.Skip(1)).Any(p => p.Second <= p.First)) return false;
        return Zones.All(z => z.Length == Codes.Length && z.All(v => v is > 0 and < 1)
            && z.Zip(z.Skip(1)).All(p => p.Second > p.First)
            && z.Select((v, i) => Math.Abs(v - Zones[Center][i])).Max() <= .10);
    }

    public bool AgreesWithCenter(Func<double, double> frontLight) =>
        Reliable() && Codes.Select((code, i) => Math.Abs(Zones[Center][i] - frontLight(code))).All(error => error <= .045);

    // Predict the effect of a common drive shift. Use spatial differences, not the rear camera's absolute response.
    // Keep half the weight at the front measurement. The other half is spread across all nine regions.
    public double PredictedError(CalibrationCurves curves, CalibrationTarget target, Func<double, double> frontLight)
    {
        if (!Reliable()) throw new MeasurementException("Unreliable screen survey.");
        var errors = new List<double>();
        var spatial = Zones.Select(z => new ChannelCurve(Codes.Select((code, i) => ((double)code, z[i])), 0)).ToArray();
        foreach (var code in Codes)
        {
            var drive = (curves[0][code] + 2 * curves[1][code] + curves[2][code]) / 4;
            var residual = frontLight(drive) - target.Fraction(code, frontLight);
            var pivot = spatial[Center].Evaluate(drive);
            var slope = (target.Fraction(code + 1, frontLight) - target.Fraction(code - 1, frontLight)) / 2;
            if (!(slope > 0)) throw new MeasurementException("Invalid target slope.");
            errors.Add((residual * residual + spatial.Average(z => Math.Pow(residual + z.Evaluate(drive) - pivot, 2))) / (2 * slope * slope));
        }
        return Math.Sqrt(errors.Average());
    }

    public SpatialChoice Choose(CalibrationCurves proposed, CalibrationTarget target, Func<double, double> frontLight)
    {
        if (target.Tone == ToneTarget.KeepNative || !AgreesWithCenter(frontLight))
            return new(proposed, false, 1, null, null);
        var original = PredictedError(CalibrationCurves.Identity, target, frontLight);
        var best = new SpatialChoice(proposed, true, 1, original, PredictedError(proposed, target, frontLight));
        foreach (var strength in new[] { .85, .70, .55, .40 })
        {
            // Convex combination preserves monotonicity, endpoints and a single GPU LUT.
            double[] Mix(int channel) => [.. proposed[channel].Select((v, i) => i + strength * (v - i))];
            var mixed = new CalibrationCurves(Mix(0), Mix(1), Mix(2), proposed.AnchorCrush);
            var score = PredictedError(mixed, target, frontLight);
            if (score < best.PredictedAfter - .01) best = new(mixed, true, strength, original, score);
        }
        if (best.PredictedAfter > original + .05)
            return new(proposed, false, 1, original, null);
        return best;
    }
}

public sealed record SpatialChoice(CalibrationCurves Curves, bool Used, double Strength, double? PredictedBefore, double? PredictedAfter);
