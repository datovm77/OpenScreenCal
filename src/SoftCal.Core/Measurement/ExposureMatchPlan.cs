using System.Diagnostics;
using SoftCal.Core.Color;

namespace SoftCal.Core.Measurement;

/// <summary>For handsets with verified manual shutter and fixed gain. Match sensor codes, not YUV ratios.
/// A uniform patch at k times the reference exposure matches at 1/k of its light. Cross-check on a second
/// exposure pair before trusting the ISP. Fractions include the panel black floor.</summary>
public sealed class ExposureMatchPlan(MeasurementRig rig, QuickPlanOptions options, double period)
{
    private readonly ReadPolicy _read = new() { Frames = 6, SettleMarginSeconds = .05, MaxClippedFraction = 1 };
    private readonly List<Reading> _samples = [];
    private readonly Stopwatch _watch = new();
    private readonly List<PhaseTiming> _phases = [];
    private static SolidPatch Gray(int code) => new(DeviceRgb.Gray((byte)code));
    private static SolidPatch Patch(int channel, int code) =>
        channel == 3 ? Gray(code) : new SolidPatch(DeviceRgb.Primary(channel, (byte)code));

    private async Task Expose(double t, CancellationToken token)
    {
        var set = await rig.SetExposureAsync(t, token).ConfigureAwait(false);
        if (set.ActualSeconds is not > 0 || Math.Abs(set.ActualSeconds.Value / t - 1) > .01)
            throw new MeasurementException("The camera cannot reproduce the requested exposure ratio.");
    }

    private async Task<Reading> Read(PatchSpec patch, CancellationToken token)
    {
        var sample = await rig.ReadAsync(patch, _read, token).ConfigureAwait(false);
        _samples.Add(sample);
        return sample;
    }

    private void Done(string phase)
    {
        _phases.Add(new PhaseTiming(phase, _watch.Elapsed.TotalSeconds));
        _watch.Restart();
    }

    private async Task<NullResult> Match(Reading reference, int channel, double fraction, CancellationToken token)
    {
        var target = reference.Channel(channel);
        if (!(target > 22 && target < 238) || reference.MaxClippedFraction > .001 ||
            Math.Abs(reference.ExposureSeconds / rig.ExposureSeconds / fraction - 1) > .01)
            throw new MeasurementException("The reference signal or exposure ratio is outside the usable range.");

        var guess = MidpointTree.Guess(fraction);
        var delta = Math.Max(5, Math.Round(guess * .065));
        var points = new SortedDictionary<int, Reading>();
        async Task Probe(int code)
        {
            if (!points.ContainsKey(code)) points[code] = await Read(Patch(channel, code), token).ConfigureAwait(false);
        }
        await Probe((int)Math.Round(guess - delta)).ConfigureAwait(false);
        await Probe((int)Math.Round(guess + delta)).ConfigureAwait(false);
        var channels = channel == 3 ? new[] { 0, 1, 2, 3 } : [channel];
        // Expand only as far as needed, then reduce the bracket around the measured crossing.
        for (var iteration = 0; iteration < 8; iteration++)
        {
            var low = points.First();
            var high = points.Last();
            var below = channels.Any(c => low.Value.Channel(c) >= reference.Channel(c));
            var above = channels.Any(c => high.Value.Channel(c) <= reference.Channel(c));
            if (!below && !above) break;
            var next = below ? Math.Max(1, low.Key - (int)delta) : Math.Min(254, high.Key + (int)delta);
            if (points.ContainsKey(next)) break;
            await Probe(next).ConfigureAwait(false);
        }
        (double Code, double Error, int Low, int High) Crossing(int c)
        {
            var aim = reference.Channel(c);
            var left = points.LastOrDefault(p => p.Value.Channel(c) <= aim);
            var right = points.FirstOrDefault(p => p.Value.Channel(c) > aim);
            if (left.Value is null || right.Value is null || left.Key >= right.Key)
                throw new MeasurementException($"No stable exposure match for {fraction:P1}, channel {c}.");
            var lo = left.Value.Channel(c);
            var hi = right.Value.Channel(c);
            var x = (aim - lo) / (hi - lo);
            var span = right.Key - left.Key;
            var uncertainty = span * NullMath.InterpolationError(x, lo, hi, reference.ChannelError(c),
                left.Value.ChannelError(c), right.Value.ChannelError(c));
            return (left.Key + span * x, uncertainty, left.Key, right.Key);
        }

        var center = Crossing(channel).Code;
        await Probe(Math.Clamp((int)Math.Floor(center) - 2, 1, 253)).ConfigureAwait(false);
        await Probe(Math.Clamp((int)Math.Ceiling(center) + 2, 2, 254)).ConfigureAwait(false);
        var corrected = Crossing(channel);
        if (Math.Abs(center - corrected.Code) > 3 || corrected.High - corrected.Low > 7)
            throw new MeasurementException("Unstable response near the exposure match.");
        var results = channels.Select(Crossing).ToArray();
        if (results.Any(p => !(p.Error < 1.2) || p.High - p.Low > 18 ||
            points[p.High].MaxClippedFraction > .001 || points[p.Low].MaxClippedFraction > .001))
            throw new MeasurementException("Exposure match is clipped or too uncertain.");
        var codes = channel == 3 ? new Vec3(results[0].Code, results[1].Code, results[2].Code) : Vec3.One * double.NaN;
        var errors = channel == 3 ? new Vec3(results[0].Error, results[1].Error, results[2].Error) : Vec3.One * double.NaN;
        var repeat = new NullRepeat(corrected.Low, corrected.Code, reference.Mean, points[corrected.Low].Mean,
            points[corrected.High].Mean, codes, errors) { UpperCode = corrected.High };
        return new NullResult($"Exposure {fraction:P2}", reference.Patch, channel, rig.ExposureSeconds, corrected.Low,
            corrected.Code, double.NaN, corrected.Error, [repeat], points.Count) { ReferenceSeconds = reference.ExposureSeconds };
    }

    public async Task<DisplayMeasurement> RunAsync(IProgress<string> progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _samples.Clear();
        _phases.Clear();
        _watch.Restart();
        var total = options.ContentCheck ? 6 : 5;
        void Stage(string name) => options.Stage?.Invoke(_phases.Count + 1, total, name);
        ContentResponse? content = null;
        if (options.ContentCheck)
        {
            Stage("Stability");
            await Expose(2 * period, token).ConfigureAwait(false);
            async Task<double[]> Surround(DeviceRgb surrounding)
            {
                var p = Gray(160) with { Layout = new PatchLayout(.5, .5, .75, surrounding) };
                var a = await Read(p, token).ConfigureAwait(false);
                var b = await Read(p, token).ConfigureAwait(false);
                return [a.Channel(3), b.Channel(3)];
            }
            content = new ContentResponse(await Surround(DeviceRgb.White).ConfigureAwait(false),
                await Surround(DeviceRgb.Black).ConfigureAwait(false), rig.ExposureSeconds, rig.Instrument.Capabilities.OutputIsLinear);
            if (content.ChangesWithContent) throw new MeasurementException("Picture-dependent brightness detected.");
            Done("content check");
        }

        Stage("Pattern");
        await Expose(period, token).ConfigureAwait(false);
        var white = await Read(Gray(255), token).ConfigureAwait(false);
        var black = await Read(Gray(0), token).ConfigureAwait(false);
        if (white.Mean.Min < 38 || white.Mean.Max > 232 || white.MaxClippedFraction > .001)
            throw new MeasurementException("No usable full-refresh white reference. Adjust brightness or use the rear camera.");
        await Expose(2 * period, token).ConfigureAwait(false);
        foreach (var geometry in new[] { HalftoneGeometry.HorizontalLines, HalftoneGeometry.VerticalLines, HalftoneGeometry.Checkerboard })
        {
            var pattern = await Read(new HalftonePatch(DeviceRgb.White, DeviceRgb.Black, geometry), token).ConfigureAwait(false);
            progress.Report($"Check {geometry}: {pattern.Channel(3):F2}, one-refresh white {white.Channel(3):F2} (sensor codes)");
        }
        var white2 = await Read(Gray(255), token).ConfigureAwait(false);
        Done("pattern check");

        Stage("Gray scale");
        var tree = new List<TreeLevel>();
        for (var level = 1; level <= 5; level++)
        {
            var factor = 1 << level;
            if (level != 1) await Expose(period * factor, token).ConfigureAwait(false);
            var match = await Match(white, 3, 1.0 / factor, token).ConfigureAwait(false);
            var fraction = white.ExposureSeconds / match.ExposureSeconds;
            if (tree.Count != 0 && match.MatchedCode >= tree[^1].Null.MatchedCode)
                throw new MeasurementException("Non-monotone gray response.");
            tree.Add(new TreeLevel(level, fraction, 255, 1, match));
            progress.Report($"1/{factor} exposure match {match.MatchedCode:F2} ± {match.MatchedCodeStdError:F2}");
            if (level is 2 or 3)
            {
                var check = await Match(white2, 3, 2.0 / factor, token).ConfigureAwait(false);
                var prior = tree[^2].Null;
                progress.Report($"Independent 1/{factor / 2}: {check.MatchedCode:F2} vs {prior.MatchedCode:F2}");
                if ((check.MatchedCodePerChannel - prior.MatchedCodePerChannel).Map(Math.Abs).Max > 3)
                    throw new MeasurementException("Exposure pairs disagree. The camera or display changed.");
            }
        }
        Done("tone curve");

        Stage("Shadows");
        async Task<List<StepReading>> Steps(int[] levels)
        {
            var steps = new List<StepReading>();
            foreach (var level in levels)
            {
                var r = await Read(Gray(level), token).ConfigureAwait(false);
                steps.Add(new StepReading(level, r.Mean, r.StdError, r.ExposureSeconds));
            }
            return steps;
        }
        var deep = await Read(Gray(0), token).ConfigureAwait(false);
        var shadows = await Steps([0, 4, 8, 12, 16, 24, 32]).ConfigureAwait(false);
        Done("shadows");

        Stage("RGB");
        var primary = new List<Reading>();
        await Expose(period, token).ConfigureAwait(false);
        for (var c = 0; c < 3; c++) primary.Add(await Read(Patch(c, 255), token).ConfigureAwait(false));
        await Expose(2 * period, token).ConfigureAwait(false);
        var halves = new List<NullResult>();
        for (var c = 0; c < 3; c++) halves.Add(await Match(primary[c], c, .5, token).ConfigureAwait(false));
        Done("gray balance");

        Stage("Highlights");
        await Expose(period, token).ConfigureAwait(false);
        var highlights = await Steps([235, 245, 249, 252, 255]).ConfigureAwait(false);
        var drift = (highlights[^1].Mean - white.Mean).Map(Math.Abs).Max;
        progress.Report($"White reference drift {drift:F2} sensor codes");
        if (drift > 3) throw new MeasurementException("White drifted during measurement. Reposition the phone.");
        Done("highlights");
        return new DisplayMeasurement(HalftoneGeometry.HorizontalLines, tree, halves, null, shadows, highlights,
            white, deep, black, [.. _phases], content, rig.Instrument.Capabilities.OutputIsLinear)
            { ExposureSamples = [.. _samples] };
    }
}
