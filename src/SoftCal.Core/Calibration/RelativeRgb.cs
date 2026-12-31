using SoftCal.Core.Color;
using SoftCal.Core.Measurement;

namespace SoftCal.Core.Calibration;

/// <summary>V10 relative RGB. Fit from bracketed linear RAW primaries and the 17 training grays, converted to 2.2 code units.</summary>
public sealed class RelativeRgb
{
    static readonly int[] rank=[0,8,2,10,12,4,14,6,3,11,1,9,15,7,13,5];
    private static readonly int[] K = [16,20,24,27,30,32,35,38,40,42,45,48,51,54,58,61,64];
    public static IReadOnlyList<int> Training { get; } = Array.AsReadOnly(K);
    private readonly double[][] inverse;
    private RelativeRgb(double[][] values) => inverse = values;

    public static RelativeRgb Fit(IReadOnlyList<Vec3> decoded)
    {
        ArgumentNullException.ThrowIfNull(decoded);
        var h = decoded.ToArray();
        if (h.Length != K.Length || h.Any(v=>!double.IsFinite(v.Sum) || v.Min<=0 || v.Max>=255))
            throw new MeasurementException("Invalid training levels.");
        double[] FitAxis(int c)
        {
            int n=K.Length;
            var m=new double[n,n];var v=new double[n];
            for(int i=0;i<n;i++){m[i,i]=1;v[i]=h[i][c]-K[i];}
            int[] d=[1,-2,1];
            for(int i=0;i<n-2;i++)for(int j=0;j<3;j++)for(int q=0;q<3;q++)m[i+j,i+q]+=.18*d[j]*d[q];
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                double t=m[j,i]/m[i,i];
                for(int k=i;k<n;k++)m[j,k]-=t*m[i,k];
                v[j]-=t*v[i];
            }
            for(int i=n-1;i>=0;i--)
            {
                for(int j=i+1;j<n;j++)v[i]-=m[i,j]*v[j];
                v[i]/=m[i,i];
            }
            double[] x=[0,..K.Select(k=>(double)k),255],y=[0,..K.Select((k,i)=>k+v[i]),255];
            if (!Enumerable.Range(1,n+1).All(i=>y[i]-y[i-1]>.35*(x[i]-x[i-1]))) throw new MeasurementException("Unstable RGB inverse");
            return [..Enumerable.Range(0,256).Select(k=>{
                int hi=Array.FindIndex(y,j=>j>=k);
                if(k==0)return 0d;
                return x[hi-1]+(k-y[hi-1])*(x[hi]-x[hi-1])/(y[hi]-y[hi-1]);
            })];
        }
        return new([FitAxis(0),FitAxis(1),FitAxis(2)]);
    }
    /// <summary>True spatial correction for the application's own patches. The same threshold field drives RGB.</summary>
    public DeviceRgb[] Pixels(DeviceRgb p, bool flip = false)
    {
        int low=Math.Min(p.R,Math.Min(p.G,p.B)),high=Math.Max(p.R,Math.Max(p.G,p.B));
        double w=Math.Clamp(Math.Min((low-12)/8d,Math.Min((76-high)/12d,(48-high+low)/22d)),0,1);
        int[] u=[..Enumerable.Range(0,3).Select(i=>(int)Math.Floor(.5+16*w*Math.Clamp(inverse[i][p[i]]-p[i],-1.75,1.75)))];
        byte Code(int c,int r)=>checked((byte)((16*p[c]+u[c]+15-r)/16));
        return [..rank.Select(t=>flip?15-t:t).Select(r=>new DeviceRgb(Code(0,r),Code(1,r),Code(2,r)))];
    }

    // Each weight V10 can use is exactly one of i/8, j/12 or k/22.
    // Three 64-wide lookups reproduce the finite model without 3D interpolation.
    public int[][] PackedDoses17()
    {
        return Enumerable.Range(0,45*64).Select(i=>{
            int row=i/64,code=12+i%64;
            double w=row<9 ? row/8d : row<22 ? (row-9)/12d : (row-22)/22d;
            return Enumerable.Range(0,3).Select(c=>(int)Math.Floor(.5+16*w*
                Math.Clamp(inverse[c][code]-code,-1.75,1.75))).ToArray();
        }).ToArray();
    }

    /// <summary>Only the neutral axis can be sampled into independent 1D ramps. Verify this separately on the actual display.</summary>
    public CalibrationCurves NeutralProjection()
    {
        var table = Enumerable.Range(0,256).Select(i=>Pixels(DeviceRgb.Gray((byte)i))).ToArray();
        double[] Curve(int c)
        {
            var v=table.Select(x=>x.Average(p=>(double)p[c])).ToArray();
            for(int j=1;j<v.Length;j++)
                if(v[j]-v[j-1] is < .5 or > 1.5) throw new MeasurementException("Non-monotone or excessive RGB adjustment.");
            return v;
        }
        return new(Curve(0),Curve(1),Curve(2));
    }
}
