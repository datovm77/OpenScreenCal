using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;

namespace SoftCal.App.Services;

internal sealed partial class RelativeTrial
{
    internal static int[] OpticalTargets19=>[96,160,128,160,96,128];

    internal static double JudgeProof19(Matrix3 inverse,Batch row)
    {
        int[] target=OpticalTargets19;
        if(row.Values.Length!=target.Length)throw new MeasurementException("Incomplete optical proof.");
        var errors=row.Values.Select((v,i)=>Peak(Decode(inverse*v)-Vec3.One*target[i])).ToArray();
        if(!errors.All(double.IsFinite))throw new MeasurementException("Nonfinite optical response.");
        return errors.Max();
    }

    private async Task CheckOptical19(Routes18 path,Glass18 glass,D3DPatchWindow owner,CancellationToken token)
    {
        int prior=_shots;_shots=0;
        rig.Presenter=path;
        try
        {
            guide.Stage(0,1,1,Zh?"实测覆盖层可见性":"Optical overlay proof");
            int[] targets=OpticalTargets19;
            int[] sources=targets.Select(k=>256-k).ToArray();
            var plan=targets.Select(G).ToArray();
            var patches=plan.Select(p=>(PatchSpec)new SolidPatch(p)).ToArray();
            for(int i=0;i<targets.Length;i++)
                path.Register(patches[i],G(sources[i]),4,false);
            var row=await Custom18("optical19",plan,patches,false,token);
            var peakError=JudgeProof19(_unmix,row);
            var receipts=path.Receipts.Skip(4).ToArray();
            bool passed=glass.Visible && _shots==10 && receipts.Length==10 && peakError<=5;
            progress.Report($"V21 · visible={passed} peak={peakError:F5}");
            if(!passed) throw new MeasurementException("Camera did not verify the requested overlay luminance.");
        }
        finally {rig.Presenter=owner;_shots=prior;}
    }
}
