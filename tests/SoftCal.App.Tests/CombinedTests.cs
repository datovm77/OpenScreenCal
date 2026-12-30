using SoftCal.App.Services;
using SoftCal.Core.Calibration;
using SoftCal.Core.Measurement;
using SoftCal.Remote;
using Xunit;

namespace SoftCal.App.Tests;

// Synthetic frames and response curves. No hardware claims.
public sealed class CombinedTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void FourMarkersLocateNineCellsInRawAndYuv(int rotation)
    {
        const int width = 768, height = 576;
        int w = rotation % 180 == 0 ? 512 : 480, h = w * 5 / 8;
        var field = new byte[w * h * 4];
        Array.Fill(field, (byte)110);
        ScreenSurveySession.Markers(field, w, h);
        var plane = new byte[width * height];
        var chroma = new byte[plane.Length / 4];
        Array.Fill(chroma, (byte)128);
        for (var i = 0; i < w; i++)
        for (var j = 0; j < h; j++)
        {
            var x = i - w / 2;
            var y = j - h / 2;
            var (sx, sy) = rotation switch { 90 => (y, -x), 180 => (-x, -y), 270 => (-y, x), _ => (x, y) };
            var value = field[(j * w + i) * 4];
            plane[(sy + height / 2) * width + sx + width / 2] =
                value == 110 ? (byte)(80 + 20 * (3 * i / w) + 4 * (3 * j / h)) : value;
        }
        var processed = ScreenSurvey.MeasureYuv(plane, width, chroma, chroma, width / 2, 1, width, height, rotation);
        var raw = ScreenSurvey.MeasureRaw(plane.Select(v => (ushort)(v + 64)).ToArray(), width, new(0, 0, width, height),
            rotation, BayerLayout.Rggb, [64, 64, 64, 64], 319);
        foreach (var frame in new[] { raw, processed })
        {
            Assert.NotNull(frame);
            Assert.True(frame.Valid());
            Assert.Equal(80, frame.Cells[0].Green, 1);
            Assert.Equal(104, frame.Cells[4].Green, 1);
            Assert.Equal(128, frame.Cells[8].Green, 1);
        }
        Array.Clear(plane);
        Assert.Null(ScreenSurvey.MeasureYuv(plane, width, chroma, chroma, width / 2, 1, width, height, rotation));
    }

    [Fact]
    public void OffCenterResponseCanModerateButNeverAmplifyTheFrontSolution()
    {
        int[] codes = [96, 128, 160, 192, 224];
        double Center(double code) => Math.Pow(code / 255, 2.35);
        var zones = Enumerable.Range(0, 9).Select(i =>
            codes.Select(x => Math.Pow(x / 255.0, i == 4 ? 2.35 : 2.16)).ToArray()).ToArray();
        var guide = new SpatialGuide(codes, zones);
        var ramp = Enumerable.Range(0, 256).Select(i => 255 * Math.Pow(i / 255.0, 2.2 / 2.35)).ToArray();
        var front = new CalibrationCurves(ramp, ramp, ramp);
        var decision = guide.Choose(front, new(), Center);
        Assert.True(decision.Used);
        Assert.InRange(decision.Strength, .4, .85);
        Assert.True(decision.PredictedAfter < decision.PredictedBefore);
        Assert.True(decision.Curves.Red.SequenceEqual(decision.Curves.Red.Order()));
        var rejected = guide.Choose(front, new(), _ => .8);
        Assert.False(rejected.Used);
        Assert.Same(front, rejected.Curves);
        zones[2][1] = double.NaN;
        Assert.False(guide.Choose(front, new(), Center).Used);
    }

    [Fact]
    public void RawNormalizationCancelsVignettingAndRejectsDarkOrProcessedFrames()
    {
        int[] levels = [0, 96, 128, 160, 192, 224, 255];
        var fields = levels.ToDictionary(x => x, x => Enumerable.Range(0, 9).Select(i =>
            new SurveyCell(20, 2 + (100 + i) * Math.Pow(x / 255.0, 2.2), 20, 0)).ToArray());
        var guide = ScreenSurveyResult.Normalize(fields, true);
        Assert.NotNull(guide);
        Assert.Equal(guide.Zones[4][2], guide.Zones[8][2], 8);
        Assert.Null(ScreenSurveyResult.Normalize(fields, false));
        fields[255][2] = default;
        Assert.Null(ScreenSurveyResult.Normalize(fields, true));
    }
}
