using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoftCal.Core.Measurement;
using SoftCal.Languages;
using SoftCal.Remote;

namespace SoftCal.App.Services;

/// <summary>Runs on the patch thread. Only the initial placement screen may overwrite the centre.</summary>
internal sealed class ContactGuide(int? widthCm = null)
{
    private static bool Chinese => Texts.Language.Code == "zh-Hans";
    private sealed record Status(string Title, string Detail, bool Aim = false);
    private volatile Status _status = new("", "");
    private Status? _drawn;
    private byte[]? _banner;
    private int _stride;
    private int _rows;

    public void Stage(int pass, int step, int total, string phase)
    {
        var name = !Chinese ? phase : phase switch
        {
            "Stability" => "稳定性", "Gray scale" => "灰阶", "Pattern" => "条纹验证", "Contrast" => "对比度",
            "Highlights" => "高光验证", "Shadows" => "暗部", _ => phase,
        };
        _status = Chinese
            ? new(pass == 0 ? $"初测   ·   {name}" : $"复测 {pass}   ·   {name}", $"本轮 {step}/{total}   ·   后续 {total-step} 项")
            : new(pass == 0 ? $"Baseline   ·   {name}" : $"Trial {pass}   ·   {name}", $"{step}/{total}   ·   {total-step} more in this pass");
    }

    public async Task PlaceAsync(IPatchPresenter presenter, Func<CancellationToken, Task>? wait, CancellationToken token)
    {
        _status = Chinese ? new("竖放手机 · 后摄朝向屏幕", "主摄对准圆心，轻贴放稳，移开鼠标", true) : new("Rear camera facing the display", "Align lens with dot · move cursor aside", true);
        if (wait != null) _status = _status with { Detail = Chinese ? "主摄对准圆心，放稳后按空格" : "Align rear camera, then press Space" };
        await presenter.ShowAsync(new SolidPatch(DeviceRgb.Gray(48)), token).ConfigureAwait(false);
        await (wait?.Invoke(token) ?? Task.Delay(12000, token)).ConfigureAwait(false);
        _status = Chinese ? new("检测放置位置", "保持手机稳定") : new("Checking placement", "Hold the phone still");
        await presenter.ShowAsync(new SolidPatch(DeviceRgb.White), token).ConfigureAwait(false);
    }

    public async Task CheckAsync(MeasurementRig rig, PhoneClient phone, CancellationToken token)
    {
        var policy = ReadPolicy.Default with { Frames = 10, MaxClippedFraction = 1 };
        Task<Reading> Read(byte level) => rig.ReadAsync(new SolidPatch(DeviceRgb.Gray(level)), policy, token);
        // Allow time for a freshly opened ISP and the phone's black overlay to settle.
        await Task.Delay(750, token).ConfigureAwait(false);
        await rig.AutoExposeAsync(new SolidPatch(DeviceRgb.White), 170, token).ConfigureAwait(false);
        var white = await Read(255).ConfigureAwait(false);
        var gray = await Read(150).ConfigureAwait(false);
        var black = await Read(0).ConfigureAwait(false);
        // Recheck black and gray without changing the rear-facing phone preview.
        if (phone.Capabilities.Camera is not { Front: false }) throw new MeasurementException("Rear camera required.");
        var dark = await Read(0).ConfigureAwait(false);
        if ((black.Mean - dark.Mean).Map(Math.Abs).Max > 1)
            throw new MeasurementException("High black level. Shield ambient light and keep the rear lens still.");
        var again = await Read(150).ConfigureAwait(false);
        ContactQuality.CheckPlacement(white, black, gray, again, rig.Instrument.Capabilities.OutputIsLinear);
        var blur = await DefocusCheck.RunAsync(rig, token).ConfigureAwait(false);
        if (!blur.Blurred) throw new MeasurementException("Lines are too sharp or clipped. Bring the rear lens closer.");
        SystemSounds.Asterisk.Play();
        for (var n = 3; n > 0; n--)
        {
            _status = Chinese ? new($"位置合适   ·   {n}", "即将测量，请保持稳定") : new($"Ready   ·   {n}", "Keep still");
            await rig.ShowAsync(new SolidPatch(DeviceRgb.Gray(150)), token).ConfigureAwait(false);
            await Task.Delay(1000, token).ConfigureAwait(false);
        }
        SystemSounds.Beep.Play();
        _status = Chinese ? new("测量中", "请保持稳定") : new("Measuring", "Keep still");
    }

    public void Draw(byte[] pixels, int width, int height)
    {
        var status = _status;
        if (_drawn != status || _banner is null)
        {
            var size = Math.Min(width, height);
            var w = status.Aim ? width : Math.Min(width / 2, (int)(size * .48));
            var h = status.Aim ? height : (int)(size * .117);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(12, 18, 28)), null, new Rect(0, 0, w, h));
                if (status.Aim)
                {
                    var line = new Pen(Brushes.LightSkyBlue, size * .004);
                    var cx = width / 2.0;
                    var cy = height * .4;
                    // Approximate a 164 × 76 mm handset. The optical target stays centred even if EDID is absent.
                    var scale = widthCm is > 0 ? width / (widthCm.Value * 10.0) : size / 220.0;
                    scale = Math.Min(scale, Math.Min(width * .48 / 76, height * .46 / 151));
                    var body = new Rect(cx - 16 * scale, cy - 13 * scale, 76 * scale, 164 * scale);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(21, 42, 64)), line, body, 9 * scale, 9 * scale);
                    dc.DrawLine(new Pen(Brushes.LightSkyBlue, size * .002), new Point(cx - size * .14, cy), new Point(cx - 5 * scale, cy));
                    dc.DrawEllipse(Brushes.LightSkyBlue, null, new Point(cx, cy), 1.8 * scale, 1.8 * scale);
                    dc.DrawEllipse(null, new Pen(Brushes.LightSkyBlue, 0.5 * scale), new Point(cx, cy), 4 * scale, 4 * scale);
                }
                void Line(string text, double y, double font, Brush color) =>
                    dc.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), size * font, color, 1), new Point(size * .016, size * y));
                Line(status.Title, .008, .024, Brushes.White);
                Line(status.Detail, .044, .018, Brushes.LightSkyBlue);
                Line(Chinese ? "Esc  取消" : "Esc  Cancel", .074, .016, Brushes.LightGray);
            }
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            _stride = w * 4;
            _rows = h;
            _banner = new byte[_stride * h];
            bitmap.CopyPixels(_banner, _stride, 0);
            _drawn = status;
        }
        for (var row = 0; row < _rows; row++)
            Buffer.BlockCopy(_banner, row * _stride, pixels, row * width * 4, _stride);
    }
}
