using SoftCal.Core.Calibration;
using SoftCal.Core.Measurement;
using SoftCal.Remote;
using SoftCal.Windows.Displays;
using SoftCal.Windows.Gamma;
using SoftCal.Windows.OsState;
using SoftCal.Windows.Patches;

namespace SoftCal.App.Services;

internal sealed record ScreenSurveyResult(string Display, string Phone, string? Profile, DateTimeOffset At,
    double Refresh, bool Raw, double Exposure, Dictionary<int, SurveyCell[]> Fields, SpatialGuide? Guide)
{
    public bool Matches(string? key, string? phone, string? profile, double? hz, DateTimeOffset now) =>
        Guide is not null && Raw && Display == key && Phone == phone && Profile == profile &&
        hz is > 0 && Math.Abs(hz.Value - Refresh) < .2 && now >= At && now - At < TimeSpan.FromMinutes(15);

    public static SpatialGuide? Normalize(Dictionary<int, SurveyCell[]> fields, bool raw)
    {
        if (!raw) return null;
        var codes = fields.Keys.Where(c => c is > 0 and < 255).Order().ToArray();
        var zones = new double[9][];
        for (var i = 0; i < zones.Length; i++)
        {
            var black = fields[0][i].Green;
            var span = fields[255][i].Green - black;
            if (!(span > 12) || black > .15 * span) return null;
            zones[i] = [.. codes.Select(code => (fields[code][i].Green - black) / span)];
        }
        var guide = new SpatialGuide(codes, zones);
        return guide.Reliable() ? guide : null;
    }
}

/// <summary>Read-only inspection. All frames are registered on the handset. No original frames arrive here.</summary>
internal static class ScreenSurveySession
{
    public static void Markers(byte[] pixels, int width, int height)
    {
        foreach (var x in new[] { ScreenSurvey.Inset, 1 - ScreenSurvey.Inset })
        foreach (var y in new[] { ScreenSurvey.Inset, 1 - ScreenSurvey.Inset })
        {
            int cx = (int)(x * width), cy = (int)(y * height);
            int dx = (int)(width * .055), dy = (int)(height * .055);
            for (var j = cy - dy; j <= cy + dy; j++)
            for (var i = cx - dx; i <= cx + dx; i++)
            {
                var offset = (j * width + i) * 4;
                var white = Math.Abs(i - cx) < width * .025 && Math.Abs(j - cy) < height * .035;
                pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = white ? (byte)255 : (byte)0;
            }
        }
    }

    public static bool Native(DisplayMonitor monitor) =>
        monitor.AdvancedColor is { AdvancedColorActive: false } &&
        MeasurementSession.HardwareProfile(monitor) is null && new GdiGammaRampDevice(monitor.DeviceName).Read().IsIdentity;

    public static async Task<ScreenSurveyResult> RunAsync(DisplayMonitor monitor, string? key, string? profile,
        PhoneClient phone, CancellationToken token)
    {
        if (phone.Capabilities.Camera is not { Front: false, SupportsSurvey: true, Usable: true })
            throw new MeasurementException("Update both apps and select Front + rear.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        var ct = timeout.Token;
        var hz = monitor.RefreshRateHz ?? 0;
        var native = false;
        try { native = key is not null && hz > 0 && Native(monitor); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { native = false; }
        using var window = D3DPatchWindow.Open(monitor.DeviceName, new PatchWindowOptions { DrawGuide = Markers });
        var layout = new PatchLayout(.5, .5, Math.Max(1, (double)window.Width / window.Height) + .1);
        Task<PresentedPatch> Show(int level) => window.ShowAsync(new SolidPatch(DeviceRgb.Gray((byte)level)) { Layout = layout }, ct);
        await Show(255).ConfigureAwait(false);
        void Fault(object? sender, FaultMessage fault) => timeout.Cancel();
        phone.Faulted += Fault;
        try
        {
            var controls = await phone.PrepareAsync(new LockSettings(6500, Math.Min(2, phone.Capabilities.MinimumFocusDiopters ?? 0)), ct).ConfigureAwait(false);
            if (!new[] { "Gain", "Exposure", "WhiteBalance" }.All(c => controls.Any(s => s.Control == c && s.Outcome == "Locked")))
                throw new MeasurementException("Camera lock failed.");
            var raw = phone.Capabilities.Raw;
            var region = new RegionSpec(.5, .5, .08, .08, 0, Survey: true);
            await using var frames = phone.StreamAsync(region, ct).GetAsyncEnumerator(ct);
            var period = window.RefreshPeriodSeconds;
            var periods = Math.Max(1, (int)Math.Round(.016 / period));
            SurveyPoint[]? reference = null;
            var exposure = await Set(periods).ConfigureAwait(false);
            async Task<ExposureSetMessage> Set(int multiple)
            {
                var state = await phone.SetExposureAsync(period * multiple, ct).ConfigureAwait(false);
                if (state.Actual is not > 0 || Math.Abs(state.Actual.Value / (period * multiple) - 1) > .05)
                    throw new MeasurementException("Shutter not verified.");
                return state;
            }

            async Task<SurveyCell[]> Collect(int level, bool align)
            {
                var field = await Show(level).ConfigureAwait(false);
                var since = field.PresentTimeSeconds + .4 + exposure.Actual!.Value;
                var batch = new List<SurveyFrame>();
                var attempts = 0;
                var limit = DateTime.UtcNow.AddSeconds(align ? 25 : 6);
                while (batch.Count < 8)
                {
                    if (DateTime.UtcNow > limit || !await frames.MoveNextAsync().ConfigureAwait(false))
                        throw new MeasurementException("Keep all four markers visible. Hold parallel to the screen and retry.");
                    var frame = frames.Current;
                    if (frame.Epoch != exposure.Epoch || phone.Clock.ToPc(frame.Time) < since) continue;
                    if (frame.Exposure is not > 0 || Math.Abs(frame.Exposure.Value / exposure.Actual.Value - 1) > .02)
                        throw new MeasurementException("Exposure changed during survey.");
                    if (align && ++attempts % 10 == 0 && (frame.Green.Mean < 38 || frame.Green.Mean > 228))
                    {
                        var next = frame.Green.Mean < 38 ? periods * 2 : Math.Max(1, periods / 2);
                        if (next != periods && next * period <= Math.Min(.15, phone.Capabilities.MaxExposure))
                        {
                            exposure = await Set(periods = next).ConfigureAwait(false);
                            since = PhoneClient.QpcSeconds() + .4 + exposure.Actual!.Value;
                            batch.Clear();
                            continue;
                        }
                    }
                    if (frame.Survey is not { } scan || scan.Raw != raw || !scan.Valid() ||
                        (level != 0 && scan.Cells.Any(z => z.Clipped > .002)))
                    {
                        batch.Clear();
                        continue;
                    }
                    var anchor = reference ?? batch.FirstOrDefault()?.Corners;
                    if (anchor is not null && anchor.Zip(scan.Corners).Any(p =>
                        Math.Abs(p.First.X - p.Second.X) > .025 || Math.Abs(p.First.Y - p.Second.Y) > .025))
                    {
                        batch.Clear();
                        continue;
                    }
                    batch.Add(scan);
                }
                reference ??= batch[0].Corners;
                return Fuse(batch);
            }

            var fields = new Dictionary<int, SurveyCell[]> { [255] = await Collect(255, true).ConfigureAwait(false) };
            System.Media.SystemSounds.Beep.Play();
            foreach (var level in new[] { 0, 96, 128, 160, 192, 224 })
                fields[level] = await Collect(level, false).ConfigureAwait(false);
            var repeat = await Collect(255, false).ConfigureAwait(false);
            if (fields[255].Zip(repeat).Any(p => p.First.Green < 18 ||
                Math.Abs(p.First.Green - p.Second.Green) > .035 * p.First.Green))
                throw new MeasurementException("White drifted or the screen was too dark.");
            if (WindowsColorStateProbe.ReadMeasuringBlockers().Count != 0) native = false;
            return new ScreenSurveyResult(key ?? "", phone.Phone.Manufacturer + "/" + phone.Phone.Model, profile,
                DateTimeOffset.UtcNow, hz, raw, exposure.Actual!.Value, fields,
                native ? ScreenSurveyResult.Normalize(fields, raw) : null);
        }
        finally
        {
            phone.Faulted -= Fault;
            if (phone.IsConnected) await phone.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    internal static SurveyCell[] Fuse(IReadOnlyList<SurveyFrame> samples)
    {
        if (samples.Count < 6 || samples.Any(s => !s.Valid() || s.Raw != samples[0].Raw))
            throw new MeasurementException("Incomplete survey.");
        var cells = new SurveyCell[9];
        for (var i = 0; i < 9; i++)
        {
            double Median(Func<SurveyCell, double> select)
            {
                var values = samples.Select(s => select(s.Cells[i])).Order().ToArray();
                var median = values[values.Length / 2];
                if (values[^2] - values[1] > Math.Max(1.5, .04 * median))
                    throw new MeasurementException("Unstable regional readings.");
                return median;
            }
            cells[i] = new(Median(z => z.Red), Median(z => z.Green), Median(z => z.Blue), samples.Max(s => s.Cells[i].Clipped));
        }
        return cells;
    }
}
