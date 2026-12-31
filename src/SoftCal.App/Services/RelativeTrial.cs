using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Languages;

namespace SoftCal.App.Services;

/// <summary>Rear RAW, Gamma 2.2. Compare exact application pixels to the measured desktop path.
/// No device access outside the guarded measurement scope. Never install the optical model as a profile.</summary>
internal sealed partial class RelativeTrial(MeasurementRig rig, IProgress<string> progress, ContactGuide guide)
{
    private static DeviceRgb G(int k) => DeviceRgb.Gray(checked((byte)k));
    private static readonly int[] Grays = [30, 34, 42, 52, 53, 64, 96, 128, 160, 208, 240];
    private static readonly DeviceRgb[] Primaries = [.. Enumerable.Range(0, 3).SelectMany(c =>
        new[] { DeviceRgb.Primary(c, 128), DeviceRgb.Primary(c, 255) })];
    private static readonly DeviceRgb[] Reference = [.. Grays.Select(G), .. Primaries];
    private static readonly DeviceRgb[] Targets =
    [
        G(29), G(31), G(33), G(37), G(41), G(44), G(47), G(49), G(50),
        new(31,22,37), new(31,47,26), new(41,32,47), new(41,57,36), new(50,41,56), new(50,66,45),
        G(18), G(56), new(40,41,41), new(41,40,41), new(41,41,40),
        new(31,39,25), new(46,34,42), new(39,49,55), new(52,63,37), new(48,32,56), new(24,48,41)
    ];
    private static readonly ReadPolicy Policy = new() { Frames = 6, SettleMarginSeconds = .065, MaxClippedFraction = 1, TimeoutSeconds = 8 };
    private static bool Zh => Texts.Language.Code == "zh-Hans";
    private static double Peak(Vec3 v) => v.Map(Math.Abs).Max;
    private static Vec3 Decode(Vec3 x) => x.Map(t => 255 * Math.Pow(Math.Max(0, t), 1 / 2.2));
    private static double Energy(IEnumerable<Vec3> rows) => Math.Sqrt(rows.Average(v => v.Dot(v) / 3));
    private static Vec3 Span(Vec3 v) => v - Vec3.One * (v.Sum / 3);
    internal sealed record Batch(double[] Time, Vec3[] Values, Vec3 White);
    private int _epoch;
    internal Action<string, object>? Archive { get; init; }
    internal double? RefreshRate { get; init; }
    private int _serial;
    private int _shots;
    private double _exposure;
    private Matrix3 _unmix;
    private Batch? _baseline;
    private double[][] _training = [];

    private async Task<Batch> Read(DeviceRgb[] colors, bool reverse, RelativeRgb? model, CancellationToken token, bool sham = false, PatchSpec[]? exact=null)
    {
        if(exact!=null && (exact.Length!=colors.Length || sham || model!=null))throw new ArgumentException(nameof(exact));
        var policy=exact==null?Policy:Policy with {SettleMarginSeconds=.145};
        async Task<Reading> Take(PatchSpec patch)
        {
            var v = await rig.ReadAsync(patch, policy, token).ConfigureAwait(false);
            if (v.ExposureEpoch != _epoch || v.Frames < 6 || !double.IsFinite(v.Mean.Sum + v.StdError.Sum) ||
                v.Mean.Max > 241 || v.StdError.Max > Math.Max(.05, v.Mean.Max * .0025) ||
                (v.Mean.Max > 100 && v.MaxClippedFraction > .001))
                throw new MeasurementException("V10: unstable or clipped RAW reading.");
            _shots++;
            return v;
        }

        var b0 = await Take(new SolidPatch(G(0)));
        var w0 = await Take(new SolidPatch(G(255)));
        var readings = new Reading[colors.Length];
        for (int n = 0; n < colors.Length; n++)
        {
            int i = reverse ? colors.Length - n - 1 : n;
            var color = colors[i];
            readings[i] = await Take(exact!=null ? exact[i] : sham ? new RgbCellPatch(Enumerable.Repeat(color, 16).ToArray()) :
                model is null ? new SolidPatch(color) : new RgbCellPatch(model.Pixels(color, reverse)));
        }
        var w1 = await Take(new SolidPatch(G(255)));
        var b1 = await Take(new SolidPatch(G(0)));
        var white = (w0.Mean + w1.Mean - b0.Mean - b1.Mean) * .5;
        if (white.Min < 24 || Peak((w1.Mean - w0.Mean).DivideBy(white)) > .01)
            throw new MeasurementException("V10: unstable white.");
        static double T(Reading v) => (v.FirstFrameSeconds + v.LastFrameSeconds) * .5;
        static Vec3 At(Reading l, Reading r, double t) => l.Mean + (r.Mean - l.Mean) * ((t - T(l)) / (T(r) - T(l)));
        var values = readings.Select(v =>
        {
            var black = At(b0, b1, T(v));
            return (v.Mean - black).DivideBy(At(w0, w1, T(v)) - black);
        }).ToArray();
        if (values.Any(x => !double.IsFinite(x.Sum))) throw new MeasurementException("V10: invalid sensor data.");
        var batch = new Batch(readings.Select(T).ToArray(), values, white);
        Archive?.Invoke($"block-{++_serial:D3}", new { batch, colors, reverse, sham, pixels = model != null, b0, w0, readings, w1, b1, _shots });
        return batch;
    }

    private static bool Stable(Batch a, Batch b, double limit)
    {
        var white = b.White.DivideBy(a.White);
        var delta = a.Values.Zip(b.Values, (x,y) => Decode(y) - Decode(x)).Take(Grays.Length).ToArray();
        return Peak(white - Vec3.One) <= .01 && Peak(white / white.Y - Vec3.One) <= .006 &&
            Energy(delta) < limit && delta.Max(Peak) <= .45 &&
            a.Values.Zip(b.Values, (x,y) => Peak(y - x)).Skip(Grays.Length).Max() <= .004;
    }

    private async Task<Batch> Prepare(CancellationToken token)
    {
        if (RefreshRate is > 0 and double hz)
            await rig.SetExposureAsync(Math.Max(1,Math.Round(.030 * hz))/hz,token).ConfigureAwait(false);
        var state = await rig.AutoExposeAsync(new SolidPatch(G(255)), 170, token).ConfigureAwait(false);
        _epoch = state.Epoch;
        _exposure = rig.ExposureSeconds;
        var warm = new List<Batch>();
        for (int i = 0; i < 28; i++)
        {
            guide.Stage(0, i + 1, 28, Zh ? "V10 预热与稳定性" : "V10 stability");
            warm.Add(await Read(Reference, i % 2 == 1, null, token));
            if (Archive != null) progress.Report($"WARM {i+1}/28 · {_shots}");
            if (i >= 21 && Stable(warm[^4], warm[^1], .14) &&
                Enumerable.Range(1, 3).All(k => Stable(warm[^(k+1)], warm[^k], .20))) return warm[^1];
        }
        throw new MeasurementException("V10: no stable baseline.");
    }

    private async Task<(double Gray, double Mixed, double Worst, bool Guard)> Evaluate(
        Matrix3 inverse, RelativeRgb? model, bool sham, CancellationToken token,
        Func<CalibrationCurves, bool>? apply = null, CalibrationCurves? desktop = null,
        MhcTrial? mhc = null)
    {
        var blocks = new Batch[5];
        for (int i = 0; i < 5; i++)
        {
            guide.Stage(0, i + 1, 5, sham ? (Zh ? "V10 零校正" : "V10 control") : (Zh ? "V10 三通道复测" : "V10 RGB"));
            if (Archive != null) progress.Report($"{(mhc != null ? "MHC2" : sham ? "ZERO" : "V10")} {i+1}/5 · {_shots}");
            if (mhc != null)
            {
                token.ThrowIfCancellationRequested();
                mhc.Switch(i%2==1);
                await Task.Delay(1800,token).ConfigureAwait(false);
                mhc.Verify(i%2==1);
                guide.Stage(0,i+1,5,i%2==1?"Windows MHC2":"Windows SDR");
            }
            if (apply != null)
            {
                token.ThrowIfCancellationRequested();
                if (!apply(i % 2 == 1 ? desktop! : CalibrationCurves.Identity))
                    throw new MeasurementException("V10: could not verify desktop curve.");
                await Task.Delay(300,token);
                guide.Stage(0, i + 1, 5, Zh ? "桌面曲线复测" : "Windows curve check");
            }
            blocks[i] = await Read(Targets, i >= 3, i % 2 == 1 ? model : null, token, sham && i % 2 == 1);
            mhc?.Verify(i%2==1);
        }
        var rows = new List<(int Index, Vec3 Before, Vec3 After)>();
        foreach (int j in new[] { 1, 3 })
        {
            var a = blocks[j-1]; var b = blocks[j]; var c = blocks[j+1];
            for (int i = 0; i < Targets.Length; i++)
            {
                double f = (b.Time[i] - a.Time[i]) / (c.Time[i] - a.Time[i]);
                if (f is not (> 0 and < 1)) throw new MeasurementException("V10: invalid timing.");
                var native = a.Values[i] + (c.Values[i] - a.Values[i]) * f;
                var p = Targets[i]; var t = new Vec3(p.R, p.G, p.B);
                rows.Add((i, Decode(inverse * native) - t, Decode(inverse * b.Values[i]) - t));
            }
        }
        var worst = rows.Max(v => (v.After.Map(Math.Abs) - v.Before.Map(Math.Abs)).Max);
        bool guard = worst <= .16 && rows.All(v => Energy([Span(v.After)]) - Energy([Span(v.Before)]) <= .08 &&
            Energy([v.After]) - Energy([v.Before]) <= .12);
        foreach (var turn in rows.Chunk(Targets.Length))
        {
            foreach (var group in turn.GroupBy(v => v.Index < 9 ? 0 : v.Index < 15 ? 1 : v.Index < 17 ? 2 : v.Index < 20 ? 3 : 4))
            {
                var gain = Energy(group.Select(x=>x.Before)) - Energy(group.Select(x=>x.After));
                double margin = group.Key == 0 ? .08 : .06;
                if (sham)
                {
                    if (Math.Abs(gain) >= margin || Energy(group.Select(x=>x.After-x.Before)) > .115 ||
                        group.Any(x=>Peak(x.After-x.Before)>.28)) throw new MeasurementException("V10: unstable control.");
                }
                else
                {
                    guard &= gain > (group.Key < 2 ? margin : 0);
                    if (group.Key < 2)
                    foreach (var k in group.Select(x => Targets[x.Index].R).Distinct())
                    {
                        var remaining = group.Where(x=>Targets[x.Index].R!=k);
                        guard &= Energy(remaining.Select(x=>x.Before))-Energy(remaining.Select(x=>x.After)) > margin;
                    }
                }
            }
        }
        if (mhc != null)
        {
            progress.Report($"MHC2 RMS · {Energy(rows.Select(x=>x.Before)):F4} → {Energy(rows.Select(x=>x.After)):F4}");
            foreach (var item in rows)
            {
                var change = item.After.Map(Math.Abs) - item.Before.Map(Math.Abs);
                if (change.Max <= .16) continue;
                var code = Targets[item.Index];
                int channel = change.X == change.Max ? 0 : change.Y == change.Max ? 1 : 2;
                progress.Report($"RGB ({code.R}, {code.G}, {code.B}) · {"RGB"[channel]} +{change.Max:F4} > 0.1600");
            }
        }
        Archive?.Invoke(mhc!=null?"mhc-result":sham?"null-result":"app-result", new
        {
            guard, worst, _shots,
            points=rows.Select((x,i)=>new{turn=i/Targets.Length+1,x.Index,color=Targets[x.Index],x.Before,x.After})
        });
        return (Energy(rows.Where(x=>x.Index<9).Select(x=>x.After)),
            Energy(rows.Where(x=>x.Index is >=9 and <15).Select(x=>x.After)), worst, guard);
    }

    public async Task<RelativeRgb> RunAsync(CancellationToken token)
    {
        var start = await Prepare(token);
        var p = start.Values.Skip(Grays.Length).ToArray();
        var raw = Matrix3.FromColumns(p[1], p[3], p[5]);
        var sum = raw * Vec3.One;
        if (Peak(sum - Vec3.One) > .035) throw new MeasurementException("V10: primary mismatch.");
        var m = Matrix3.Diagonal(Vec3.One.DivideBy(sum)) * raw;
        var inv = m.Inverse();
        static double Norm(Matrix3 mat) => new[]{mat.Row1,mat.Row2,mat.Row3}.Max(r=>r.Map(Math.Abs).Sum);
        if (!double.IsFinite(Norm(inv)) || Norm(m)*Norm(inv)>15) throw new MeasurementException("V10: cannot separate RGB.");
        guide.Stage(0, 1, 2, Zh ? "V10 采样" : "V10 sampling");
        DeviceRgb[] plan = [..RelativeRgb.Training.Select(G)];
        var a = await Read(plan, false, null, token);
        guide.Stage(0, 2, 2, Zh ? "V10 采样" : "V10 sampling");
        var b = await Read(plan, true, null, token);
        var h = a.Values.Zip(b.Values,(l,r) =>
        {
            if (Peak(Decode(inv*l)-Decode(inv*r))>.35) throw new MeasurementException("V10: training drift.");
            return Decode(inv*((l+r)*.5));
        }).ToArray();
        _training = h.Select(v => new[] { v.X, v.Y, v.Z }).ToArray();
        var model = RelativeRgb.Fit(h);
        Archive?.Invoke("training",new{start,inv,h,levels=RelativeRgb.Training,_exposure,projection=model.NeutralProjection()});
        await Evaluate(inv, null, true, token);
        var zero = await Read(Reference, false, null, token);
        Archive?.Invoke("after-zero",new {zero,stable=Stable(start,zero,.20)});
        if (!Stable(start,zero,.20)) throw new MeasurementException("V10: zero baseline drift.");
        var result = await Evaluate(inv, model, false, token);
        progress.Report(Zh
            ? $"V10 应用内色块 · 暗灰 {result.Gray:F3} · 混色 {result.Mixed:F3} · 最大通道退步 {result.Worst:F3}（相对码值）"
            : $"V10 application patches · gray {result.Gray:F3} · mixed {result.Mixed:F3} · worst channel loss {result.Worst:F3}");
        var beforeHardware = await Read(Reference,true,null,token);
        Archive?.Invoke("before-mhc",new{beforeHardware,stable=Stable(start,beforeHardware,.20)});
        if (!result.Guard || !Stable(start, beforeHardware, .20))
            throw new MeasurementException("V10: local regression or baseline drift.");
        _unmix = inv;
        _baseline = start;
        return model;
    }

    public async Task<(bool Passed,double Error)> VerifyDesktopAsync(CalibrationCurves curves,
        Func<CalibrationCurves,bool> apply, CancellationToken token)
    {
        if (_baseline == null) throw new InvalidOperationException("No optical reference.");
        var state = await rig.SetExposureAsync(_exposure, token).ConfigureAwait(false);
        if (Math.Abs(rig.ExposureSeconds / _exposure - 1) > .005) throw new MeasurementException("Exposure changed.");
        _epoch = state.Epoch;
        var result = await Evaluate(_unmix, null, false, token, apply, curves);
        var stable = Stable(_baseline, await Read(Reference, false, null, token), .20);
        progress.Report(Zh
            ? $"Windows 实测 · 暗灰 {result.Gray:F3} · 混色 {result.Mixed:F3} · 最大通道退步 {result.Worst:F3}"
            : $"Windows measured · gray {result.Gray:F3} · mixed {result.Mixed:F3} · peak channel loss {result.Worst:F3}");
        if (!stable) throw new MeasurementException("V10: desktop baseline drift.");
        return (result.Guard, Math.Sqrt((result.Gray * result.Gray + result.Mixed * result.Mixed) / 2));
    }
}
