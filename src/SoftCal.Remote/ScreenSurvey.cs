namespace SoftCal.Remote;

/// <summary>All coordinates are fractions of the upright camera view. Only region statistics leave the phone.</summary>
public readonly record struct SurveyPoint(double X, double Y);
public readonly record struct SurveyCell(double Red, double Green, double Blue, double Clipped);
public sealed record SurveyFrame(SurveyPoint[] Corners, SurveyCell[] Cells, bool Raw)
{
    public bool Valid() => Corners is { Length: 4 } && Cells is { Length: 9 }
        && Corners.All(p => p.X is > 0 and < 1 && p.Y is > 0 and < 1)
        && Cells.All(c => double.IsFinite(c.Red + c.Green + c.Blue) && c.Clipped is >= 0 and <= 1);
}

/// <summary>Locate four bright fiducials, reject excessive tilt and project an interior 3×3 grid.</summary>
public static class ScreenSurvey
{
    public const double Inset = .06;
    private const int Width = 192, Height = 144;

    public static SurveyFrame? MeasureYuv(ReadOnlySpan<byte> y, int stride, ReadOnlySpan<byte> u, ReadOnlySpan<byte> v,
        int chromaStride, int chromaPixel, int width, int height, int rotation)
    {
        Span<byte> preview = stackalloc byte[Width * Height];
        for (var j = 0; j < Height; j++)
        for (var i = 0; i < Width; i++)
            preview[j * Width + i] = y[(int)((j + .5) * height / Height) * stride + (int)((i + .5) * width / Width)];

        var corners = Locate(preview, rotation);
        if (corners is null) return null;
        var cells = new SurveyCell[9];
        for (var k = 0; k < cells.Length; k++)
        {
            var rect = Yuv420Statistics.ToFrame(Zone(corners, k), rotation, width, height);
            cells[k] = Cell(Yuv420Statistics.Measure(y, stride, u, v, chromaStride, chromaPixel, rect, 0));
        }
        return new(corners, cells, false);
    }

    public static SurveyFrame? MeasureRaw(ReadOnlySpan<ushort> raw, int stride, FrameRect field, int rotation,
        BayerLayout layout, ReadOnlySpan<double> black, double white)
    {
        Span<byte> preview = stackalloc byte[Width * Height];
        var green = layout is BayerLayout.Rggb or BayerLayout.Bggr ? 1 : 0;
        var gain = 255 / (white - black[green]);
        for (var j = 0; j < Height; j++)
        for (var i = 0; i < Width; i++)
        {
            var x = (field.X + (int)((i + .5) * field.Width / Width)) & ~1;
            var y = (field.Y + (int)((j + .5) * field.Height / Height)) & ~1;
            preview[j * Width + i] = (byte)Math.Clamp((raw[y * stride + x + green] - black[green]) * gain, 0, 255);
        }
        var corners = Locate(preview, rotation);
        if (corners is null) return null;
        var cells = new SurveyCell[9];
        for (var k = 0; k < cells.Length; k++)
        {
            var r = Yuv420Statistics.ToFrame(Zone(corners, k), rotation, field.Width, field.Height);
            var rect = new FrameRect((field.X + r.X) & ~1, (field.Y + r.Y) & ~1, r.Width, r.Height);
            cells[k] = Cell(RawStatistics.Measure(raw, stride, rect, 0, layout, black, white));
        }
        return new(corners, cells, true);
    }

    private static SurveyCell Cell(RegionStatistics stats) => new(stats.Red.Mean, stats.Green.Mean, stats.Blue.Mean,
        Math.Max(stats.Red.Clipped, Math.Max(stats.Green.Clipped, stats.Blue.Clipped)));

    // Flood fill on a small scratch plane, never on the original sensor buffer.
    private static SurveyPoint[]? Locate(Span<byte> pixels, int rotation)
    {
        var center = 0;
        for (var j = -4; j < 4; j++)
        for (var i = -4; i < 4; i++)
            center += pixels[(Height / 2 + j) * Width + Width / 2 + i];
        // The black moat isolates each marker even on the white reference screen.
        var threshold = Math.Max(10, center / 64 * .55);
        var result = new SurveyPoint[4];
        var areas = new int[4];
        Span<int> queue = stackalloc int[Width * Height];
        ReadOnlySpan<int> offsets = [-1, 1, -Width, Width];
        for (var index = 0; index < pixels.Length; index++)
        {
            if (pixels[index] < threshold) continue;
            pixels[index] = 0;
            queue[0] = index;
            int count = 1, xmin = Width, xmax = 0, ymin = Height, ymax = 0;
            for (var head = 0; head < count; head++)
            {
                int current = queue[head], x = current % Width, y = current / Width;
                xmin = Math.Min(xmin, x);
                xmax = Math.Max(xmax, x);
                ymin = Math.Min(ymin, y);
                ymax = Math.Max(ymax, y);
                foreach (var delta in offsets)
                {
                    var n = current + delta;
                    if ((uint)n >= (uint)pixels.Length || pixels[n] < threshold || Math.Abs(n % Width - x) > 1) continue;
                    pixels[n] = 0;
                    queue[count++] = n;
                }
            }

            var w = xmax - xmin + 1;
            var h = ymax - ymin + 1;
            if (xmin < 2 || ymin < 2 || xmax >= Width - 2 || ymax >= Height - 2 ||
                w is < 3 or > 20 || h is < 3 or > 20 || count < .59 * w * h || (double)w / h is < .48 or > 2.1) continue;
            double fx = (xmin + xmax + 1.0) / (2 * Width), fy = (ymin + ymax + 1.0) / (2 * Height);
            var p = rotation switch
            {
                90 => new SurveyPoint(1 - fy, fx),
                180 => new SurveyPoint(1 - fx, 1 - fy),
                270 => new SurveyPoint(fy, 1 - fx),
                _ => new SurveyPoint(fx, fy),
            };
            var q = (p.X < .5 ? 0 : 1) + (p.Y < .5 ? 0 : 2);
            if (count > areas[q])
            {
                areas[q] = count;
                result[q] = p;
            }
        }

        if (areas.Min() < 9 || areas.Max() > areas.Min() * 2.4) return null;
        var a = result[0];
        var b = result[1];
        var c = result[2];
        var d = result[3];
        var top = b.X - a.X;
        var left = c.Y - a.Y;
        var aspect = top / left * (rotation is 90 or 270 ? .75 : 4.0 / 3);
        if (top < .39 || left < .17 || aspect is < .85 or > 2.65 ||
            Math.Abs(b.Y - a.Y) > .12 * left || Math.Abs(c.Y - d.Y) > .12 * left ||
            Math.Abs(a.X - c.X) > .10 * top || Math.Abs(b.X - d.X) > .10 * top ||
            Math.Abs((d.X - c.X) / top - 1) > .12 || Math.Abs((d.Y - b.Y) / left - 1) > .12) return null;
        var density = areas.Average() / (Width * Height * top * left);
        return density is >= .0018 and <= .009 ? result : null;
    }

    private static RegionSpec Zone(SurveyPoint[] corners, int k)
    {
        var a = corners[0];
        var b = corners[1];
        var c = corners[2];
        var d = corners[3];
        // Projective transform of the unit square onto the four marker centres.
        var u = .1 + .4 * (k % 3);
        var v = .1 + .4 * (k / 3);
        var dx = a.X - b.X - c.X + d.X;
        var dy = a.Y - b.Y - c.Y + d.Y;
        var det = (b.X - d.X) * (c.Y - d.Y) - (b.Y - d.Y) * (c.X - d.X);
        var g = (dx * (c.Y - d.Y) - dy * (c.X - d.X)) / det;
        var h = (dy * (b.X - d.X) - dx * (b.Y - d.Y)) / det;
        double Project(double first, double second, double third) =>
            (first * (1 - u - v) + second * (1 + g) * u + third * (1 + h) * v) / (1 + g * u + h * v);
        return new RegionSpec(Project(a.X, b.X, c.X), Project(a.Y, b.Y, c.Y),
            .065 * (b.X - a.X), .065 * (c.Y - a.Y), 0);
    }
}
