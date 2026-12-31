using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;

namespace SoftCal.App.Services;

internal sealed partial class RelativeTrial
{
    internal static bool CanPreview19(Batch[] turns,Matrix3 inv)
    {
        if(turns.Length!=2 || turns.Any(q=>q.Values.Length!=4*Targets.Length || q.Time.Length!=q.Values.Length))return false;
        var gaps=new List<Vec3>();
        var repeats=new List<Vec3>();
        for(int direction=0;direction<2;direction++)
        {
            var a=turns[direction];
            var native=new List<Vec3>();
            var blue=new List<Vec3>();
            var app=new List<Vec3>();
            for(int i=0;i<Targets.Length;i++)
            {
                var p=Targets[i]; var target=new Vec3(p.R,p.G,p.B);
                Vec3 At(Batch b,int k)=>Decode(inv*b.Values[i*4+k])-target;
                var x=At(a,0);var y=At(a,2);var baseline=At(a,1);
                if(!double.IsFinite(x.Sum+y.Sum+baseline.Sum) ||
                    (y.Map(Math.Abs)-x.Map(Math.Abs)).Max>.16 ||
                    Energy([Span(y)])-Energy([Span(x)])>.08 || Energy([y])-Energy([x])>.12 ||
                    Peak(y-baseline)>.28 || !(Math.Abs(a.Time[i*4]-a.Time[i*4+3])<=8))return false;
                blue.Add(y);native.Add(x);app.Add(baseline);
                gaps.Add(y-baseline);
                if(direction==1)repeats.Add(y-At(turns[0],2));
            }
            if(!(Energy(blue)<Energy(native) && Energy(blue)<=Energy(app)+.05))return false;
        }
        return Energy(gaps)<=.115 && Energy(repeats)<=.115 && repeats.All(x=>Peak(x)<=.28);
    }

    internal static bool MotionReady19(SourceFrame19[]? pulse,MotionReport19? motion,int rendered)
    {
        if(pulse==null || motion==null || pulse.Length is <10 or >2048 || rendered<10 ||
           motion.Overflow!=0 || motion.InvalidClock!=0 || motion.Reversed!=0 || motion.Rows.Length!=rendered ||
           motion.Disjoint<0 || motion.FrameLimit!=2048 || rendered>motion.FrameLimit)return false;
        int last=0,count=0,unknown=0,repeats=0;
        double previous=0;
        for(int i=0;i<pulse.Length;i++)
        {
            var source=pulse[i];
            if(source.Id!=i+1 || !(source.Start>=previous && source.End>=source.Start) ||
               !double.IsFinite(source.End))return false;
            previous=source.End;
        }
        previous=0;
        foreach(var r in motion.Rows)
        {
            if(!(previous<r.Capture && r.Capture<=r.Submit+.000001 && r.Submit<=r.Submitted) ||
               !double.IsFinite(r.Submitted) || r.Present==0)return false;
            previous=r.Capture;
            if(r.Id==0){unknown++;continue;}
            if(r.Id<last || r.Id>pulse.Length || r.Submit<pulse[r.Id-1].Start)return false;
            if(r.Id>last)count++;else repeats++;
            last=r.Id;
        }
        return count>=10 && unknown==motion.Unknown && repeats==motion.Repeated;
    }

}
