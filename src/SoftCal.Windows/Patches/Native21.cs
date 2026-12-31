using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Windows.Graphics.Capture;

namespace SoftCal.Windows.Patches;

// Windows.Graphics.Capture public ABI. One live lease, never used in the optical request path.
// https://github.com/microsoft/windows-rs/blob/master/crates/libs/windows/src/Windows/Graphics/Capture/mod.rs
internal sealed unsafe class Native21:IDisposable
{
    private static readonly Guid Pool=new("24eb6d22-1975-422e-82e7-780dbd8ddf24");
    private static readonly Guid Closable=new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
    private static readonly Guid Access=new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
    private nint _pool,_frame;
    internal long Ticks {get;private set;}
    internal Dirty20 Dirty(Regions21? parts)=>Dirty20.Native(_frame,parts);
    internal static Native21? TryCreate(Direct3D11CaptureFramePool pool)
    {
        try{return new Native21(pool);}
        catch(Exception e) when(e is InvalidCastException or COMException or NotSupportedException){return null;}
    }
    private Native21(Direct3D11CaptureFramePool pool)
    {
        var p=((WinRT.IWinRTObject)(object)pool).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(p,in Pool,out _pool));
        GC.KeepAlive(pool);
    }
    private nint Next()
    {
        nint f=0;
        var get=(delegate* unmanaged[Stdcall]<nint,nint*,int>)(*(nint**)_pool)[7];
        Marshal.ThrowExceptionForHR(get(_pool,&f));
        return f;
    }
    private static void Close(nint p)
    {
        if(p==0)return;
        try{
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(p,in Closable,out var disposable));
            try{
                var close=(delegate* unmanaged[Stdcall]<nint,int>)(*(nint**)disposable)[6];
                Marshal.ThrowExceptionForHR(close(disposable));
            }finally{Marshal.Release(disposable);}
        }finally{Marshal.Release(p);}
    }
    internal readonly struct Lease(Native21? owner):IDisposable
    {
        public void Dispose(){if(owner!=null)Close(Interlocked.Exchange(ref owner._frame,0));}
    }
    internal ID3D11Texture2D? Get(int width,int height,out bool replaced)
    {
        replaced=false;
        if(_frame!=0)throw new InvalidOperationException("Capture still leased.");
        _frame=Next();
        if(_frame==0)return null;
        nint newer=Next();
        if(newer!=0){replaced=true;Close(Interlocked.Exchange(ref _frame,newer));}
        var methods=*(nint**)_frame;
        int* size=stackalloc int[2];
        long stamp=0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,int*,int>)methods[8])(_frame,size));
        if(size[0]!=width || size[1]!=height)throw new InvalidOperationException("Resize.");
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,long*,int>)methods[7])(_frame,&stamp));
        Ticks=stamp;
        nint surface=0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,nint*,int>)methods[6])(_frame,&surface));
        try{
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surface,in Access,out var dx));
            try{
                Guid texture=new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                nint result=0;
                var get=(delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)(*(nint**)dx)[3];
                Marshal.ThrowExceptionForHR(get(dx,&texture,&result));
                return new ID3D11Texture2D(result);
            }finally{Marshal.Release(dx);}
        }finally{Marshal.Release(surface);}
    }
    public void Dispose()
    {
        try{Close(Interlocked.Exchange(ref _frame,0));}
        finally{if(_pool!=0)Marshal.Release(Interlocked.Exchange(ref _pool,0));}
    }
}
