using Vortice;
using Vortice.DXGI;

namespace SoftCal.Windows.Patches;

// Optimize multiple distant dirty rectangles only if they cover substantially less than
// their union. Never truncate a list. The full frame is always valid in ReportOnly.
internal sealed class Regions21
{
    private readonly Dirty20[] _parts=new Dirty20[12];
    private readonly RawRect[]?[] _cache=new RawRect[13][];
    private int _count;
    private bool _overflow;
    internal int Count=>_count;
    internal Dirty20 this[int i]=>_parts[i];
    internal long Pixels{get;private set;}
    internal void Reset(){_overflow=false;_count=0;Pixels=0;}
    internal void Add(int l,int t,int r,int b)
    {
        if(_overflow)return;
        if(_count==_parts.Length||l<0||t<0||r<=l||b<=t){_overflow=true;return;}
        for(int i=0;i<_count;){
            var p=_parts[i];
            if(l>=p.Right || t>=p.Bottom || r<=p.Left || b<=p.Top){i++;continue;}
            l=Math.Min(l,p.Left);t=Math.Min(t,p.Top);r=Math.Max(r,p.Right);b=Math.Max(b,p.Bottom);
            _parts[i]=_parts[--_count];i=0;
        }
        _parts[_count++]=new(true,1,l,t,r,b,0);
    }
    internal bool Contains(int x,int y)
    {
        for(int i=0;i<_count;i++){
            var r=_parts[i];
            if(x>=r.Left&&x<r.Right&&y>=r.Top&&y<r.Bottom)return true;
        }
        return false;
    }
    internal bool Use(Dirty20 union,int width,int height,bool continuous,long ticks,double hz,bool stamp)
    {
        if(_overflow || _count<2 || !union.Valid || union.Mode!=0 || union.Count<_count || !continuous ||
           ticks<=0 || !double.IsFinite(hz) || hz<=0 || ticks*hz>1.5e7 ||
           union.Left<0 || union.Top<0 || union.Right>width || union.Bottom>height || (stamp&&!Contains(8,8)))return false;
        Pixels=0;
        for(int i=0;i<_count;i++){
            var p=_parts[i];
            if(p.Right>width||p.Bottom>height)return false;
            Pixels+=(long)(p.Right-p.Left)*(p.Bottom-p.Top);
        }
        return 4*Pixels < 3L*(union.Right-union.Left)*(union.Bottom-union.Top);
    }
    internal PresentParameters Present()
    {
        var a=_cache[_count]??=new RawRect[_count];
        for(int i=0;i<_count;i++){
            var p=_parts[i];a[i]=new RawRect(p.Left,p.Top,p.Right,p.Bottom);
        }
        return new PresentParameters{DirtyRectangles=a};
    }
}
