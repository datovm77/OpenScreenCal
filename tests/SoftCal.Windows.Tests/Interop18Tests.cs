using System.Runtime.InteropServices;
using SoftCal.Windows.Patches;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.DirectX.Direct3D11;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class Interop18Tests
{
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11SurfaceFromDXGISurface(nint dxgi,out nint value);

    [Fact]
    public void WinRtSurfaceRoundTripsWithoutCapturingTheDesktop()
    {
        D3D11.D3D11CreateDevice(null,DriverType.Warp,DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0],out var gpu,out ID3D11DeviceContext immediate).CheckError();
        using var device=gpu!;
        using var context=immediate!;
        using var projected=CaptureInterop18.Project(device);
        using var frame=device.CreateTexture2D(new Texture2DDescription{
            Width=88,Height=64,MipLevels=1,ArraySize=1,Format=Format.B8G8R8A8_UNorm,
            SampleDescription=new(1,0),Usage=ResourceUsage.Default,BindFlags=BindFlags.ShaderResource});
        using var dxgi=frame.QueryInterface<IDXGISurface>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi.NativePointer,out var ptr));
        try
        {
            using var surface=WinRT.MarshalInterface<IDirect3DSurface>.FromAbi(ptr);
            using var unwrapped=CaptureInterop18.Unwrap(surface);
            Assert.Equal(frame.NativePointer,unwrapped.NativePointer);
            Assert.Equal(88u,unwrapped.Description.Width);
        }
        finally{Marshal.Release(ptr);}
    }
}
