using System.IO;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Icc;
using SoftCal.Windows.ColorManagement;
using System.Text.Json;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Displays;

namespace SoftCal.App.Services;

internal sealed record VerifiedMhc(IccProfile Profile, CalibrationCurves Curves);

internal sealed partial class RelativeTrial
{
    // Only these four colors vote. The 26 final targets remain held out.
    internal static readonly DeviceRgb[] Pilot =
        [new(40,56,36), new(42,58,36), new(40,58,36), new(42,56,36)];
    internal static bool IndependentPilot => !Pilot.Intersect(Targets).Any();

    internal static string SelectCandidate(IReadOnlyDictionary<string,double> scores)
    {
        if (scores.Count!=3 || !scores.ContainsKey("base") || !scores.ContainsKey("extraB") || !scores.ContainsKey("reduceG") || scores.Values.Any(x=>!double.IsFinite(x)))
            throw new MeasurementException("Invalid pilot scores.");
        var best=scores.MinBy(p=>p.Value);
        return scores["base"]-best.Value>.025 ? best.Key : "base";
    }

    private async Task<CalibrationCurves> TuneAsync(DisplayMonitor screen, string folder, IProgress<string> log,
        DisplayLuminance light, CalibrationCurves basis, CancellationToken token)
    {
        if (!IndependentPilot) throw new MeasurementException("Pilot colors overlap the holdout.");
        var candidates=new Dictionary<string,CalibrationCurves>();
        var rows=new Dictionary<string,Batch[]>();
        var start=await Read(Reference,false,null,token);
        var left=await Read(Pilot,false,null,token);
        foreach (string name in new[]{"base","reduceG","extraB"})
        {
            token.ThrowIfCancellationRequested();
            var curve=V11Solver.Alternative(basis,name);
            candidates.Add(name,curve);
            guide.Stage(0,candidates.Count,3,Zh?"V11 通道校正":"V11 channel fit");
            using (var trial=new MhcTrial(screen,curve,folder,log,light))
            {
                trial.Switch(true);
                await Task.Delay(1800,token);
                trial.Verify(true);
                rows.Add(name,[await Read(Pilot,false,null,token),await Read(Pilot,true,null,token)]);
                trial.Verify(true);
                trial.Switch(false);
            }
            await Task.Delay(1500,token);
        }
        var right=await Read(Pilot,true,null,token);
        if(!Stable(start,await Read(Reference,true,null,token),.20))
            throw new MeasurementException("V11: unstable pilot reference.");
        var scores=new Dictionary<string,double>();
        foreach(var (name,turns) in rows)
        {
            double loss=0,worst=0;
            foreach(var turn in turns)
            {
                var errors=new List<Vec3>();
                for(int i=0;i<Pilot.Length;i++)
                {
                    var f=(turn.Time[i]-left.Time[i])/(right.Time[i]-left.Time[i]);
                    if(f is not (>0 and <1)) throw new MeasurementException("Invalid pilot timing.");
                    var p=Pilot[i];
                    var target=new Vec3(p.R,p.G,p.B);
                    var initial=Decode(_unmix*(left.Values[i]*(1-f)+right.Values[i]*f))-target;
                    var error=Decode(_unmix*turn.Values[i])-target;
                    loss=Math.Max(loss,(error.Map(Math.Abs)-initial.Map(Math.Abs)).Max);
                    errors.Add(error);
                }
                worst=Math.Max(worst,Energy(errors));
            }
            scores[name]=worst+2*Math.Max(0,loss-.10);
        }
        var selected=SelectCandidate(scores);
        Archive?.Invoke("v11-fit",new{scores,selected,levels=RelativeRgb.Training});
        return candidates[selected];
    }

    internal static VerifiedMhc? Accept(bool guard,bool global,bool local, IccProfile tested, CalibrationCurves curves)
    {
        if(!guard || !global || !local || tested.Vcgt!=null || tested.Hardware is not {} hw) return null;
        return Enumerable.Range(0,3).All(c=>hw.Curves[c].SequenceEqual(curves.Ramp(c)))
            ? new VerifiedMhc(tested,curves) : null;
    }

    internal async Task<VerifiedMhc?> HardwareAsync(DisplayMonitor screen,string folder,IProgress<string> log,CancellationToken token)
    {
        if (!rig.Instrument.Capabilities.OutputIsLinear)
            throw new MeasurementException("Rear RAW unavailable.");
        var light=DisplayLuminance.Of(screen.DeviceName);
        if(!light.FullNits.HasValue) throw new MeasurementException("Missing full-frame luminance metadata.");
        var fit=await RunAsync(token).ConfigureAwait(false);
        var basis=V11Solver.Solve(fit.NeutralProjection(),_training);
        var lut=await TuneAsync(screen,folder,log,light,basis,token);
        IccProfile tested;
        token.ThrowIfCancellationRequested();
        var before=await Read(Reference,false,null,token);
        bool guard;
        using(var trial=new MhcTrial(screen,lut,folder,log,light))
        {
            tested=trial.TestedProfile;
            // Only solid unmodified device codes are sent during the five desktop blocks.
            // Neither the spatial renderer nor a GDI ramp is used in these blocks.
            var measured=await Evaluate(_unmix,null,false,token,mhc:trial);
            guard=measured.Guard;
            log.Report($"MHC2 optical · gray {measured.Gray:F4} · mixed {measured.Mixed:F4} · worst loss {measured.Worst:F4} · guard {guard}");
            trial.Verify(false);
        }
        await Task.Delay(1800,token).ConfigureAwait(false);
        guide.Stage(0,1,1,"SDR · 恢复复核");
        var end=await Read(Reference,true,null,token);
        double Delta(Batch a) => Energy(a.Values.Zip(end.Values,(x,y)=>Decode(x)-Decode(y)).Take(Grays.Length));
        var initial=_baseline!;
        bool global=Stable(initial,end,.2), local=Stable(before,end,.2);
        Archive?.Invoke("regression",new{initial,before,end,global,local,guard,fromStart=Delta(initial),fromSwitch=Delta(before),_shots});
        log.Report($"SDR_CHECK · fromStart={Delta(initial):F5} fromSwitch={Delta(before):F5} stable={global && local} shots={_shots}");
        return Accept(guard,global,local,tested,lut);
    }
}

internal static partial class MeasurementSession
{
    internal static Task<VerifiedMhc?> VerifyHardwareAsync(MeasurementRequest request,string folder,IProgress<string> log,CancellationToken token)
    {
        if (request.Simulated || !request.Contact || request.Phone?.Capabilities is not {Raw:true,ManualSensor:true} || request.Monitor==null)
            throw new MeasurementStoppedException("MHC2 requires a real SDR display and manual rear RAW.");
        MhcTrial.Preflight(request.Monitor);
        return RunGuardedAsync(request with{KeepCurves=true,HardwareTrial=true},log,new(),async (scope,ct)=>
        {
            if(scope.Guide==null) throw new MeasurementStoppedException("No placement guide.");
            var optical=new RelativeTrial(scope.Rig,log,scope.Guide)
            {
                RefreshRate=request.Monitor.RefreshRateHz,
                Archive=(key,value)=>{
                    using var f=new FileStream(Path.Combine(folder,key+".json"),FileMode.CreateNew,FileAccess.Write);
                    JsonSerializer.Serialize(f,value);
                }
            };
            return await optical.HardwareAsync(request.Monitor,folder,log,ct).ConfigureAwait(false);
        },token);
    }
}
