using System.Runtime.InteropServices;
using SoftCal.Windows.Patches;
using SoftCal.Core.Measurement;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class Pulse19Tests
{
    [Fact]
    public void MarkersRejectOutsideFramesAndIgnoreAlpha()
    {
        for(int i=1;i<=2048;i++)
        {
            Assert.Equal(i,PulseStamp19.Decode(PulseStamp19.Encode(i)));
            Assert.Equal(i,PulseStamp19.Decode(PulseStamp19.Encode(i)&0x00ffffff));
            Assert.Equal(0,PulseStamp19.Decode(PulseStamp19.Encode(i)^0x400u<<12));
        }
        Assert.Equal(0,PulseStamp19.Decode(0xffc10005));
        Assert.Equal(0,PulseStamp19.Decode(0xffc18000));
        Assert.Equal(0,PulseStamp19.Decode(0xffc18fff));
        Assert.Throws<ArgumentOutOfRangeException>(()=>PulseStamp19.Encode(2049));
    }

    [Fact]
    public void PresentPermitIsRetainedAcrossIdleFrames()
    {
        var signal=new EventWaitHandle(false,EventResetMode.AutoReset);
        using var permit=new PresentPermit19(signal);
        Assert.Throws<InvalidOperationException>(permit.Submitted);
        Assert.False(permit.TryEnter());
        signal.Set();
        Assert.True(permit.TryEnter());
        Assert.True(permit.TryEnter());
        permit.Submitted();
        Assert.False(permit.TryEnter());
        signal.Set();
        Assert.True(permit.TryEnter());
        permit.Submitted();
        Assert.Throws<InvalidOperationException>(permit.Submitted);
    }

    [Fact]
    public void DisjointCountersAreNotLatency()
    {
        Assert.Equal(5+1d/165,FrameTrace19.Estimate(5,0,uint.MaxValue,165),10);
        Assert.Equal(5-1d/165,FrameTrace19.Estimate(5,uint.MaxValue,0,165),10);
        Assert.True(double.IsNaN(FrameTrace19.Estimate(5,10,11000,165)));
        Assert.True(double.IsNaN(FrameTrace19.Estimate(5,10,10,0)));
    }

    [Fact]
    public void WarpProofChangesOnlyTheIntendedTileAndReportsRealSequenceGaps()
    {
        D3D11.D3D11CreateDevice(null,DriverType.Warp,DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0],out var dev,out ID3D11DeviceContext immediate).CheckError();
        using var device=dev!;
        using var context=immediate!;
        using var trace=new FrameTrace19(device,165);
        var description=new Texture2DDescription{
            Width=128,Height=128,MipLevels=1,ArraySize=1,Format=Format.B8G8R8A8_UNorm,
            SampleDescription=new(1,0),BindFlags=BindFlags.RenderTarget};
        using var frame=device.CreateTexture2D(description);
        using var rtv=device.CreateRenderTargetView(frame);
        description.Usage=ResourceUsage.Staging;
        description.CPUAccessFlags=CpuAccessFlags.Read;
        description.BindFlags=BindFlags.None;
        using var staging=device.CreateTexture2D(description);
        const int left=30,top=34;
        var region=new PatchRect(left,top,64,64);
        Assert.Throws<MeasurementException>(()=>OpticalMarker19.Draw(context,rtv,region,128,129));
        uint seq=0;
        foreach(int k in new[]{1,2,2,7,5,0})
        {
            int source=k%2==0?160:96;
            var pixels=Enumerable.Repeat(0xff000000u|((uint)source*0x10101),128*128).ToArray();
            pixels[8+8*128]=k==0?0xff123456u:PulseStamp19.Encode(k);
            context.UpdateSubresource(new ReadOnlySpan<uint>(pixels),frame,0,512,0,null);
            OpticalMarker19.Draw(context,rtv,region,source,256-source);
            trace.Sample(context,frame);
            trace.Mark(++seq,seq,seq+.001,seq+.002);
            context.CopyResource(staging,frame);
            var map=context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            try
            {
                for(int y=0;y<128;y++)for(int x=0;x<128;x++)
                {
                    var value=unchecked((uint)Marshal.ReadInt32(map.DataPointer,checked((int)(y*map.RowPitch+4*x))));
                    uint expect=region.Contains(x,y)?0xff000000u|(uint)(256-source)*0x10101:pixels[y*128+x];
                    if(value!=expect)Assert.Fail($"Probe pixel {x}/{y} {value} expected {expect}");
                }
            }
            finally{context.Unmap(staging,0);}
        }
        var report=trace.Finish(context);
        Assert.Equal([1,2,2,7,5,0],report.Rows.Select(row=>row.Id).ToArray());
        Assert.Equal(1,report.Repeated);
        Assert.Equal(1,report.Unknown);
        Assert.Equal(1,report.Reversed);
        Assert.Equal(0,report.Overflow+report.InvalidClock);
    }
}
