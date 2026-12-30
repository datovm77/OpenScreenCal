using SoftCal.App.Services;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Icc;
using SoftCal.Windows.ColorManagement;
using Xunit;

namespace SoftCal.App.Tests;

public class V11Tests
{
    private static double[][] Synthetic(double bias) =>
        RelativeRgb.Training.Select(k => new[] { k + bias, k + bias / 2, k + bias / 4 }).ToArray();

    [Fact]
    public void NeutralDisplayYieldsIdentity()
    {
        var result = V11Solver.Solve(CalibrationCurves.Identity, Synthetic(0));
        for (int c = 0; c < 3; c++) Assert.Equal(CalibrationCurves.Identity.Ramp(c), result.Ramp(c));
    }

    [Fact]
    public void RejectsBadTraining()
    {
        var data = Synthetic(1);
        data[3][1] = double.NaN;
        Assert.Throws<MeasurementException>(() => V11Solver.Solve(CalibrationCurves.Identity, data));
        Assert.Throws<MeasurementException>(() => V11Solver.Solve(CalibrationCurves.Identity, []));
    }

    [Fact]
    public void PilotIsIndependentAndNeedsAMargin()
    {
        Assert.True(RelativeTrial.IndependentPilot);
        var scores = new Dictionary<string,double> { ["base"]=.3, ["reduceG"]=.28, ["extraB"]=.4 };
        Assert.Equal("base", RelativeTrial.SelectCandidate(scores));
        scores["extraB"]=.25;
        Assert.Equal("extraB", RelativeTrial.SelectCandidate(scores));
        scores["reduceG"]=.2;
        Assert.Equal("reduceG", RelativeTrial.SelectCandidate(scores));
        scores["base"]=double.NaN;
        Assert.Throws<MeasurementException>(() => RelativeTrial.SelectCandidate(scores));
    }

    [Fact]
    public void OnlyTheExactVerifiedMhcProfileCanBeKept()
    {
        var basis = V11Solver.Solve(CalibrationCurves.Identity, Synthetic(1.2));
        Assert.NotEqual(basis.Red[40], basis.Blue[40]);
        foreach (var name in new[] { "base", "reduceG", "extraB" })
        {
            var curves = V11Solver.Alternative(basis, name);
            var profile = MhcTrial.Profile(curves, RgbPrimaries.Srgb, new DisplayLuminance(.1,400) { FullNits=250 }, "Test");
            var copy = IccReader.Read(IccWriter.Write(profile));
            Assert.Null(copy.Vcgt);
            Assert.NotNull(copy.Hardware);
            for (int c=0;c<3;c++) Assert.Equal(curves.Ramp(c),copy.Hardware.Curves[c]);
            Assert.Null(RelativeTrial.Accept(true,true,true,profile,CalibrationCurves.Identity));
            for (int k=0;k<8;k++)
            {
                var verified=RelativeTrial.Accept((k&1)!=0,(k&2)!=0,(k&4)!=0,profile,curves);
                if(k==7) Assert.Same(profile,verified!.Profile);
                else Assert.Null(verified);
            }
        }
    }
}
