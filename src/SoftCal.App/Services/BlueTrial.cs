using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Displays;
using SoftCal.Windows.Patches;

namespace SoftCal.App.Services;

internal sealed class Routes18(D3DPatchWindow owner,Glass18 glass)
    : IPatchPresenter,IPatchWatch,IPatchCoverageStart
{
    private readonly Dictionary<PatchSpec,(DeviceRgb input,int route,bool reverse)> _map=new(ReferenceEqualityComparer.Instance);
    public List<Receipt18> Receipts { get; }=[];
    private PresentedPatch? _source;
    private int _stamp;
    public void AfterProbe()=>_stamp=14;
    public void Register(PatchSpec patch,DeviceRgb p,int route,bool reverse)=>_map.Add(patch,(p,route,reverse));
    public async Task<PresentedPatch> ShowAsync(PatchSpec patch,CancellationToken token)
    {
        var (p,route,reverse)=_map.TryGetValue(patch,out var match)?match:patch is SolidPatch solid?
            (solid.Color,0,false):throw new MeasurementException("Unknown desktop stimulus.");
        if(route is <0 or >4 || (route==4 && patch is not SolidPatch))
            throw new MeasurementException("Invalid route.");
        var source=route<2?patch:new SolidPatch(p);
        _source=await owner.Stamped18(source,++_stamp,token);
        var receipt=await glass.Paint(_source,patch,owner.Region18(source),_stamp,route,reverse,token);
        Receipts.Add(receipt);
        return new(patch,_source.Sequence,receipt.ReadySeconds);
    }
    public Task<double?> FirstClearAsync(PresentedPatch patch,CancellationToken token)=>
        owner.FirstClearAsync(_source??throw new MeasurementException("No source."),token);
    public Task<string?> DisturbanceAsync(double from,double until,CancellationToken ct)
    {
        if(!glass.Visible)throw new MeasurementException("Overlay lost.");
        return owner.DisturbanceAsync(from,until,ct);
    }
    public Task<double?> WaitUntilClearAsync(double seconds,double timeout,CancellationToken ct)=>
        owner.WaitUntilClearAsync(seconds,timeout,ct);
}

internal sealed partial class RelativeTrial
{
    internal static (DeviceRgb[] Inputs,PatchSpec[] Patches) Build18(RelativeRgb model,bool reverse,
        Action<PatchSpec,DeviceRgb,int,bool> register)
    {
        var points=new List<DeviceRgb>();var patches=new List<PatchSpec>();
        foreach(var p in Targets)
        {
            var cell=model.Pixels(p,reverse);
            PatchSpec[] q=[new SolidPatch(p),new RgbCellPatch(cell),
                new BlueNoisePatch(cell.Sum(v=>v.R)*256,cell.Sum(v=>v.G)*256,cell.Sum(v=>v.B)*256,reverse),
                new RgbCellPatch(cell)];
            for(int j=0;j<q.Length;j++)
            {
                register(q[j],p,j,reverse);
                points.Add(p);patches.Add(q[j]);
            }
        }
        return (points.ToArray(),patches.ToArray());
    }
    private Task<Batch> Custom18(string name,DeviceRgb[] plan,PatchSpec[] patches,bool reverse,CancellationToken token)
        => Read(plan,reverse,null,token,exact:patches);

    internal async Task<int[][]> VerifyBlueAsync(DisplayMonitor monitor,CancellationToken token)
    {
        if(!rig.Instrument.Capabilities.OutputIsLinear || rig.Presenter is not D3DPatchWindow owner)
            throw new MeasurementException("A rear RAW sensor and SDR output are required.");
        var model=await RunAsync(token);
        var nodes=model.PackedDoses17();
        var before=await Read(Reference,false,null,token);
        var measured=new List<Batch>();
        var initial=_baseline??throw new MeasurementException("Missing baseline.");
        if(!Stable(initial,before,.20))throw new MeasurementException("Unstable reference.");
        using(var glass=Glass18.Desktop21(monitor,nodes))
        {
            try
            {
                await glass.Ready(token);
                var test=new Routes18(owner,glass);
                var trial=Build18(model,false,test.Register);
                foreach(int k in new[]{0,2,3,1})
                {
                    var shown=await test.ShowAsync(trial.Patches[k],token);
                    if(!glass.Visible || await test.FirstClearAsync(shown,token)==null)
                        throw new MeasurementException("Source coverage unavailable.");
                }
                await CheckOptical19(test,glass,owner,token);
                var path=new Routes18(owner,glass);
                path.AfterProbe();
                rig.Presenter=path;
                _shots=0;
                foreach(bool reverse in new[]{false,true})
                {
                    guide.Stage(0,reverse?2:1,2,Zh?"V21 桌面逐色复测":"V21 desktop check");
                    var (input,patches)=Build18(model,reverse,path.Register);
                    var row=await Read(input,reverse,null,token,exact:patches);
                    measured.Add(row);
                    var e=Enumerable.Range(0,4).Select(k=>Energy(Targets.Select((p,i)=>
                        Decode(_unmix*row.Values[4*i+k])-new Vec3(p.R,p.G,p.B)))).ToArray();
                    progress.Report($"V21 · Gamma 2.2 RMS · {(Zh?"原始":"Before")} {e[0]:F4} → {(Zh?"桌面":"Desktop")} {e[2]:F4}");
                }
                if(_shots!=216 || path.Receipts.Count!=216 || glass.Error!=null || glass.Frames!=230 ||
                   path.Receipts.Where((r,i)=>r.Stamp!=15+i || r.CheckedPixels!=4096).Any() ||
                   !CanPreview19(measured.ToArray(),_unmix))
                    throw new MeasurementException("V21 color verification failed.");
                rig.Presenter=owner;
                guide.Stage(0,1,1,Zh?"检查实时刷新":"Checking desktop updates");
                glass.StartContinuous(syntheticBurst:true);
                var source=await owner.Motion19(token);
                await Task.Delay(120,token);
                glass.Dispose();
                if(glass.Error!=null || !MotionReady19(source,glass.MotionReport,checked((int)glass.Presented)))
                    throw new MeasurementException("V21 frame verification failed.");
            }
            finally {rig.Presenter=owner;}
        }
        var after=await Read(Reference,true,null,token);
        var end=await Read(Reference,false,null,token);
        if(!Stable(initial,end,.20) || !Stable(before,after,.20) || !Stable(after,end,.20))
            throw new MeasurementException(Zh?"显示漂移超出范围，请充分预热后重试。":"Display drift exceeded the limit. Warm up the display and try again.");
        return nodes;
    }
}

internal static partial class MeasurementSession
{
    internal static Task<int[][]> VerifyBlueAsync(MeasurementRequest request,IProgress<string> log,CancellationToken token)
    {
        if(request.Simulated || !request.Contact || request.Phone?.Capabilities is not { Raw:true,ManualSensor:true } ||
           request.Monitor is not {} screen || screen.AdvancedColor is not { AdvancedColorActive:false,BitsPerColorChannel:8 })
            throw new MeasurementStoppedException("V21 requires rear RAW and an 8-bit SDR desktop.");
        MhcTrial.Preflight(screen);
        return RunGuardedAsync(request with{KeepCurves=true,HardwareTrial=true,BlueTrial=true},log,new(),async (scope,ct)=>
        {
            if(scope.Guide==null)throw new MeasurementStoppedException("Missing phone guide.");
            var trial=new RelativeTrial(scope.Rig,log,scope.Guide){RefreshRate=screen.RefreshRateHz};
            return await trial.VerifyBlueAsync(screen,ct).ConfigureAwait(false);
        },token);
    }
}
