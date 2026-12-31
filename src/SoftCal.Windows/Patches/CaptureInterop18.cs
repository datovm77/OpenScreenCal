using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace SoftCal.Windows.Patches;

// Only Win32/WinRT public interfaces. Each returned COM reference has one owner.
internal static unsafe class CaptureInterop18
{
    [DllImport("combase.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int WindowsCreateString(string s,int length,out nint value);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint value);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name,in Guid iid,out nint result);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint result);

    public static IDirect3DDevice Project(ID3D11Device device)
    {
        using var dx=device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dx.NativePointer,out var ptr));
        try{return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(ptr);}
        finally{Marshal.Release(ptr);}
    }

    public static GraphicsCaptureItem Monitor(nint handle)
    {
        const string name="Windows.Graphics.Capture.GraphicsCaptureItem";
        Guid iid=new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
        Guid item=new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out var text));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text,iid,out var factory));
            try
            {
                nint result=0;
                var create=(delegate* unmanaged[Stdcall]<nint,nint,Guid*,nint*,int>)(*(nint**)factory)[4];
                Marshal.ThrowExceptionForHR(create(factory,handle,&item,&result));
                try{return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(result);}
                finally{Marshal.Release(result);}
            }
            finally{Marshal.Release(factory);}
        }
        finally{WindowsDeleteString(text);}
    }

    public static ID3D11Texture2D Unwrap(IDirect3DSurface surface)
    {
        var ptr=((WinRT.IWinRTObject)surface).NativeObject.ThisPtr;
        Guid access=new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
        Guid texture=new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(ptr,in access,out var dx));
        try
        {
            nint result=0;
            var get=(delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)(*(nint**)dx)[3];
            Marshal.ThrowExceptionForHR(get(dx,&texture,&result));
            return new ID3D11Texture2D(result);
        }
        finally{Marshal.Release(dx);GC.KeepAlive(surface);}
    }
}
