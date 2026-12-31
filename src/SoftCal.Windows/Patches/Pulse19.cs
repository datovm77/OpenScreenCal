using System.Diagnostics;
using SoftCal.Core.Measurement;
using Vortice.Mathematics;

namespace SoftCal.Windows.Patches;

// Drive the existing, already monitored patch window. Only change a strip outside
// the camera square. No measurements are taken during this bounded exercise.
public sealed partial class D3DPatchWindow
{
    private Pulse19? _pulse;
    public async Task<SourceFrame19[]> Motion19(CancellationToken token,double seconds=3)
    {
        token.ThrowIfCancellationRequested();
        var source=await ShowAsync(new SolidPatch(DeviceRgb.Gray(42)),token).ConfigureAwait(false);
        await FirstClearAsync(source,token).ConfigureAwait(false);
        if(!(seconds>=1 && seconds<=11))throw new ArgumentOutOfRangeException(nameof(seconds));
        var task=new TaskCompletionSource<SourceFrame19[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(()=>
        {
            if(_pulse!=null || _watch==null || _watch.Region.Y<32 || _hidden || Width<256)
                throw new MeasurementException("No unobstructed source for motion.");
            _pulse=new Pulse19(task,token,Width,seconds);
        },task.Task,ex=>task.TrySetException(ex));
        return await task.Task.WaitAsync(TimeSpan.FromSeconds(14),token).ConfigureAwait(false);
    }

    private sealed class Pulse19
    {
        private readonly TaskCompletionSource<SourceFrame19[]> _task;
        private readonly CancellationToken _token;
        private readonly uint[] _pattern;
        private readonly int _width;
        private readonly SourceFrame19[] _frames=new SourceFrame19[2048];
        private readonly long _start;
        private readonly double _seconds;

        private int _n;
        public Pulse19(TaskCompletionSource<SourceFrame19[]> task,CancellationToken token,int width,double seconds)
        {
            _task=task;_token=token;_width=width;_seconds=seconds;
            _pattern=new uint[width*32];
            for(int k=0;k<_pattern.Length;k++)
            {
                int i=k%width;
                _pattern[k]=0xff000000u | (uint)(28+i%32)*0x010101u;
            }
            _start=Stopwatch.GetTimestamp();
        }
        public void Draw(D3DPatchWindow window)
        {
            long ticks=Stopwatch.GetTimestamp();
            if(_token.IsCancellationRequested || ticks-_start>=_seconds*Stopwatch.Frequency || _n==_frames.Length)
            {
                window._pulse=null;
                if(_token.IsCancellationRequested)_task.TrySetCanceled(_token);
                else _task.TrySetResult(_frames[.._n]);
                return;
            }
            int id=_n+1;
            // Vary only a small low-contrast stripe and a sequence code.
            int x=id*7%(_width-48);
            for(int k=0;k<32;k++)
            {
                var row=_pattern.AsSpan(k*_width,_width);
                if(id>1)
                {
                    int old=(id-1)*7%(_width-48);
                    for(int i=old;i<old+48;i++)row[i]=0xff000000u|(uint)(28+i%32)*0x010101u;
                }
                row.Slice(x,48).Fill(0xff27384bu);
            }
            _pattern[_width*8+8]=PulseStamp19.Encode(id);
            window._context!.UpdateSubresource(new ReadOnlySpan<uint>(_pattern),window._patchTexture!,0,(uint)(_width*4),0,
                new Box(0,0,0,_width,32,1));
            double start=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
            window.PresentFrame();
            if(window._failingSinceTicks!=0)throw new MeasurementException("Source did not present.");
            _frames[_n++]=new(id,window._swapChain!.LastPresentCount,start,
                Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);
        }
    }
}
public readonly record struct SourceFrame19(int Id,uint Present,double Start,double End);
internal static class PulseStamp19
{
    public static uint Encode(int n)=>n is >=1 and <=2048 ? 0xffc18000u|(uint)n:throw new ArgumentOutOfRangeException(nameof(n));
    // Do not retain anything except the sequence number of our own stamped input.
    public static int Decode(uint pixel)
    {
        int candidate=(int)(pixel&4095);
        return candidate is >=1 and <=2048 && (pixel&0xffffff)==(Encode(candidate)&0xffffff)?candidate:0;
    }
}
