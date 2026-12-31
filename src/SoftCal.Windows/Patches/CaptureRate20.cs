using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace SoftCal.Windows.Patches;

/// <summary>Optional, per-session WinRT capture interval. It is not a promise
/// of delivered FPS. Query the actual interface rather than the OS build.</summary>
public static class CaptureRate20
{
    // Microsoft windows-rs, Windows/Graphics/Capture/mod.rs, IGraphicsCaptureSession5_Vtbl:
    // https://github.com/microsoft/windows-rs/blob/master/crates/libs/windows/src/Windows/Graphics/Capture/mod.rs#L534-L541
    // IUnknown (3) + IInspectable (3), then getter, setter. Windows.Foundation.TimeSpan
    // is a signed 64-bit duration in 100 ns units. The setter takes it by value.
    private static readonly Guid Session5 = new("67c0ea62-1f85-5061-925a-239be0ac09cb");
    private const int GetInterval = 3 + 3;
    private const int PutInterval = GetInterval + 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct AbiTimeSpan
    {
        public long Duration;
    }

    public sealed record Report(bool Supported, double? RequestedMs, long? RequestedTicks,
        long? BeforeTicks, long? ActualTicks, bool SetAttempted, bool SetSucceeded,
        string? Error, int? HResult)
    {
        public double? BeforeMs => BeforeTicks / (double)TimeSpan.TicksPerMillisecond;
        public double? ActualMs => ActualTicks / (double)TimeSpan.TicksPerMillisecond;
        public bool? Matches => RequestedTicks.HasValue && ActualTicks.HasValue
            ? RequestedTicks.Value == ActualTicks.Value : null;
    }

    /// <summary>Call on a live session before StartCapture. Null only reads.
    /// Keep the session alive and do not close it concurrently with this call.</summary>
    public static Report Set(GraphicsCaptureSession session, double? requestedMs)
    {
        try { return Query(session, requestedMs); }
        catch (Exception ex)
        {
            // Also report an unexpected failure while releasing the QI reference.
            return new(false, requestedMs is double d && double.IsFinite(d) ? d : null,
                null, null, null, false, false, "interop-" + ex.GetType().Name, ex.HResult);
        }
        finally { GC.KeepAlive(session); }
    }

    private static unsafe Report Query(GraphicsCaptureSession session, double? requestedMs)
    {
        bool supported = false, attempted = false, succeeded = false;
        long? requested = null, before = null, actual = null;
        nint session5 = 0;
        string stage = "validate";
        Report Result(string? error = null, int? hr = null) =>
            new(supported, requestedMs is double d && double.IsFinite(d) ? d : null,
                requested, before, actual, attempted, succeeded, error, hr);
        try
        {
            if (session is null) return Result("missing-session");
            if (requestedMs is double ms)
            {
                if (!double.IsFinite(ms) || ms < 0 || ms >= (double)long.MaxValue / TimeSpan.TicksPerMillisecond)
                    return Result("invalid-interval");
                requested = checked((long)Math.Round(ms * TimeSpan.TicksPerMillisecond,
                    MidpointRounding.AwayFromZero));
            }

            stage = "query-interface";
            var borrowed = ((WinRT.IWinRTObject)(object)session).NativeObject.ThisPtr;
            if (borrowed == 0) return Result("closed-session");
            int hr = Marshal.QueryInterface(borrowed, in Session5, out session5);
            if (hr < 0 || session5 == 0) return Result("session5-unavailable", hr);
            supported = true;
            var methods = *(nint**)session5;
            var get = (delegate* unmanaged[Stdcall]<nint, AbiTimeSpan*, int>)methods[GetInterval];
            stage = "read-before";
            AbiTimeSpan initial = default;
            hr = get(session5, &initial);
            if (hr < 0) return Result(stage, hr);
            before = initial.Duration;
            if (requested is not long ticks)
            {
                actual = before;
                return Result();
            }

            stage = "set-interval";
            var put = (delegate* unmanaged[Stdcall]<nint, AbiTimeSpan, int>)methods[PutInterval];
            attempted = true;
            int putHr = put(session5, new AbiTimeSpan { Duration = ticks });
            succeeded = putHr >= 0;
            // Even a rejected request can leave a readable interval. Never
            // assume the requested or previous value is the current value.
            stage = "read-back";
            AbiTimeSpan observed = default;
            int getHr = get(session5, &observed);
            if (getHr >= 0) actual = observed.Duration;
            if (!succeeded) return Result(getHr < 0 ? "set-and-read-back-failed" : "set-failed", putHr);
            if (getHr < 0) return Result(stage, getHr);
            return Result();
        }
        catch (Exception ex)
        {
            return Result(stage + "-" + ex.GetType().Name, ex.HResult);
        }
        finally
        {
            if (session5 != 0) Marshal.Release(session5);
        }
    }
}
