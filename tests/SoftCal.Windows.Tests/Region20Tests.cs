using System.Runtime.InteropServices;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Windows.Patches;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class Region20Tests(ITestOutputHelper output)
{
    // Odd dimensions force the comparison to respect the staging row pitch.
    private const int Width = 137, Height = 103;
    private static readonly Dirty20[] Regions =
    [
        new(true, 1, 3, 5, 48, 40, 0),
        new(true, 1, 71, 53, 128, 90, 0),  // disjoint
        new(true, 1, 93, 67, Width, Height, 0), // overlaps the preceding change
        new(true, 1, 27, 29, 105, 81, 0), // crosses both 64-pixel boundaries
        new(true, 1, 63, 63, 64, 64, 0),
        new(true, 1, 0, 0, 1, Height, 0),
        new(true, 1, 5, 101, Width, Height, 0),
        new(true, 2, 11, 7, 133, 89, 0),
        new(true, 1, 0, 0, Width, Height, 0),
        new(true, 1, 17, 25, 80, 90, 0)
    ];

    private static bool Inside(Dirty20 region, int x, int y) =>
        x >= region.Left && x < region.Right && y >= region.Top && y < region.Bottom;

    private static int Color(int x, int y, int frame)
    {
        // Keep most pixels in the dithered range, with a second set outside it.
        int value = (x + 13 * y + 7 * frame) % 29;
        int red = (x + y) % 7 == 0 ? 150 + value : 25 + value;
        return unchecked((int)0xff000000) | (red << 16) | ((52 - value) << 8) | (23 + value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConsecutiveClipsMatchWholeFramesByteForByte(bool packed, bool corrected)
    {
        var table = corrected
            ? RelativeRgb.Fit(RelativeRgb.Training.Select(k => new Vec3(k + .625, k - .375, k + 1.25))
                .ToArray()).PackedDoses17()
            : Enumerable.Range(0, 45 * 64).Select(_ => new int[3]).ToArray();
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0], out var graphics, out ID3D11DeviceContext immediate).CheckError();
        using var device = graphics!;
        using var context = immediate!;
        using var scene = new SceneShader19(device, Width, Height, table, packed);
        var desc = new Texture2DDescription
        {
            Width = Width, Height = Height, ArraySize = 1, MipLevels = 1,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
            BindFlags = BindFlags.ShaderResource
        };
        using var source = device.CreateTexture2D(desc);
        using var input = device.CreateShaderResourceView(source);
        desc.BindFlags = BindFlags.RenderTarget;
        using var complete = device.CreateTexture2D(desc);
        using var partial = device.CreateTexture2D(desc);
        using var fullView = device.CreateRenderTargetView(complete);
        using var clipView = device.CreateRenderTargetView(partial);
        scene.Validate(context, input, fullView);
        scene.Validate(context, input, clipView);
        desc.BindFlags = BindFlags.None;
        desc.Usage = ResourceUsage.Staging;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = device.CreateTexture2D(desc);

        var pixels = new int[Width * Height];
        var expected = new int[pixels.Length];
        var actual = new int[pixels.Length];
        void Read(ID3D11Texture2D texture, int[] data)
        {
            context.CopyResource(staging, texture);
            var m = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(m.DataPointer + checked(y * (int)m.RowPitch), data, y * Width, Width);
            }
            finally { context.Unmap(staging, 0); }
        }
        const int ox = -37, oy = 19;
        int frames = 0;
        foreach (bool app in new[] { false, true })
        foreach (bool reverse in new[] { false, true })
        {
            // Restart from a full frame when the phase changes. Within each
            // sequence the unmodified areas have to retain exactly that phase.
            for (int frame = 0; frame <= Regions.Length; frame++)
            {
                TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
                Dirty20? clip = frame == 0 ? null : Regions[frame - 1];
                for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    if (!clip.HasValue || Inside(clip.Value, x, y))
                        pixels[y * Width + x] = Color(x, y, frame);
                context.UpdateSubresource(new ReadOnlySpan<int>(pixels), source, 0, Width * 4, 0, null);
                scene.Draw(context, input, clipView, ox, oy, reverse, app, clip);
                // Full draw second also catches a leaked scissor or viewport.
                scene.Draw(context, input, fullView, ox, oy, reverse, app);
                Read(complete, expected);
                Read(partial, actual);
                bool changed = false;
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (actual[i] != expected[i])
                        Assert.Fail($"frame={frame} app={app} reverse={reverse} x={i % Width} y={i / Width} " +
                            $"expected BGRA {expected[i]:X8}, got {actual[i]:X8}");
                    changed |= pixels[i] != expected[i];
                }
                Assert.Equal(corrected, changed);
                frames++;
            }

            // A whole-frame fallback would also pass the previous comparison.
            // Poison the input outside one small region and verify no store
            // occurs outside the requested rectangle on the persistent target.
            var box = Regions[0];
            var previous = actual.ToArray();
            Array.Fill(pixels, unchecked((int)0xffd6e8fa));
            context.UpdateSubresource(new ReadOnlySpan<int>(pixels), source, 0, Width * 4, 0, null);
            scene.Draw(context, input, clipView, ox, oy, reverse, app, box);
            Read(partial, actual);
            for (int i = 0; i < pixels.Length; i++)
            {
                int wanted = Inside(box, i % Width, i / Width) ? pixels[i] : previous[i];
                if (actual[i] != wanted) Assert.Fail($"Clip boundary mismatch at {i % Width},{i / Width}.");
            }
        }
        output.WriteLine($"WARP packed={packed}, corrected={corrected}, frames={frames}, bytes={frames * Width * Height * 4} plus four isolated write checks.");
    }
}
