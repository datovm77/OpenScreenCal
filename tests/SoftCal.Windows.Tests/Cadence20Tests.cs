using SoftCal.Windows.Patches;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class Cadence20Tests
{
    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(165)]
    [InlineData(240)]
    public void NativeRefreshAndDamageFallback(int hz)
    {
        var strip=new Dirty20(true,1,0,0,3200,33,0);
        long dt=(long)Math.Round(1e7/hz);
        Assert.True(strip.CanClip(3200,2000,true,dt,hz,true));
        Assert.False(strip.CanClip(3200,2000,false,dt,hz,true));
        Assert.False(strip.CanClip(3200,2000,true,dt*2,hz,true));
        Assert.False(strip.CanClip(3200,2000,true,0,hz,true));
        foreach(var bad in new[]{strip with {Mode=1},strip with {Count=0},strip with {Right=3201},strip with {Left=-1},
            strip with {Bottom=2000},strip with {Top=40},strip with {Valid=false}})
            Assert.False(bad.CanClip(3200,2000,true,dt,hz,false));
        var small=strip with {Left=128};
        Assert.False(small.CanClip(3200,2000,true,dt,hz,true));
        Assert.True(small.CanClip(3200,2000,true,dt,hz,false));
        for(int id=1;id<=hz*7;id++) Assert.Equal(id,PulseStamp19.Decode(PulseStamp19.Encode(id)));
    }
}
