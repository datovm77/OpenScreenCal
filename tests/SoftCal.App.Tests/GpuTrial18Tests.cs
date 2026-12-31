using System.Text.Json;
using SoftCal.App.Services;
using SoftCal.Core.Color;
using SoftCal.Core.Calibration;
using SoftCal.Core.Measurement;
using Xunit;

namespace SoftCal.App.Tests;

public sealed class GpuTrial18Tests
{
    private static Vec3[] Training()=>RelativeRgb.Training.Select(k=>new Vec3(k+.93,k+.72,k+.31)).ToArray();
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AllFourLanesUseTheSameInverse(bool reverse)
    {
        var model=RelativeRgb.Fit(Training());
        var lanes=new List<int>();
        var (input,patches)=RelativeTrial.Build18(model,reverse,(p,q,j,r)=>{Assert.Equal(reverse,r);lanes.Add(j);});
        Assert.Equal(104,patches.Length);
        Assert.Equal(26,input.Distinct().Count());
        for(int i=0;i<104;i+=4)
        {
            var p=input[i];
            Assert.All(input.Skip(i).Take(4),c=>Assert.Equal(p,c));
            Assert.Equal(new[]{0,1,2,3},lanes.Skip(i).Take(4));
            Assert.Equal(p,Assert.IsType<SolidPatch>(patches[i]).Color);
            var cell=model.Pixels(p,reverse);
            Assert.Equal(cell,Assert.IsType<RgbCellPatch>(patches[i+1]).Cell);
            Assert.Equal(cell,Assert.IsType<RgbCellPatch>(patches[i+3]).Cell);
            var tile=Assert.IsType<BlueNoisePatch>(patches[i+2]);
            Assert.Equal(reverse,tile.Reverse);
            for(int c=0;c<3;c++)
                Assert.Equal(cell.Sum(q=>q[c])*256,Enumerable.Range(0,4096).Sum(k=>tile.At(k%64,k/64)[c]));
        }
    }
}
