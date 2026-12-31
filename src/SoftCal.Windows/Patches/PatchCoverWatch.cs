using System.Diagnostics;
using System.Globalization;
using SharpGen.Runtime;
using SoftCal.Windows.Displays;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Win32;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace SoftCal.Windows.Patches;

/// <summary>
/// Watches the screen under a patch window through DXGI desktop duplication, and remembers when anything but the patch
/// reached the part of the screen where the camera rests (the default patch square): another window or a notification
/// over it, a taskbar preview or "peek", the pointer, or the patch window missing altogether (Show desktop, a UAC prompt,
/// the lock screen, a display change). Normally at 30 Hz, in strict mode on each desktop update, it compares the square with the
/// pixels the window drew. Times are QPC seconds: the clock of the window's present times and of the camera's frames.
/// </summary>
internal sealed class PatchCoverWatch : IDisposable
{
    /// <summary>A pixel is covered when a channel differs from the patch by more than this. The desktop image is exact;
    /// this only allows for setups that convert it slightly.</summary>
    private const int PixelTolerance = 6;

    /// <summary>Covered pixels that make a disturbance: a few stray ones never do, and any window covers far more.</summary>
    private const int MinCoveredPixels = 24;

    /// <summary>After a new patch, an image that shows neither it nor the one before is not judged for this long: the
    /// window may not have presented the new one yet.</summary>
    private const double ChangeGraceSeconds = 0.25;

    /// <summary>The watch looks at the desktop at most this often.</summary>
    private const double IntervalSeconds = 1 / 30.0;

    /// <summary>A pointer's size: one whose box reaches the square is over it.</summary>
    private const int PointerSize = 32;

    private readonly bool _linear15;
    private Format CoverageFormat=>_linear15?Format.R16G16B16A16_Float:Format.B8G8R8A8_UNorm;
    private readonly string _deviceName;
    private readonly PixelBounds _monitor;
    private readonly PatchRect _region;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private readonly List<Episode> _past = [];
    private readonly CoverContinuity? _strict;
    private volatile Expectation? _expected;
    private readonly Action<Exception>? _onFailure;
    private volatile string? _problem;
    private volatile bool _stop;

    // Under _gate: how far the screen has been judged, the last clean image, since when it has been clear, and a
    // disturbance still going on.
    private double _checkedThrough = double.NegativeInfinity;
    private double _lastClean;
    private double _clearSince;
    private Episode? _open;

    /// <param name="deviceName">The monitor's GDI name (e.g. \\.\DISPLAY2).</param>
    /// <param name="monitor">The monitor's bounds on the desktop, in physical pixels.</param>
    /// <param name="region">The square watched, in the monitor's pixels.</param>
    /// <param name="strictCoverage">Require positive proof of continuous, exact patch pixels.</param>
    /// <param name="refreshPeriod">Monitor refresh period, in seconds.</param>
    /// <param name="onFailure">Stops a strict presenter when desktop supervision fails.</param>
    /// <param name="linear15">Check scRGB desktop frames in ACM with strict sRGB code reconstruction.</param>
    public PatchCoverWatch(string deviceName, PixelBounds monitor, PatchRect region, bool strictCoverage = false,
        double refreshPeriod = 1.0 / 60, Action<Exception>? onFailure = null,bool linear15=false)
    {
        if(linear15 && !strictCoverage)throw new ArgumentException("ACM requires strict coverage.");
        _linear15=linear15;
        _onFailure = onFailure;
        _strict = strictCoverage ? new CoverContinuity(refreshPeriod) : null;
        _deviceName = deviceName;
        _monitor = monitor;
        _region = region;
        _lastClean = _clearSince = Now();
        _thread = new Thread(Run) { IsBackground = true, Name = "SoftCal patch watch " + deviceName };
        _thread.Start();
    }

    /// <summary>The square of the screen that is watched, in the monitor's pixels.</summary>
    public PatchRect Region => _region;

    /// <summary>Why the screen cannot be watched (desktop duplication refused), or null while it can.</summary>
    public string? Problem => _problem;

    /// <summary>What the square should show from now on (its BGRA rows, as the window drew them), or null while the
    /// window is hidden and nothing is expected there.</summary>
    public void Expect(byte[]? regionPixels)
    {
        lock (_gate)
        {
            // An unchanged desktop may produce no new duplication frame. Keep its verified expectation alive.
            if (_strict is not null && regionPixels is not null && _expected is { } old
                && regionPixels.AsSpan().SequenceEqual(old.Current))
            {
                return;
            }

            _strict?.Reset();
            _expected = regionPixels is null ? null : new Expectation(regionPixels, _expected?.Current, Now());
        }
    }

    public async Task<string?> DisturbanceAsync(double fromSeconds, double untilSeconds, CancellationToken cancellationToken)
    {
        var target = _expected;
        var deadline = Now() + 0.5;
        while (CheckedThrough < untilSeconds && _problem is null && !_stop && Now() < deadline)
        {
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (_strict is not null)
            {
                var now = Now();
                return _strict.Check(fromSeconds, untilSeconds, now,
                    now <= deadline && !_stop && _problem is null && target is not null && ReferenceEquals(target, _expected));
            }

            if (_open is { } open && open.Start < untilSeconds)
            {
                return open.What;
            }

            for (var i = _past.Count - 1; i >= 0; i--)
            {
                var past = _past[i];
                if (past.Start < untilSeconds && past.End > fromSeconds)
                {
                    return past.What;
                }
            }

            return null;
        }
    }

    public async Task<double?> WaitUntilClearAsync(double clearSeconds, double timeoutSeconds, CancellationToken cancellationToken)
    {
        var deadline = Now() + timeoutSeconds;
        while (Now() < deadline)
        {
            if (_problem is not null || _stop)
            {
                return _strict is null ? Now() : null;
            }

            lock (_gate)
            {
                if (_strict is not null)
                {
                    if (_strict.ClearStart(clearSeconds, Now()) is { } start)
                    {
                        return start;
                    }
                }
                else if (_open is null && _checkedThrough - _clearSince >= clearSeconds)
                {
                    return _clearSince;
                }
            }

            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    internal void RequestStop() => _stop = true;

    public void Dispose()
    {
        RequestStop();
        if (_strict is not null)
        {
            PatchWorkers.ConfirmExit(Thread.CurrentThread == _thread, _thread.Join, 2, "desktop supervision");
            if (_problem is not null)
            {
                throw new InvalidOperationException("Desktop supervision failed: " + _problem);
            }
        }
        else if (Thread.CurrentThread != _thread && !_thread.Join(TimeSpan.FromSeconds(2)))
        {
            _problem ??= "Desktop supervision did not stop.";
        }
    }

    private void ReportFailure(Exception error)
    {
        if (_problem is not null) return;
        _problem = error.Message;
        try { _onFailure?.Invoke(error); }
        catch (Exception notification) { _problem += " " + notification.Message; }
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private double CheckedThrough
    {
        get
        {
            lock (_gate)
            {
                return _strict?.Through ?? _checkedThrough;
            }
        }
    }

    private void Run()
    {
        IDXGIFactory2? factory = null;
        IDXGIAdapter1? adapter = null;
        IDXGIOutput1? output = null;
        ID3D11Device? device = null;
        ID3D11DeviceContext? context = null;
        ID3D11Texture2D? staging = null;
        IDXGIOutputDuplication? duplication = null;
        try
        {
            // Physical pixels for the pointer's position, like the window's.
            PInvoke.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            (factory, adapter, output) = FindOutput(_deviceName);
            D3D11.D3D11CreateDevice(
                adapter,
                DriverType.Unknown,
                DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0],
                out device,
                out context).CheckError();
            staging = device!.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)_region.Width,
                Height = (uint)_region.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = CoverageFormat,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read,
            });

            // The last desktop image's verdict (null: clean), and the expectation it was judged against.
            string? image = null;
            Expectation? judgedAgainst = null;
            var interval = _strict is null ? (long)(IntervalSeconds * Stopwatch.Frequency) : 0;
            var next = Stopwatch.GetTimestamp();
            while (!_stop)
            {
                var wait = next - Stopwatch.GetTimestamp();
                if (wait > 0)
                {
                    Thread.Sleep(TimeSpan.FromSeconds(wait / (double)Stopwatch.Frequency));
                }

                next = Stopwatch.GetTimestamp() + interval;
                var expected = _expected;
                if (expected is null)
                {
                    // Hidden: nothing to watch, and the desktop runs without duplication meanwhile.
                    if (_strict is not null)
                    {
                        Thread.Sleep(20);
                    }

                    duplication?.Dispose();
                    duplication = null;
                    judgedAgainst = null;
                    continue;
                }

                if (duplication is null)
                {
                    try
                    {
                        duplication = Duplicate(output!, device!);
                        judgedAgainst = null;
                    }
                    catch (SharpGenException ex) when (ex.ResultCode == Result.AccessDenied || ex.ResultCode == Vortice.DXGI.ResultCode.AccessDenied)
                    {
                        // Only the system may look at the secure desktop: a UAC prompt or the lock screen is up.
                        Judge(Now(), "the screen showed a UAC prompt or the lock screen", expected);
                        if (_strict is not null)
                        {
                            Thread.Sleep(20);
                        }
                        continue;
                    }
                }

                var result = duplication.AcquireNextFrame(_strict is null ? 100u : 16u, out var info, out var resource);
                var now = Now();
                if (result.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code)
                {
                    // The desktop image did not change: its last verdict still holds (unless a new patch awaits one).
                    if (ReferenceEquals(judgedAgainst, expected))
                    {
                        Judge(now, image ?? PointerOverRegion(), expected);
                    }

                    continue;
                }

                if (result.Failure || resource is null)
                {
                    resource?.Dispose();
                    duplication.Dispose();
                    duplication = null;
                    judgedAgainst = null;
                    Judge(now, "the screen changed (a display change, a UAC prompt or the lock screen)", expected);
                    continue;
                }

                try
                {
                    if (_strict is not null)
                    {
                        // Expect is set at upload, BEFORE Present. A colour can change while AcquireNextFrame
                        // blocks. Compare this frame to the latest request, never carry an old verdict across it.
                        var current = _expected;
                        if (current is null || current.Since > now)
                        {
                            judgedAgainst = null;
                            continue;
                        }

                        expected = current;
                    }

                    if (info.LastPresentTime != 0 || !ReferenceEquals(judgedAgainst, expected))
                    {
                        if (!TryJudgeImage(resource, context!, staging, expected, now, out image))
                        {
                            continue;
                        }

                        judgedAgainst = expected;
                    }

                    if (_strict is not null && info.AccumulatedFrames > 1)
                    {
                        Judge(now, "desktop duplication skipped intervening images", expected);
                    }

                    Judge(now, image ?? PointerOverRegion(), expected);
                }
                finally
                {
                    try { resource.Dispose(); }
                    finally { duplication.ReleaseFrame(); }
                }
            }
        }
        catch (Exception ex)
        {
            ReportFailure(ex);
        }
        finally
        {
            PatchWorkers.Release(ReportFailure,
                () => duplication?.Dispose(),
                () => staging?.Dispose(),
                () => context?.ClearState(),
                () => context?.Dispose(),
                () => device?.Dispose(),
                () => output?.Dispose(),
                () => adapter?.Dispose(),
                () => factory?.Dispose());
        }
    }

    /// <summary>The square of one desktop image against what it should show. False while a new patch may not be on
    /// screen yet and the image shows neither it nor the one before.</summary>
    private bool TryJudgeImage(IDXGIResource resource, ID3D11DeviceContext context, ID3D11Texture2D staging, Expectation expected, double now, out string? verdict)
    {
        using var texture = resource.QueryInterface<ID3D11Texture2D>();
        var description = texture.Description;
        if (description.Format != CoverageFormat || description.Width < _region.X + _region.Width || description.Height < _region.Y + _region.Height)
        {
            verdict = "the screen changed mode";
            return true;
        }

        context.CopySubresourceRegion(staging, 0, 0, 0, 0, texture, 0, new Box(_region.X, _region.Y, 0, _region.X + _region.Width, _region.Y + _region.Height, 1));
        var mapped = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var covered = Covered(mapped, expected.Current);
            if (_strict is not null)
            {
                // Even one code of stale gray matters. A pre-present image simply cannot start the
                // clean interval. It will not penalize a later reading entirely inside that interval.
                verdict = covered == 0 ? null : "the desktop did not show the current patch exactly";
                return true;
            }

            if (covered <= MinCoveredPixels || (expected.Previous is { } previous && Covered(mapped, previous) <= MinCoveredPixels))
            {
                verdict = null;
                return true;
            }

            if (now - expected.Since < ChangeGraceSeconds)
            {
                verdict = null;
                return false;
            }

            var fraction = covered / (double)((long)_region.Width * _region.Height);
            verdict = fraction >= 0.9
                ? "the patch was not on screen (hidden by Show desktop, a taskbar preview or another window)"
                : string.Create(CultureInfo.InvariantCulture, $"something covered {Math.Max(1, Math.Round(fraction * 100)):0} % of the patch (a window, a notification or a taskbar preview)");
            return true;
        }
        finally
        {
            context.Unmap(staging, 0);
        }
    }

    /// <summary>Pixels of the mapped square that differ from <paramref name="expected"/> by more than the tolerance.</summary>
    private unsafe long Covered(MappedSubresource mapped, byte[] expected)
    {
        var rowBytes = _region.Width * 4;
        var source = (byte*)mapped.DataPointer;
        if(_linear15)
        {
            for(int y=0;y<_region.Height;y++)
            {
                var row=new ReadOnlySpan<ushort>(source+y*mapped.RowPitch,rowBytes);
                if(!LinearCoverage15.Matches(row,expected.AsSpan(y*rowBytes,rowBytes)))return 1;
            }
            return 0;
        }
        long covered = 0;
        for (var y = 0; y < _region.Height; y++)
        {
            var actual = new ReadOnlySpan<byte>(source + ((long)y * mapped.RowPitch), rowBytes);
            var wanted = new ReadOnlySpan<byte>(expected, y * rowBytes, rowBytes);
            if (actual.SequenceEqual(wanted))
            {
                continue;
            }

            if (_strict is not null)
            {
                if (!CoverContinuity.SameRgb(actual, wanted))
                {
                    return 1;
                }

                continue;
            }

            for (var o = 0; o < rowBytes; o += 4)
            {
                if (Math.Abs(actual[o] - wanted[o]) > PixelTolerance
                    || Math.Abs(actual[o + 1] - wanted[o + 1]) > PixelTolerance
                    || Math.Abs(actual[o + 2] - wanted[o + 2]) > PixelTolerance)
                {
                    covered++;
                }
            }
        }

        return covered;
    }

    /// <summary>"The pointer" when a visible pointer reaches the square (the patch window hides it over itself, so one
    /// shows only when another window or a drag sets it).</summary>
    private unsafe string? PointerOverRegion()
    {
        var info = new CURSORINFO { cbSize = (uint)sizeof(CURSORINFO) };
        if (!PInvoke.GetCursorInfo(ref info))
        {
            return _strict is null ? null : "the pointer position could not be checked";
        }

        if ((info.flags & CURSORINFO_FLAGS.CURSOR_SHOWING) == 0 || info.hCursor == default)
        {
            return null;
        }

        var (x, y) = (info.ptScreenPos.X - _monitor.X, info.ptScreenPos.Y - _monitor.Y);
        var over = x + PointerSize > _region.X && x < _region.X + _region.Width && y + PointerSize > _region.Y && y < _region.Y + _region.Height;
        return over ? "the mouse pointer was over the patch" : null;
    }

    /// <summary>Records the verdict of the screen at <paramref name="at"/>: null for clean, else what disturbed it.</summary>
    private void Judge(double at, string? what, Expectation expected)
    {
        lock (_gate)
        {
            if (_strict is not null)
            {
                if (ReferenceEquals(expected, _expected))
                {
                    _strict.Observe(at, what);
                }

                return;
            }

            if (what is null)
            {
                if (_open is { } open)
                {
                    _past.Add(open with { End = at });
                    if (_past.Count > 400)
                    {
                        _past.RemoveRange(0, 100);
                    }

                    _open = null;
                    _clearSince = at;
                }

                _lastClean = at;
            }
            else
            {
                // It began after the last clean image.
                _open ??= new Episode(_lastClean, double.PositiveInfinity, what);
            }

            _checkedThrough = Math.Max(_checkedThrough, at);
        }
    }

    internal static (IDXGIFactory2 Factory, IDXGIAdapter1 Adapter, IDXGIOutput1 Output) FindOutput(string deviceName)
    {
        var factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
            {
                using (output)
                {
                    if (output.Description.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        return (factory, adapter, output.QueryInterface<IDXGIOutput1>());
                    }
                }
            }

            adapter.Dispose();
        }

        factory.Dispose();
        throw new InvalidOperationException($"No DXGI output drives {deviceName}.");
    }

    private IDXGIOutputDuplication Duplicate(IDXGIOutput1 output, ID3D11Device device)
    {
        using var output5 = output.QueryInterfaceOrNull<IDXGIOutput5>();
        if(_linear15)return output5?.DuplicateOutput1(device,[Format.R16G16B16A16_Float,Format.B8G8R8A8_UNorm])
            ?? throw new InvalidOperationException("Cannot verify this ACM output.");
        return output5 is not null ? output5.DuplicateOutput1(device, [Format.B8G8R8A8_UNorm]) : output.DuplicateOutput(device);
    }

    /// <summary>What the square should show: the current patch, the one before (images around a change may still show
    /// it), and since when the current one is expected.</summary>
    private sealed record Expectation(byte[] Current, byte[]? Previous, double Since);

    /// <summary>A stretch of time during which something disturbed the patch.</summary>
    private sealed record Episode(double Start, double End, string What);
}

/// <summary>Only the latest uninterrupted stretch can certify a sequential read. Access under the watch lock.</summary>
internal sealed class CoverContinuity(double refreshPeriod)
{
    internal const string Unavailable = "patch coverage unavailable or the patch changed";
    private const string Gap = "desktop coverage had a gap";
    private readonly double _gapLimit = double.IsFinite(refreshPeriod) ? Math.Clamp(3 * refreshPeriod, 0.060, 0.120) : 0.060;
    private double _since = double.PositiveInfinity;
    private string _why = "the current patch was not verified before the reading";
    internal double Through { get; private set; } = double.NegativeInfinity;

    internal static bool SameRgb(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> target)
    {
        if (actual.Length != target.Length || actual.IsEmpty || actual.Length % 4 != 0)
        {
            return false;
        }

        for (var i = 0; i < actual.Length; i += 4)
        {
            if (actual[i] != target[i] || actual[i + 1] != target[i + 1] || actual[i + 2] != target[i + 2])
            {
                return false;
            }
        }

        return true;
    }

    internal void Reset()
    {
        Through = double.NegativeInfinity;
        _since = double.PositiveInfinity;
        _why = "the current patch was not verified before the reading";
    }

    internal void Observe(double time, string? disturbance)
    {
        if (!double.IsFinite(time) || time < Through)
        {
            Reset();
            return;
        }

        if (disturbance is not null)
        {
            _since = double.PositiveInfinity;
            _why = disturbance;
        }
        else if (!double.IsFinite(_since))
        {
            _since = time;
        }
        else if (time - Through > _gapLimit)
        {
            _since = time;
            _why = Gap;
        }

        Through = time;
    }

    internal string? Check(double from, double until, double now, bool available)
    {
        if (!available || !double.IsFinite(from) || !double.IsFinite(until) || !double.IsFinite(now)
            || from >= until || Through > now)
        {
            return Unavailable;
        }

        if (Through < until || now - Through > _gapLimit)
        {
            return Gap;
        }

        return _since <= from ? null : _why;
    }

    internal double? ClearStart(double duration, double now) =>
        Through - _since >= duration && now >= Through && now - Through <= _gapLimit ? _since : null;
}
