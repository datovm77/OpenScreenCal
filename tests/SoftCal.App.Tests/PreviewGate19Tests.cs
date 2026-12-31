using System.Text.Json;
using SoftCal.App.Services;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;
using Xunit;

namespace SoftCal.App.Tests;

public sealed class PreviewGate19Tests
{
    private static Vec3 Lum(double value)=>Vec3.One*Math.Pow(value/255,2.2);

    [Fact]
    public void UniformPatchOrIdenticalUnderlayCannotPass()
    {
        var p=RelativeTrial.OpticalTargets19;
        RelativeTrial.Batch Row(Func<int,int> map)=>new(new double[6],p.Select(k=>Lum(map(k))).ToArray(),Vec3.One);
        Assert.True(RelativeTrial.JudgeProof19(Matrix3.Identity,Row(t=>t))<.001);
        Assert.True(RelativeTrial.JudgeProof19(Matrix3.Identity,Row(t=>t+4))<5);
        Assert.True(RelativeTrial.JudgeProof19(Matrix3.Identity,Row(t=>256-t))>60);
        Assert.True(RelativeTrial.JudgeProof19(Matrix3.Identity,Row(t=>128))>30);
        var row=Row(t=>t);
        row.Values[3]=new Vec3(double.NaN,1,1);
        Assert.Throws<MeasurementException>(()=>RelativeTrial.JudgeProof19(Matrix3.Identity,row));
    }

    [Fact]
    public void RequireUniqueNonStaleMotion()
    {
        var src=Enumerable.Range(1,20).Select(i=>new SourceFrame19(i,(uint)(i+30),i,i+.002)).ToArray();
        var items=src.Select(s=>new OutputFrame19(s.Id,s.Present,s.Start+.003,s.Start+.004,s.Start+.005,null)).ToArray();
        var trace=new MotionReport19(items,0,0,0,0,0,0,2048);
        Assert.True(RelativeTrial.MotionReady19(src,trace,items.Length));
        Assert.False(RelativeTrial.MotionReady19(src,trace with {InvalidClock=1},items.Length));
        Assert.False(RelativeTrial.MotionReady19(src,trace,0));
        Assert.False(RelativeTrial.MotionReady19(src,trace with {Rows=items.Select(t=>t with {Id=1}).ToArray(),Repeated=19},items.Length));
        items[0]=items[0] with {Id=9};
        Assert.False(RelativeTrial.MotionReady19(src,trace,items.Length));
    }

    [Fact]
    public void RequiresPairedBenefitBeforePreview()
    {
        var target=RelativeTrial.Build18(SoftCal.Core.Calibration.RelativeRgb.Fit(
            SoftCal.Core.Calibration.RelativeRgb.Training.Select(k=>new Vec3(k,k,k)).ToArray()),false,(_,_,_,_)=>{}).Inputs;
        RelativeTrial.Batch Model(double improvement)
        {
            var q=target.Select((p,i)=>{
                double residual=i%4==0?.9:i%4==2?improvement:.1;
                return new Vec3(p.R,p.G,p.B).Map(k=>Math.Pow((k+residual)/255,2.2));}).ToArray();
            return new(Enumerable.Range(1,104).Select(k=>(double)k).ToArray(),q,Vec3.One);
        }
        var good=Model(.105);var bad=Model(.55);
        var roundtrip=JsonSerializer.Deserialize<RelativeTrial.Batch>(JsonSerializer.Serialize(good))!;
        Assert.True(RelativeTrial.CanPreview19([good,roundtrip],Matrix3.Identity));
        Assert.False(RelativeTrial.CanPreview19([good,bad],Matrix3.Identity));
        Assert.False(RelativeTrial.CanPreview19([good],Matrix3.Identity));
        good.Values[2]=Lum(70);
        Assert.False(RelativeTrial.CanPreview19([good,roundtrip],Matrix3.Identity));
    }
}
