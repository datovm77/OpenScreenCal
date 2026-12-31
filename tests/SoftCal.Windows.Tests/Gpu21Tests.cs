using System.Runtime.InteropServices;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Measurement;
using SoftCal.Windows.Patches;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class Gpu21Tests(ITestOutputHelper output)
{
    [Fact]
    public void SeparateUpdateRegionsNeverLosePixels()
    {
        var split=new Regions21();
        var all=new Dirty20(true,2,0,0,3200,2000,0);
        bool Use()=>split.Use(all,3200,2000,true,60606,165,true);
        split.Add(0,0,3200,33);split.Add(0,1967,3200,2000);
        Assert.True(Use());
        Assert.Equal(2,split.Present().DirtyRectangles!.Length);
        Assert.Equal(3200*66,split.Pixels);
        Assert.False(split.Contains(8,1200));
        Assert.False(split.Use(all,3200,2000,false,60606,165,true));
        Assert.False(split.Use(all,3200,2000,true,120000,165,true));
        Assert.False(split.Use(all with {Mode=1},3200,2000,true,60606,165,true));
        split.Add(10,20,50,1988);
        Assert.Equal(1,split.Count);
        Assert.False(Use());
        split.Reset();
        for(int i=0;i<13;i++)split.Add(0,i*50,100,i*50+10);
        Assert.False(split.Use(all with{Count=13},3200,2000,true,60606,165,true));
        split.Reset();
        split.Add(0,0,30,20);split.Add(0,1980,3300,2000);
        Assert.False(Use());
    }

    // Partial compute groups in both dimensions, nontrivial staging RowPitch.
    private const int W = 137, H = 103;
    private static Texture2DDescription Frame(BindFlags flags) => new()
    {
        Width = W, Height = H, ArraySize = 1, MipLevels = 1,
        Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0), BindFlags = flags
    };

    private static Dirty20 Box(int x, int y, int r, int b) => new(true, 1, x, y, r, b, -1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarpStreamKeepsAbsoluteNoisePhaseAndExactCpuPixelsAcrossViewChanges(bool packed)
    {
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0], out var gpu, out ID3D11DeviceContext immediate).CheckError();
        using var device = gpu!;
        using var dc = immediate!;
        var model = RelativeRgb.Fit(RelativeRgb.Training.Select(k =>
            new Vec3(k + .625, k - .375, k + 1.25)).ToArray());
        using var scene = new SceneShader19(device, W, H, model.PackedDoses17(), packed);
        using var a = device.CreateTexture2D(Frame(BindFlags.ShaderResource));
        using var b = device.CreateTexture2D(Frame(BindFlags.ShaderResource));
        using var first = device.CreateShaderResourceView(a);
        using var second = device.CreateShaderResourceView(b);
        using var target = device.CreateTexture2D(Frame(BindFlags.RenderTarget));
        using var outputView = device.CreateRenderTargetView(target);
        scene.Validate(dc, first, outputView);
        scene.Validate(dc, second, outputView);
        var desc = Frame(BindFlags.None);
        desc.Usage = ResourceUsage.Staging;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = device.CreateTexture2D(desc);
        Dirty20?[] sequence =
        [
            null, Box(3, 5, 47, 22), Box(73, 59, 130, 93), Box(95, 71, W, H),
            Box(21, 29, 112, 83), Box(63, 63, 64, 64), Box(0, 0, 1, H), null,
            null, Box(W - 1, H - 1, W, H), Box(5, 101, W, H), Box(17, 25, 80, 90), null
        ];

        // The CPU reconstructs each blue threshold from the original model,
        // avoiding any other shader work on the stream's dedicated context.
        var samples = new Dictionary<int, BlueNoisePatch>();
        var pixels = new int[W * H];
        var expected = new int[pixels.Length];
        var actual = new int[pixels.Length];
        int corrected = 0;
        for (int f = 0; f < sequence.Length; ++f)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            var clip = sequence[f];
            for (int i = 0; i < pixels.Length; ++i)
            {
                int x = i % W, y = i / W;
                if (clip is { } box && (x < box.Left || y < box.Top || x >= box.Right || y >= box.Bottom))
                {
                    // Any accidental full-frame redraw must corrupt the result.
                    pixels[i] = unchecked((int)0xffdae7ef);
                    continue;
                }
                int v = (x + 13 * y + 7 * f) % 29;
                byte r = (byte)((x + y) % 7 == 0 ? 155 + v : 25 + v);
                byte g = (byte)(52 - v), blue = (byte)(23 + v);
                int rgb = (r << 16) | (g << 8) | blue;
                pixels[i] = unchecked((int)0xff000000) | rgb;
                if (!samples.TryGetValue(rgb, out var sample))
                {
                    var cell = model.Pixels(new DeviceRgb(r, g, blue), false);
                    sample = new BlueNoisePatch(cell.Sum(p => p.R) * 256, cell.Sum(p => p.G) * 256,
                        cell.Sum(p => p.B) * 256, false);
                    samples.Add(rgb, sample);
                }
                var c = sample.At(x, y);
                expected[i] = unchecked((int)0xff000000) | (c.R << 16) | (c.G << 8) | c.B;
                if (expected[i] != pixels[i]) corrected++;
            }
            bool even = (f & 1) == 0;
            dc.UpdateSubresource(new ReadOnlySpan<int>(pixels), even ? a : b, 0, W * 4, 0, null);
            scene.Stream21(dc, even ? first : second, outputView, clip);
            dc.CopyResource(staging, target);
            var m = dc.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                for (int y = 0; y < H; ++y)
                    Marshal.Copy(m.DataPointer + checked(y * (int)m.RowPitch), actual, y * W, W);
            }
            finally { dc.Unmap(staging, 0); }
            for (int i = 0; i < actual.Length; ++i)
                if (actual[i] != expected[i])
                    Assert.Fail($"frame={f}, x={i % W}, y={i / W}, expected {expected[i]:X8}, got {actual[i]:X8}");
        }
        Assert.True(corrected > 0);
        var views = new ID3D11ShaderResourceView[1];
        var targets = new ID3D11RenderTargetView[1];
        dc.PSGetShaderResources(0, views);
        dc.OMGetRenderTargets(1, targets, out var depth);
        Assert.Null(views[0]);
        Assert.Null(targets[0]);
        Assert.Null(depth);
        dc.ClearState();
        output.WriteLine($"WARP packed={packed}, frames={sequence.Length}, BGRA bytes={sequence.Length * W * H * 4}, corrected={corrected}");
    }
}
