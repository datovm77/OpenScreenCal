using SoftCal.Core.Color;
using SoftCal.Core.Calibration;
using System.Runtime.InteropServices;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class DirectTransfer17Tests
{
    [Fact]
    public void Warp_matches_all_active_codes_boundaries_and_translated_rank_tiles()
    {
        const int w=512,h=576;
        var rgb=RelativeRgb.Fit(RelativeRgb.Training.Select(k=>
            new Vec3(k+.92*Math.Sin(.15*k),k-1.24,k+.54*Math.Cos(.05*k))).ToArray());
        var nodes=rgb.PackedDoses17();
        Assert.Equal(45*64,nodes.Length);
        var bytes=new byte[4*w*h];
        new Random(17).NextBytes(bytes);
        for(int i=0;i<66*66*66;i++)
        {
            bytes[4*i+2]=(byte)(11+i%66);
            bytes[4*i+1]=(byte)(11+i/66%66);
            bytes[4*i]=(byte)(11+i/(66*66));
        }
        D3D11.D3D11CreateDevice(null,DriverType.Warp,DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0],out var graphics,out ID3D11DeviceContext immediate).CheckError();
        using var device=graphics!;
        using var context=immediate!;
        var desc=new Texture2DDescription
        {
            Width=w,Height=h,ArraySize=1,MipLevels=1,Format=Format.B8G8R8A8_UNorm,
            SampleDescription=new(1,0),BindFlags=BindFlags.None
        };
        using var source=device.CreateTexture2D(desc);
        using var dest=device.CreateTexture2D(desc);
        desc.Usage=ResourceUsage.Staging;
        desc.CPUAccessFlags=CpuAccessFlags.Read;
        using var read=device.CreateTexture2D(desc);
        using var shader=new DesktopBlueShader(device,w,h,nodes);
        context.UpdateSubresource(new ReadOnlySpan<byte>(bytes),source,0,w*4,0,null);
        foreach(bool app in new[]{false,true})
        foreach(var (ox,oy,reverse) in new[]{(1000,200,false),(-37,761,true),(0,0,false)})
        {
            shader.Apply(context,source,dest,ox,oy,reverse,app);
            context.CopyResource(read,dest);
            var mapped=context.Map(read,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            var row=new byte[4*w];
            try
            {
                for(int y=0;y<h;y++)
                {
                    Marshal.Copy(mapped.DataPointer+y*(int)mapped.RowPitch,row,0,row.Length);
                    for(int x=0;x<w;x++)
                    {
                        int i=4*(x+y*w),k=4*x;
                        var cell=rgb.Pixels(new DeviceRgb(bytes[i+2],bytes[i+1],bytes[i]),reverse);
                        var expected=app?cell[4*((y-oy)&3)+((x-ox)&3)]:new BlueNoisePatch(cell.Sum(p=>p.R)*256,cell.Sum(p=>p.G)*256,
                            cell.Sum(p=>p.B)*256,reverse).At(x-ox,y-oy);
                        if(row[k]!=expected.B || row[k+1]!=expected.G || row[k+2]!=expected.R || row[k+3]!=255)
                            Assert.Fail($"({x},{y}) expected {expected}, actual BGRA {row[k]},{row[k+1]},{row[k+2]},{row[k+3]}");
                    }
                }
            }
            finally { context.Unmap(read,0); }
        }
        shader.Dispose();
        Assert.Throws<ObjectDisposedException>(()=>shader.Apply(context,source,dest,0,0,false));
    }
}
