using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace SoftCal.Windows.Patches;

/// <summary>
/// Frame-local dirty bounds, right and bottom exclusive. Mode is the original
/// WinRT enum value (0 ReportOnly, 1 ReportAndRender). An empty list is valid.
/// No reference to the frame, surface or dirty region view is retained.
/// </summary>
public readonly record struct Dirty20(bool Valid, int Count, int Left, int Top, int Right, int Bottom, int Mode)
{
    // Microsoft windows-rs ABI definitions:
    // https://github.com/microsoft/windows-rs/blob/master/crates/libs/windows/src/Windows/Graphics/Capture/mod.rs#L409-L416
    // https://github.com/microsoft/windows-rs/blob/master/crates/libs/collections/src/bindings.rs#L2583-L2606
    // https://github.com/microsoft/windows-rs/blob/master/crates/libs/windows/src/Windows/Graphics/mod.rs#L75-L85
    private static readonly Guid Frame2 = new("37869cfa-2b48-5ebf-9afb-dffd805defdb");
    private const int InspectableSlots = 6;
    internal bool CanClip(int width,int height,bool continuous,long delta,double hz,bool needsStamp)
        => continuous && Valid && Mode==0 && Count>0 && delta>0 && hz>0 && delta*hz<=1.5e7 &&
           Left>=0 && Top>=0 && Right<=width && Bottom<=height && Right>Left && Bottom>Top &&
           (Left!=0 || Top!=0 || Right!=width || Bottom!=height) &&
           (!needsStamp || (Left<=8 && Top<=8 && Right>8 && Bottom>8));

    /// <summary>Call before the frame is closed, including for full-frame capture.</summary>
    public static Dirty20 Read(Direct3D11CaptureFrame frame)=>Read(frame,null);
    internal static Dirty20 Read(Direct3D11CaptureFrame frame,Regions21? parts)
    {
        if (frame is null) return default;
        try { return ReadCore(frame,parts); }
        catch (Exception) { return default; }
        finally { GC.KeepAlive(frame); }
    }

    private static unsafe Dirty20 ReadCore(Direct3D11CaptureFrame frame,Regions21? parts)
    {
        var borrowed = ((WinRT.IWinRTObject)(object)frame).NativeObject.ThisPtr;
        return Native(borrowed,parts);
    }
    internal static unsafe Dirty20 Native(nint borrowed,Regions21? parts=null)
    {
        if (borrowed == 0 || Marshal.QueryInterface(borrowed, in Frame2, out var handle) < 0 || handle == 0)
            return default;
        try
        {
            var frameMethods = *(nint**)handle;
            var regions = (delegate* unmanaged[Stdcall]<nint, nint*, int>)frameMethods[InspectableSlots];
            var regionMode = (delegate* unmanaged[Stdcall]<nint, int*, int>)frameMethods[InspectableSlots + 1];
            int mode = 0;
            nint view = 0;
            if (regionMode(handle, &mode) < 0 || regions(handle, &view) < 0 || view == 0) return default;
            try
            {
                // IVectorView<RectInt32> inherits IInspectable followed by
                // GetAt, Size, IndexOf and GetMany. Each RectInt32 is four
                // consecutive signed int32 values: X, Y, Width, Height.
                var methods = *(nint**)view;
                var size = (delegate* unmanaged[Stdcall]<nint, uint*, int>)methods[InspectableSlots + 1];
                var many = (delegate* unmanaged[Stdcall]<nint, uint, uint, int*, uint*, int>)methods[InspectableSlots + 3];
                uint count = 0;
                if (size(view, &count) < 0 || count > int.MaxValue) return default;
                if (count == 0) return new(true, 0, 0, 0, 0, 0, mode);

                const int batch = 32;
                int* rects = stackalloc int[4 * batch];
                int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
                uint offset = 0;
                while (offset < count)
                {
                    uint capacity = Math.Min((uint)batch, count - offset);
                    uint received = 0;
                    if (many(view, offset, capacity, rects, &received) < 0 ||
                        received == 0 || received > capacity) return default;
                    for (int i = 0; i < received; i++)
                    {
                        int* p = rects + 4 * i;
                        if (p[2] < 0 || p[3] < 0) return default;
                        if (p[2] == 0 || p[3] == 0) continue;
                        parts?.Add(p[0],p[1],checked(p[0]+p[2]),checked(p[1]+p[3]));
                        left = Math.Min(left, p[0]);
                        top = Math.Min(top, p[1]);
                        right = Math.Max(right, checked(p[0] + p[2]));
                        bottom = Math.Max(bottom, checked(p[1] + p[3]));
                    }
                    offset += received;
                }
                return left < right && top < bottom
                    ? new(true, (int)count, left, top, right, bottom, mode)
                    : new(true, (int)count, 0, 0, 0, 0, mode);
            }
            finally { Marshal.Release(view); }
        }
        finally { Marshal.Release(handle); }
    }
}
