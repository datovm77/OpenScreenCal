using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SoftCal.Core.Measurement;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SoftCal.Windows.Patches;

// Present permits are consumed only by a real Present, never by a stale capture or timeout.
// A bounded wait returns control to the window pump even if DXGI stalls.
internal sealed class PresentPermit19:IDisposable
{
    private readonly EventWaitHandle _signal;
    private bool _ready;
    private long _since;
    public PresentPermit19(IDXGISwapChain2 flip,uint depth=1)
    {
        flip.MaximumFrameLatency=depth;
        var handle=flip.FrameLatencyWaitableObject;
        if(handle==0 || handle==-1)throw new MeasurementException("No DXGI frame latency signal.");
        _signal=new EventWaitHandle(false,EventResetMode.AutoReset) {SafeWaitHandle=new SafeWaitHandle(handle,true)};
    }
    internal PresentPermit19(EventWaitHandle signal)=>_signal=signal;
    public bool TryEnter()
    {
        if(_ready)return true;
        if(_signal.WaitOne(8)){_since=0;_ready=true;return true;}
        if(_since==0)_since=Stopwatch.GetTimestamp();
        if(Stopwatch.GetElapsedTime(_since).TotalSeconds>2)
            throw new TimeoutException("Presentation queue stalled.");
        return false;
    }
    public void Submitted()
    {
        if(!_ready)throw new InvalidOperationException("No present permit.");
        _ready=false;
    }
    public void Dispose()=>_signal.Dispose();
}

public readonly record struct OutputFrame19(int Id,uint Present,double Capture,double Submit,double Submitted,double? Vblank);
public sealed record MotionReport19(OutputFrame19[] Rows,int Overflow,int InvalidClock,int Disjoint,
    int Unknown,int Repeated,int Reversed,int FrameLimit);

/// <summary>One GPU copy of a single synthetic sequence pixel per test frame. One CPU map
/// after the experiment. Only decoded local sequence numbers leave this class.</summary>
internal sealed class FrameTrace19:IDisposable
{
    private const int Capacity=2048;
    private readonly OutputFrame19[] _rows=new OutputFrame19[Capacity];
    private readonly ID3D11Texture2D _read;
    private int _n,_overflow,_disjoint,_invalid;
    private double _hz;
    private uint _last;
    public FrameTrace19(ID3D11Device device,double hz)
    {
        if(!double.IsFinite(hz) || hz<1)throw new ArgumentOutOfRangeException(nameof(hz));
        _hz=hz;
        _read=device.CreateTexture2D(new Texture2DDescription{
            Width=Capacity,Height=1,MipLevels=1,ArraySize=1,Format=Format.B8G8R8A8_UNorm,
            SampleDescription=new(1,0),Usage=ResourceUsage.Staging,CPUAccessFlags=CpuAccessFlags.Read});
    }

    public void Sample(ID3D11DeviceContext context,ID3D11Texture2D output)
    {
        if(_n>=Capacity)return;
        context.CopySubresourceRegion(_read,0,(uint)_n,0,0,output,0,new Box(8,8,0,9,9,1));
    }
    public void Mark(uint count,double capture,double submit,double returned)
    {
        if(_n==Capacity){_overflow++;return;}
        _rows[_n++]=new(0,count,capture,submit,returned,null);
        if(!(capture>0 && capture<=submit+.000001 && submit<=returned && count>0))_invalid++;
    }
    public void Observe(IDXGISwapChain1 chain)
    {
        if(_n==0)return;
        var r=chain.GetFrameStatistics(out var stats);
        if(r.Failure){_disjoint++;return;}
        if(stats.PresentCount==0 || stats.PresentCount==_last || stats.SyncQPCTime==0)return;
        _last=stats.PresentCount;
        double when=Estimate(stats.SyncQPCTime/(double)Stopwatch.Frequency,stats.PresentRefreshCount,stats.SyncRefreshCount,_hz);
        // Match only actual DXGI PresentCount observations. Never infer clocks for gaps.
        for(int i=_n-1;i>=0 && i>=_n-24;i--)
        {
            if(_rows[i].Present!=_last)continue;
            if(!double.IsFinite(when) || when<_rows[i].Submit-.0001 || when>_rows[i].Submit+.5){_invalid++;return;}
            _rows[i]=_rows[i] with {Vblank=when};
            return;
        }
    }

    internal static double Estimate(double sync,uint presented,uint refreshed,double hz)
    {
        int diff=unchecked((int)(presented-refreshed));
        return double.IsFinite(sync) && double.IsFinite(hz) && hz>=1 && Math.Abs((long)diff)<=hz?
            sync+diff/hz:double.NaN;
    }

    public MotionReport19 Finish(ID3D11DeviceContext context)
    {
        int unknown=0,repeated=0,reversed=0,last=0;
        if(_n>0)
        {
            var bits=context.Map(_read,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            try
            {
                for(int i=0;i<_n;i++)
                {
                    int id=PulseStamp19.Decode(unchecked((uint)Marshal.ReadInt32(bits.DataPointer,i*4)));
                    if(id==0)unknown++;
                    else
                    {
                        if(last==id)repeated++;
                        if(last>id)reversed++;
                        last=id;
                    }
                    _rows[i]=_rows[i] with {Id=id};
                }
            }
            finally{context.Unmap(_read,0);}
        }
        return new(_rows[.._n],_overflow,_invalid,_disjoint,unknown,repeated,reversed,Capacity);
    }
    public void Dispose()=>_read.Dispose();
}
