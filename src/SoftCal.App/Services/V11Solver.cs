using SoftCal.Core.Calibration;
using SoftCal.Core.Measurement;
namespace SoftCal.App.Services;

internal static class V11Solver
{
    internal static CalibrationCurves Build(Func<int,int,double> dose)
    {
        double[] Channel(int c)
        {
            var a=Enumerable.Range(0,256).Select(k=>k-dose(c,k)).ToArray();
            if(a[0]!=0 || a[255]!=255 || Enumerable.Range(1,255).Any(i =>
                !double.IsFinite(a[i]) || Math.Abs(a[i]-i)>1.76 || a[i]-a[i-1] is <.5 or >1.5))
                throw new MeasurementException("Unsafe V11 curve");
            return a;
        }
        return new(Channel(0),Channel(1),Channel(2));
    }
    // Keep well clear of half-code boundaries. Use the 17 training grays only.
    public static CalibrationCurves Solve(CalibrationCurves old, double[][] neutral)
    {
        var levels=RelativeRgb.Training;
        if(neutral.Length!=levels.Count || neutral.Any(x=>x.Length!=3 || x.Any(v=>!double.IsFinite(v) || v<=0 || v>=255)))throw new MeasurementException("Missing training");
        var table=new double[3,256];
        for(int c=0;c<3;c++)
        {
            double Offset(double at)
            {
                int hi=1;
                while(hi<levels.Count-1 && levels[hi]<at)hi++;
                int a=levels[hi-1],b=levels[hi];
                var u=neutral[hi-1][c]-a;
                return u+Math.Clamp((at-a)/(b-a),0,1)*(neutral[hi][c]-b-u);
            }
            double[] candidates=[..Enumerable.Range(-28,57).Where(i=>Math.Abs(Math.Abs(i%16)-8)>=2).Select(i=>i/16d)];
            int n=candidates.Length,zero=Array.IndexOf(candidates,0d);
            var parent=new int[77,n];
            var loss=Enumerable.Repeat(double.PositiveInfinity,n).ToArray();
            loss[zero]=0;
            static double Sq(double v)=>v*v;
            for(int k=13;k<=76;k++)
            {
                var next=Enumerable.Repeat(double.PositiveInfinity,n).ToArray();
                double w=Math.Max(0,Math.Min(1,Math.Min((k-12)/8d,(76-k)/12d)));
                for(int j=0;j<n;j++)
                {
                    if(k==76 && j!=zero)continue;
                    double s=candidates[j],step=Math.Floor(s+.5),v=k-old[c][k];
                    double e=step-w*Offset(k-step);
                    double cost=Sq(e)+.06*Sq(s-v)+.02*Sq(step-v)+.1*Sq(Math.Max(e,0));
                    for(int q=0;q<n;q++)
                    {
                        double gap=candidates[q]-s;
                        if(Math.Abs(gap)>.375)continue;
                        double val=loss[q]+.025*(Math.Abs(step-Math.Floor(candidates[q]+.5))+.5*Sq(gap))+cost;
                        if(val<next[j]){next[j]=val;parent[k,j]=q;}
                    }
                }
                loss=next;
            }
            if(!double.IsFinite(loss[zero]))throw new MeasurementException("No monotone path");
            int index=zero;
            for(int k=76;k>=13;k--){table[c,k]=candidates[index];index=parent[k,index];}
        }
        return Build((c,k)=>table[c,k]);
    }
    // Local candidates must win on independent backgrounds before the full desktop check.
    public static CalibrationCurves Alternative(CalibrationCurves a,string action)
    {
        if(action=="base")return a;
        int ch=action=="reduceG"?1:action=="extraB"?2:throw new ArgumentException(nameof(action));
        int center=ch==1?57:36;
        return Build((c,k)=>{
            double s=k-a[c][k];
            if(c!=ch)return s;
            double weight=Math.Clamp((9-Math.Abs(k-center))/8d,0,1);
            double wanted=ch==1?Math.Min(.3125,s):Math.Max(.6875,s);
            return s+(wanted-s)*weight;
        });
    }
}
