using System.Text.Json;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Instruments;
using SoftCal.Core.Measurement;
using Xunit;

namespace SoftCal.Core.Tests.Calibration;

// Test vectors only. Identity and sRGB here do not describe a phone.
public sealed class ContactQualityTests
{
    private static Reading Sample(double v) => new(new SolidPatch(DeviceRgb.White), 1, 0, 1, .01,
        Vec3.One * v, default, default, 10, 0, 0, 1, 0);

    [Fact]
    public void ContactCheckRejectsLeakMotionOcclusionAndSaturation()
    {
        void Check(double white, double black, double last) =>
            ContactQuality.CheckPlacement(Sample(white), Sample(black), Sample(95), Sample(last), true);
        Check(180, 1, 95);
        Assert.Throws<MeasurementException>(() => Check(180, 25, 95));
        Assert.Throws<MeasurementException>(() => Check(180, 1, 125));
        Assert.Throws<MeasurementException>(() => Check(4, 1, 95));
        Assert.Throws<MeasurementException>(() => Check(250, 1, 95));
    }

    [Fact]
    public void IsolatedRedSpikeIsRemovedAndWorseTrialNeverWins()
    {
        var frames = Enumerable.Range(0, 10).Select(i => new FrameStats(i, i, 1, new(i == 3 ? 240 : 100, 1, 0), default, default, 80)).ToArray();
        Assert.Equal(9, ContactQuality.Filter(frames).Count);
        Assert.True(TrialQuality.Better(2, 1));
        Assert.False(TrialQuality.Better(1, 1.01));
        Assert.False(TrialQuality.Better(1, double.NaN));
    }

    [Fact]
    public void ReferenceRoundTripsAndRejectsUntrustedOrNonlinearInputs()
    {
        var m = RgbPrimaries.Srgb.RgbToXyz();
        var samples = Enumerable.Range(1, 6).Select(i => new ReferencePatch(Vec3.One * (i / 6.0),
            Xyz.FromVec3(m * (Vec3.One * (i / 6.0))))).ToArray();
        var data = new SensorReference("test", "test", "0", "front", "test", "RAW_SENSOR", [0, 0, 0, 0], 1023,
            m, "test", "synthetic", "test only", new DateOnly(2020, 1, 1), "test", 0, 1, "test", "sRGB",
            new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), Vec3.One, samples);
        var copy = SensorReference.Parse(JsonSerializer.Serialize(data, SensorReference.Json));
        Assert.Equal(0, copy.ValidationError(), 8);
        Assert.Equal(4915, copy.Cube().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Throws<InvalidDataException>(() => (copy with { Confidence = .1 }).Cube());
        Assert.Throws<InvalidDataException>(() => (copy with { Format = "YUV" }).Cube());
    }
}
