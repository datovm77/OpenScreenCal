using SoftCal.Core.Instruments;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;
using Xunit;
using SoftCal.Instruments.Simulated;
using SoftCal.App.Services;

namespace SoftCal.App.Tests;

public class RelativeRgbTests
{
    [Fact]
    public void NeutralFitIsIdentityAndDoesNotChangeSaturatedColors()
    {
        var model = RelativeRgb.Fit(RelativeRgb.Training.Select(k => Vec3.One * k).ToArray());
        var projection = model.NeutralProjection();
        for (int c = 0; c < 3; c++) Assert.Equal(CalibrationCurves.Identity.Ramp(c), projection.Ramp(c));
        foreach (var p in new[] { DeviceRgb.White, DeviceRgb.Black, new DeviceRgb(47,40,42) })
            Assert.All(model.Pixels(p), x => Assert.Equal(p, x));
    }

    [Fact]
    public void BothPhasesKeepSameMeanAndConserveUnmodifiedSurround()
    {
        var model = RelativeRgb.Fit(RelativeRgb.Training.Select(k => new Vec3(k+.75, k+.25,k-.5)).ToArray());
        var p = DeviceRgb.Gray(41);
        var cell = model.Pixels(p);
        var flip = model.Pixels(p, true);
        var bgra = new byte[20 * 24 * 4];
        var r = PatchRasterizer.Render(new RgbCellPatch(cell),20,24,bgra,new PatchLayout(.5,.5,.5));
        for (int y=0;y<24;y++)
        for (int x=0;x<20;x++)
        {
            var color = r.Contains(x,y) ? cell[((y-r.Y)%4)*4+(x-r.X)%4] : DeviceRgb.Black;
            var i = (20*y+x)*4;
            Assert.Equal(color, new DeviceRgb(bgra[i+2],bgra[i+1],bgra[i]));
        }
        var lut = model.NeutralProjection();
        for (int c=0;c<3;c++)
        {
            Assert.Equal(cell.Sum(x=>(int)x[c]),flip.Sum(x=>(int)x[c]));
            Assert.Equal(cell.Average(x=>(double)x[c]),lut[c][41]);
        }
        Assert.Equal(40.25,lut.Red[41]);
        Assert.Equal(40.75,lut.Green[41]);
        Assert.Equal(41.5,lut.Blue[41]);
        var cyan = new DeviceRgb(41,128,128);
        Assert.All(model.Pixels(cyan), x=>Assert.Equal(cyan,x));
    }

    [Fact]
    public void BadTrainingIsRejected()
    {
        Assert.Throws<MeasurementException>(()=>RelativeRgb.Fit([]));
        var points = RelativeRgb.Training.Select(k => Vec3.One * k).ToArray();
        points[6] = new Vec3(1,2,3);
        Assert.Throws<MeasurementException>(()=>RelativeRgb.Fit(points));
        points[6] = new Vec3(double.NaN,2,3);
        Assert.Throws<MeasurementException>(()=>RelativeRgb.Fit(points));
    }

    [Fact]
    public async Task VirtualRearReadsApplicationAndDesktopIndependently()
    {
        var token = TestContext.Current.CancellationToken;
        var display = new SimulatedDisplay(new SimulatedDisplayOptions { Gamma = new Vec3(2.16, 2.18, 2.19), OutputBits = 12 });
        var camera = new SimulatedCamera(new SimulatedCameraOptions
        {
            Response = CameraResponse.Linear, ColorCorrection = Matrix3.Identity,
            ReadNoise = 0.05, ShotNoise = 0.05, Sensitivity = 21, RoiPixelCount = 100000
        });
        await using var fake = new SimulatedRig(display, camera, new SimulatedRigOptions { ReportActualExposure = true });
        await using var rig = new MeasurementRig(fake, fake, new RoiSpec(), streamCancellation: token) { Contact = true };
        var trial = new RelativeTrial(rig, new Progress<string>(), new ContactGuide());
        var model = await trial.RunAsync(token);
        int loads = 0;
        var result = await trial.VerifyDesktopAsync(model.NeutralProjection(), curves =>
        {
            loads++;
            display.SetGpuLut([curves.Ramp(0),curves.Ramp(1),curves.Ramp(2)]);
            return true;
        }, token);
        Assert.Equal(5,loads);
        Assert.True(result.Passed);
        Assert.True(result.Error < .2);
        var noAction = await trial.VerifyDesktopAsync(model.NeutralProjection(), _ => true, token);
        Assert.False(noAction.Passed);
    }
}
