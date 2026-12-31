using System.Diagnostics;
using System.Runtime.InteropServices;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Displays;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace SoftCal.Windows.Patches;

public sealed partial class D3DPatchWindow
{
    private int _stamp18;
    public PatchRect Region18(PatchSpec patch)=>PatchRasterizer.Rect(LayoutOf(patch),Width,Height);
    public async Task<PresentedPatch> Stamped18(PatchSpec source,int stamp,CancellationToken token)
    {
        _stamp18=stamp;
        try{return await ShowAsync(source,token).ConfigureAwait(false);}
        finally{_stamp18=0;}
    }
}

public sealed record Receipt18(long Sequence,int Stamp,int Route,bool Reverse,long CaptureTicks,
    double SourceSeconds,double ReadySeconds,int CheckedPixels,bool Copied,int SourceCode=-1,int TargetCode=-1);

/// <summary>Windows.Graphics.Capture on the monitor's adapter. One owner thread for messages,
/// D3D and DXGI. No posted frame queue. Only the explicit optical test reads a small tile.</summary>
public sealed partial class Glass18 : IDisposable
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern nint CreateWindowExW(uint style,string cls,string title,uint flags,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint w);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint w,uint c,byte alpha,uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint w,uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint w,out uint affinity);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint w,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    private readonly DisplayMonitor _screen;
    private readonly int[][] _packed;
    private readonly bool _usePacked;
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake=new(false);
    private volatile bool _stop;
    private volatile Exception? _error;
    private volatile Request? _ticket;
    private readonly TaskCompletionSource<bool> _ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private sealed record Request(PresentedPatch Source,PatchSpec Target,PatchRect Rect,int Stamp,int Route,bool Reverse)
    {
        public readonly TaskCompletionSource<Receipt18> Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private bool _disposed;
    public Exception? Error=>_error;
    public bool Visible=>Running && Volatile.Read(ref _visible)!=0 && IsWindowVisible(Volatile.Read(ref _visible));
    private volatile bool _continuous;
    private bool _recordMotion;
    public MotionReport19? MotionReport { get; private set; }
    private double _streamStarted;
    private double _lastSignal;
    private double _workerBeat;
    public double WorkerSilence=>Now()-Volatile.Read(ref _workerBeat);
    public long Presented=>Interlocked.Read(ref _presented);
    public double IdleSeconds=>Now()-Volatile.Read(ref _lastSignal);
    public void HideImmediately()
    {
        var h=Volatile.Read(ref _visible);
        if(h!=0)ShowWindowAsync(h,0);
    }
    private long _presented;
    private long _copies;
    private long _slow;
    private double _maxAge;
    private double _sumAge;
    private double _first;
    private double _last;
    private long _drawStartBytes;
    private long _streamBytes;
    private readonly double[] _ages=new double[2048];
    private static double Percentile(double[] a,long n,double fraction)
    {
        int count=(int)Math.Min(n,a.Length);
        if(count==0)return 0;
        var sorted=a[..count];Array.Sort(sorted);
        return sorted[(int)Math.Ceiling(fraction*count)-1];
    }
    private nint _visible;
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd,int cmd);
    public bool Running=>!_stop && _worker.IsAlive;
    private readonly bool _native21;
    private bool _ecoActive,_ecoRequested;
    private double? _interval20;
    private readonly bool _fast20,_deep20,_damage20;

    private int _clipped20;
    private int _replaced20,_partial20,_full20,_invalid20;
    private Dirty20 _bounds20;
    public object? Rate20 {get;private set;}
    public void StartContinuous(bool syntheticBurst=false)
    {
        if(!_ready.Task.IsCompletedSuccessfully || _ticket!=null || !Running || _continuous)
            throw new InvalidOperationException("Stream cannot start.");
        if(syntheticBurst && Frames!=230)throw new InvalidOperationException("Optical sequence not complete.");
        Begin20(syntheticBurst);
    }
    private void Begin20(bool syntheticBurst)
    {
        _recordMotion=syntheticBurst;
        _streamStarted=Now();
        Volatile.Write(ref _lastSignal,_streamStarted);
        _continuous=true;_wake.Set();
    }
    private static unsafe void Expose(nint window,PixelBounds b)
    {
        if(!SetWindowPos(window,-1,b.X,b.Y,b.Width,b.Height,0x50) ||
           !PInvoke.GetClientRect(new HWND((void*)window),out var area) ||
           area.right-area.left!=b.Width || area.bottom-area.top!=b.Height)
           throw new MeasurementException("Overlay bounds mismatch.");
    }
    public long DroppedStale {get;private set;}
    public long Frames {get;private set;}
    private static double Now()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    // Maintain native resolution, leave the actual cadence to the monitor and DXGI.
    public static Glass18 Desktop21(DisplayMonitor screen,int[][] nodes)=>new(screen,nodes);
    private Glass18(DisplayMonitor screen,int[][] nodes)
    {
        _screen=screen;_packed=nodes;_usePacked=false;
        _fast20=_deep20=_damage20=_native21=screen.RefreshRateHz is >60 && OperatingSystem.IsWindowsVersionAtLeast(10,0,26100);
        _interval20=_native21?1:null;
        _worker=new Thread(Loop){IsBackground=true,Name="SDR desktop compositor"};
        _worker.Start();
    }
    public Task Ready(CancellationToken token)=>_ready.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
    public async Task<Receipt18> Paint(PresentedPatch source,PatchSpec target,PatchRect rect,
        int stamp,int route,bool reverse,CancellationToken token)
    {
        if(_stop || Error!=null || _ticket!=null)throw new MeasurementException("Capture session is not ready.");
        var request=new Request(source,target,rect,stamp,route,reverse);
        _ticket=request;
        _wake.Set();
        return await request.Done.Task.WaitAsync(TimeSpan.FromSeconds(3),token).ConfigureAwait(false);
    }

    private void Loop()
    {
        nint window=0;
        try
        {
            PInvoke.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041) || !GraphicsCaptureSession.IsSupported() ||
               _screen.AdvancedColor is not {AdvancedColorActive:false,BitsPerColorChannel:8})
                throw new NotSupportedException("SDR capture unavailable.");
            var b=_screen.Bounds;
            var (f,a,o)=PatchCoverWatch.FindOutput(_screen.DeviceName);
            using var factory=f;
            using var adapter=a;
            using var output=o;
            D3D11.D3D11CreateDevice(adapter,DriverType.Unknown,DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1,FeatureLevel.Level_11_0],out var gpu,out ID3D11DeviceContext immediate).CheckError();
            using var device=gpu!;
            using var context=immediate!;
            using(var dx=device.QueryInterface<IDXGIDevice1>())dx.MaximumFrameLatency=1;
            // TOPMOST | NOACTIVATE | TOOLWINDOW | TRANSPARENT | LAYERED. No keyboard focus or input capture.
            window=CreateWindowExW(0x080800A8u,"STATIC","OpenScreenCal SDR",0x80000000,b.X,b.Y,b.Width,b.Height,0,0,0,0);
            if(window==0 || !SetLayeredWindowAttributes(window,0,255,2) || !SetWindowDisplayAffinity(window,0x11) ||
               !GetWindowDisplayAffinity(window,out var affinity) || affinity!=0x11)
                throw new MeasurementException("Cannot exclude overlay from monitor capture.");
            var description=new SwapChainDescription1{
                Width=(uint)b.Width,Height=(uint)b.Height,Format=Format.B8G8R8A8_UNorm,
                SampleDescription=new(1,0),BufferUsage=Usage.RenderTargetOutput,BufferCount=_deep20?3u:2u,
                Scaling=Scaling.None,SwapEffect=_damage20?SwapEffect.FlipSequential:SwapEffect.FlipDiscard,AlphaMode=AlphaMode.Ignore,
                Flags=SwapChainFlags.FrameLatencyWaitableObject};
            using var swap=factory.CreateSwapChainForHwnd(device,window,description,null,null);
            using var chain=swap.QueryInterface<IDXGISwapChain2>();
            using var permit=new PresentPermit19(chain,_deep20?2u:1u);
            using var back=swap.GetBuffer<ID3D11Texture2D>(0);
            using var rtv=device.CreateRenderTargetView(back);
            using var shader=new SceneShader19(device,b.Width,b.Height,_packed,_usePacked);
            using var sample=device.CreateTexture2D(new Texture2DDescription{
                Width=64,Height=64,MipLevels=1,ArraySize=1,Format=Format.B8G8R8A8_UNorm,
                SampleDescription=new(1,0),Usage=ResourceUsage.Staging,CPUAccessFlags=CpuAccessFlags.Read});
            using var winrt=CaptureInterop18.Project(device);
            var item=CaptureInterop18.Monitor(_screen.Handle);
            if(item.Size.Width!=b.Width || item.Size.Height!=b.Height)throw new MeasurementException("Capture size mismatch.");
            using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(winrt,DirectXPixelFormat.B8G8R8A8UIntNormalized,2,item.Size);
            using var session=pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled=false;
            Rate20=CaptureRate20.Set(session,_interval20);
            void Wake(){if(!_stop)try{_wake.Set();}catch(ObjectDisposedException){}}
            pool.FrameArrived+=(_,_)=>Wake();
            item.Closed+=(_,_)=>
            {
                _error=new MeasurementException("Monitor capture ended.");
                _ticket?.Done.TrySetException(_error);_stop=true;
                try{_wake.Set();}catch(ObjectDisposedException){}
            };
            using var cache=new SourceCache(device,context,shader,rtv,b.Width,b.Height);
            session.StartCapture();
            _ready.TrySetResult(true);
            using var held=new PendingFrame();
            using var native=_native21?Native21.TryCreate(pool):null;
            long last=0;long previousDrop=-1;
            double verifyAt=0;
            bool visible=false;
            double hz=_screen.RefreshRateHz is >0 and double rate ? rate:60;
            using var trace=new FrameTrace19(device,hz);
            while(!_stop)
            {
                while(PInvoke.PeekMessage(out var msg,HWND.Null,0,0,PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
                {
                    PInvoke.TranslateMessage(msg);PInvoke.DispatchMessage(msg);
                }
                if(GetAsyncKeyState(27)<0)throw new OperationCanceledException();
                Volatile.Write(ref _workerBeat,Now());
                _wake.WaitOne(80);
                if(_stop)break;
                var ticket=_ticket;
                bool live=_continuous;
                if(live && _native21 && !_ecoRequested){
                    _ecoRequested=true;
                    _ecoActive=Eco21.Request(); // A declined scheduling hint must never drop a frame.
                }
                if(ticket==null && !live)
                {
                    // ShowAsync returns only after frame statistics. Preserve a capture that
                    // arrived before the corresponding optical request, without filling the pool.
                    if(Newest(pool) is {} fresh)held.Replace(fresh);
                    continue;
                }
                if(live && Now()>=verifyAt)
                {
                    verifyAt=Now()+1;
                    if(!GetWindowDisplayAffinity(window,out var check) || check!=0x11 ||
                        !DisplayEnumerator.List().Any(m=>m.Handle==_screen.Handle && m.Bounds==b &&
                         m.DeviceName==_screen.DeviceName && m.AdvancedColor==_screen.AdvancedColor &&
                         m.Edid!=null && _screen.Edid!=null && m.Edid.SequenceEqual(_screen.Edid)))
                        throw new MeasurementException("Monitor changed during preview.");
                }
                if(_recordMotion)trace.Observe(swap);
                if(!permit.TryEnter()){_wake.Set();continue;}
                var reader=live?native:null;
                if(reader!=null)held.TakeNewest(null)?.Dispose();
                using var lease=new Native21.Lease(reader);
                var frame=reader==null?held.TakeNewest(Newest(pool)):null;
                using var release=frame;
                using var surface=frame?.Surface;
                bool replaced=false;
                using var texture=reader!=null?reader.Get(b.Width,b.Height,out replaced):
                    surface!=null?CaptureInterop18.Unwrap(surface):null;
                if(replaced){DroppedStale++;_replaced20++;}
                if(texture==null)continue;
                if((frame!=null && (frame.ContentSize.Width!=b.Width || frame.ContentSize.Height!=b.Height)) ||
                   !GetWindowDisplayAffinity(window,out affinity) || affinity!=0x11)
                    throw new MeasurementException("Display or overlay changed.");
                double observed=Now();
                long ticks=reader?.Ticks??frame!.SystemRelativeTime.Ticks;
                if(ticks<=last || (live && ticks/1e7<_streamStarted)){DroppedStale++;continue;}
                if(live)
                {
                    // Normal preview has no staging or readback. A strictly bounded synthetic
                    // burst also stores a single sequence word per frame for deferred audit.
                    // Capture pool size is two. Drain the newer frame before binding.
                    long delta=ticks-last;
                    last=ticks;
                    Dirty20? clip=null;
                    if(_recordMotion || _damage20){
                        var bounds=reader!=null?reader.Dirty(null):frame==null?default:Dirty20.Read(frame);
                        if(bounds.Mode!=0)throw new MeasurementException("Expected complete monitor frames.");
                        if(!bounds.Valid)_invalid20++;
                        else if(bounds.Left==0 && bounds.Top==0 && bounds.Right==b.Width && bounds.Bottom==b.Height)_full20++;
                        else {
                            _partial20++;_bounds20=bounds;
                            if(_damage20 && bounds.CanClip(b.Width,b.Height,_presented>0 && previousDrop==DroppedStale,delta,hz,_recordMotion))
                            {clip=bounds;_clipped20++;}
                        }
                        previousDrop=DroppedStale;
                    }
                    var input=cache.Get(texture,out bool usedCopy);
                    if(_native21)shader.Stream21(context,input,rtv,clip);
                    else shader.Draw(context,input,rtv,0,0,false,false,clip);
                    if(!visible){Expose(window,b);visible=true;_visible=window;}
                    if(_recordMotion)trace.Sample(context,back);
                    double at=Now();
                    uint sync=_fast20?0u:1u;
                    var status=clip is {} rect ? swap.Present1(sync,PresentFlags.None,new PresentParameters{
                        DirtyRectangles=[new(rect.Left,rect.Top,rect.Right,rect.Bottom)]}) : swap.Present(sync,PresentFlags.None);
                    if(status.Code!=0 || !IsWindowVisible(window))
                        throw new MeasurementException("Live overlay present failed.");
                    double returned=Now();
                    permit.Submitted();
                    if(_recordMotion)
                    {
                        trace.Mark(swap.LastPresentCount,observed,at,returned);
                        trace.Observe(swap);
                    }
                    if(_presented==0){_first=at;_drawStartBytes=GC.GetAllocatedBytesForCurrentThread();}
                    _streamBytes=GC.GetAllocatedBytesForCurrentThread()-_drawStartBytes;
                    _last=at;
                    Interlocked.Increment(ref _presented);
                    Volatile.Write(ref _lastSignal,Now());
                    if(usedCopy)_copies++;
                    double age=1000*(at-observed);
                    _ages[(_presented-1)%_ages.Length]=age;
                    if(age>2000/hz)_slow++;
                    _maxAge=Math.Max(_maxAge,age);
                    _sumAge+=age;
                    continue;
                }
                if(ticket==null || !SourceStamp(context,texture,sample,ticket.Stamp)){DroppedStale++;continue;}
                last=ticks;
                var r=ticket.Rect;
                int sourceCode=-1,targetCode=-1;
                bool copied=ticket.Route<2 || ticket.Route==4;
                if(copied)context.CopyResource(back,texture);
                else
                {
                    var srv=cache.Get(texture,out copied);
                    shader.Draw(context,srv,rtv,r.X,r.Y,ticket.Reverse,ticket.Route==3);
                }
                if(ticket.Route==4)
                {
                    sourceCode=((SolidPatch)ticket.Source.Patch).Color.R;
                    targetCode=((SolidPatch)ticket.Target).Color.R;
                    OpticalMarker19.Draw(context,rtv,ticket.Rect,sourceCode,targetCode);
                }
                VerifyTile(context,back,sample,ticket);
                if(!visible){Expose(window,b);visible=true;_visible=window;}
                var result=swap.Present(1,PresentFlags.None);
                if(result.Code!=0 || !IsWindowVisible(window) || DwmFlush()!=0)
                    throw new MeasurementException("Overlay not presented.");
                permit.Submitted();
                Frames++;
                _ticket=null;
                ticket.Done.TrySetResult(new Receipt18(ticket.Source.Sequence,ticket.Stamp,ticket.Route,
                    ticket.Reverse,ticks,ticket.Source.PresentTimeSeconds,Now(),4096,copied,sourceCode,targetCode));
            }
            if(_recordMotion)
            {
                trace.Observe(swap);
                MotionReport=trace.Finish(context);
            }
        }
        catch(Exception ex){_error=ex;_ready.TrySetException(ex);_ticket?.Done.TrySetException(ex);}
        finally
        {
            _stop=true;
            _visible=0;
            if(window!=0)DestroyWindow(window);
            _wake.Dispose();
        }
    }

    private sealed class PendingFrame:IDisposable
    {
        private Direct3D11CaptureFrame? _frame;
        public void Replace(Direct3D11CaptureFrame fresh){_frame?.Dispose();_frame=fresh;}
        public Direct3D11CaptureFrame? TakeNewest(Direct3D11CaptureFrame? fresh)
        {
            if(fresh!=null)Replace(fresh);
            var current=_frame;_frame=null;return current;
        }
        public void Dispose()=>_frame?.Dispose();
    }

    private Direct3D11CaptureFrame? Newest(Direct3D11CaptureFramePool pool)
    {
        var frame=pool.TryGetNextFrame();
        if(frame==null)return null;
        try
        {
            if(pool.TryGetNextFrame() is {} newer){frame.Dispose();frame=newer;DroppedStale++;_replaced20++;}
            return frame;
        }
        catch{frame.Dispose();throw;}
    }

    private static bool SourceStamp(ID3D11DeviceContext context,ID3D11Texture2D input,ID3D11Texture2D sample,int stamp)
    {
        context.CopySubresourceRegion(sample,0,0,0,0,input,0,new Box(8,8,0,9,9,1));
        var map=context.Map(sample,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
        try{return (Marshal.ReadInt32(map.DataPointer)&0xffffff)==(0xc10000|stamp);}
        finally{context.Unmap(sample,0);}
    }
    private static unsafe void VerifyTile(ID3D11DeviceContext context,ID3D11Texture2D image,ID3D11Texture2D sample,Request ticket)
    {
        var r=ticket.Rect;int x=r.X+((r.Width/2-32)&~63),y=r.Y+((r.Height/2-32)&~63);
        context.CopySubresourceRegion(sample,0,0,0,0,image,0,new Box(x,y,0,x+64,y+64,1));
        var map=context.Map(sample,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
        try
        {
            for(int j=0;j<64;j++)
            for(int i=0;i<64;i++)
            {
                var p=ticket.Target switch {
                    SolidPatch q=>q.Color,
                    RgbCellPatch q=>q.Cell[(j&3)*4+(i&3)],
                    BlueNoisePatch q=>q.At(i,j),
                    _=>throw new MeasurementException("Unexpected stimulus.")};
                var ptr=(byte*)map.DataPointer+j*map.RowPitch+4*i;
                if(ptr[0]!=p.B || ptr[1]!=p.G || ptr[2]!=p.R)throw new MeasurementException("GPU tile mismatch.");
            }
        }
        finally{context.Unmap(sample,0);}
    }
    public void Dispose()
    {
        if(_disposed)return;
        _stop=true;
        try{_wake.Set();}catch(ObjectDisposedException){}
        if(!_worker.Join(4500))
        {
            if(_visible!=0)ShowWindowAsync(_visible,0);
            throw new MeasurementException("Overlay thread did not stop.");
        }
        _disposed=true;
    }
    private sealed class SourceCache(ID3D11Device device,ID3D11DeviceContext context,SceneShader19 shader,
        ID3D11RenderTargetView output,int width,int height):IDisposable
    {
        private readonly Dictionary<nint,ID3D11ShaderResourceView> _views=[];
        private ID3D11Texture2D? _scratch;
        public ID3D11ShaderResourceView Get(ID3D11Texture2D texture,out bool copied)
        {
            var desc=texture.Description;
            if(desc.Width!=width || desc.Height!=height || desc.Format!=Format.B8G8R8A8_UNorm)
                throw new MeasurementException("Unexpected capture format.");
            copied=(desc.BindFlags&BindFlags.ShaderResource)==0;
            if(copied)
            {
                desc.BindFlags=BindFlags.ShaderResource;desc.MiscFlags=ResourceOptionFlags.None;
                _scratch??=device.CreateTexture2D(desc);
                context.CopyResource(_scratch,texture);texture=_scratch;
            }
            if(!_views.TryGetValue(texture.NativePointer,out var view))
            {
                if(_views.Count>=4)throw new MeasurementException("Unstable capture pool.");
                view=device.CreateShaderResourceView(texture);
                _views.Add(texture.NativePointer,view);
                shader.Validate(context,view,output);
            }
            return view;
        }
        public void Dispose(){foreach(var v in _views.Values)v.Dispose();_scratch?.Dispose();}
    }
}
