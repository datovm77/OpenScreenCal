using SoftCal.App.Services;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Icc;
using SoftCal.Windows.ColorManagement;
using Xunit;

namespace SoftCal.App.Tests;

public class MhcTrialTests
{
    [Fact]
    public void TestProfilePreservesRGBAndDoesNotStackVcgt()
    {
        var fit = RelativeRgb.Fit(RelativeRgb.Training.Select(k => new Vec3(k + .75, k + .25, k - .5)).ToArray());
        var curves = fit.NeutralProjection();
        var profile = MhcTrial.Profile(curves, RgbPrimaries.Srgb, DisplayLuminance.Typical, "Local test");
        var parsed = IccReader.Read(IccWriter.Write(profile));
        Assert.Null(parsed.Vcgt);
        Assert.NotNull(parsed.Hardware);
        Assert.Equal(Matrix3.Identity, parsed.Hardware.XyzMatrix);
        for (int c=0;c<3;c++) Assert.Equal(curves.Ramp(c), parsed.Hardware.Curves[c]);
    }

    [Fact]
    public void RejectsUnboundedOrReversedAdjustment()
    {
        var r = CalibrationCurves.Identity.Red.ToArray();
        r[40] = 43;
        var bad = CalibrationCurves.Identity with { Red = r };
        Assert.Throws<MeasurementStoppedException>(() => MhcTrial.Profile(bad, RgbPrimaries.Srgb, DisplayLuminance.Typical, "test"));
        r[40] = 38.75;
        Assert.Throws<MeasurementStoppedException>(() => MhcTrial.Profile(bad, RgbPrimaries.Srgb, DisplayLuminance.Typical, "test"));
    }
}
