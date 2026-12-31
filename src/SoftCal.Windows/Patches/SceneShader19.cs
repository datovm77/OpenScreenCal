using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SoftCal.Windows.Patches;

// Bound to one device and one fixed representation for the entire measurement.
internal sealed class SceneShader19:IDisposable
{
    private readonly DesktopBlueShader? _direct;
    private readonly PackedBlueShader19? _packed;
    private readonly int _width,_height;
    private readonly nint _immediate;
    internal SceneShader19(ID3D11Device device,int width,int height,int[][] nodes,bool usePacked)
    {
        _width=width;_height=height;_immediate=device.ImmediateContext.NativePointer;
        if(usePacked)_packed=new PackedBlueShader19(device,width,height,nodes);
        else _direct=DesktopBlueShader.CreateDirect18(device,width,height,nodes);
    }
    internal void Validate(ID3D11DeviceContext context,ID3D11ShaderResourceView input,ID3D11RenderTargetView output)
    {
        if(_direct!=null){_direct.ValidateDirect18(context,input,output);return;}
        using var a=input.Resource;
        using var b=output.Resource;
        using var source=a.QueryInterface<ID3D11Texture2D>();
        using var dest=b.QueryInterface<ID3D11Texture2D>();
        if(source.NativePointer==dest.NativePointer || _immediate!=context.NativePointer ||
           source.Device.ImmediateContext.NativePointer!=_immediate || dest.Device.ImmediateContext.NativePointer!=_immediate)
            throw new ArgumentException("Source and target must be separate surfaces on this device.");
        foreach(var info in new[]{source.Description,dest.Description})
        {
            if(info.Width!=_width || info.Height!=_height || info.MipLevels!=1 || info.ArraySize!=1 ||
                info.SampleDescription.Count!=1 || info.Format!=Format.B8G8R8A8_UNorm)
                throw new ArgumentException("Mismatched capture and display surfaces.");
        }
    }
    internal void Draw(ID3D11DeviceContext context,ID3D11ShaderResourceView input,ID3D11RenderTargetView output,
        int x,int y,bool reverse,bool app=false,Dirty20? clip=null)
    {
        if(_direct!=null)_direct.DrawDirect18(context,input,output,x,y,reverse,app,clip);
        else _packed!.Draw(context,input,output,x,y,reverse,app,clip);
    }
    internal void Stream21(ID3D11DeviceContext context,ID3D11ShaderResourceView input,
        ID3D11RenderTargetView output,Dirty20? clip)
    {
        if(_direct!=null)_direct.Stream21(context,input,output,clip);
        else _packed!.Stream21(context,input,output,clip);
    }
    public void Dispose(){_direct?.Dispose();_packed?.Dispose();}
}
