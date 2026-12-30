using UiMode = Android.Content.Res.UiMode;
using System.Globalization;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using SoftCal.Languages;
using SoftCal.Remote;

namespace SoftCal.Phone;

/// <summary>Local rear viewfinder. Scan a desktop invitation, then stream measurements only.</summary>
[Activity(
    Label = "SoftCal Camera",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.Portrait,
    Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : Activity
{
    private const int CameraRequest = 1;

    private Color Background => Light ? Color.Rgb(244, 247, 252) : Color.Rgb(16, 18, 22);
    private bool Light => (Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightNo;
    private Color Dim => Light ? Color.Rgb(65, 79, 102) : Color.Rgb(150, 160, 175);
    private Color Bright => Light ? Color.Rgb(15, 28, 45) : Color.Rgb(240, 243, 247);
    private Color Good => Light ? Color.Rgb(18, 100, 64) : Color.Rgb(110, 210, 140);
    private static readonly Color Warn = Color.Rgb(240, 190, 90);
    private static readonly Color Accent = Color.Rgb(61, 139, 253);

    private CancellationTokenSource? _serving;
    private Button _restart = null!;
    private string? _consumed;
    private DesktopInvite? _invite;
    private TextView _lens = null!;
    private TextView _details = null!;
    private float _brightness;
    private static string Local(string en, string zh) => Texts.Language.Code == "zh-Hans" ? zh : en;
    private PhoneCamera? _camera;
    private PhoneServer? _server;
    private Network? _network;
    private Advertiser? _advertiser;
    private TurnWatcher? _turns;
    private Handler? _ui;
    private ISurfaceHolder? _holder;
    private MeasuredOverlay _overlay = null!;
    private TextView _sending = null!;
    private TextView _status = null!;
    private TextView _hint = null!;
    private TextView _address = null!;
    private TextView _frames = null!;
    private TextView _problem = null!;
    private PhoneServerStatus? _shown;
    private bool _measuring;
    private bool _started;
    private (long Frames, long Statistics, long Pictures, long At) _before;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Texts.Use(Resources?.GetString(Resource.String.language) ?? "en");
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        SetContentView(BuildLayout());
        _ui = new Handler(Looper.MainLooper!);
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted)
        {
            StartAll();
        }
        else
        {
            RequestPermissions([Android.Manifest.Permission.Camera], CameraRequest);
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != CameraRequest)
        {
            return;
        }

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            StartAll();
        }
        else
        {
            ShowProblem("SoftCal Camera needs the camera to measure. Allow it in the phone's Settings › Apps › SoftCal Camera › Permissions, then open the app again.");
        }
    }

    protected override void OnStart()
    {
        base.OnStart();
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) StartAll();
    }

    protected override void OnStop()
    {
        StopAll();
        base.OnStop();
    }

    private void StopAll()
    {
        _started = false;
        _shown = null;
        SetMeasuring(false);
        _ui?.RemoveCallbacksAndMessages(null);
        _serving?.Cancel();
        _advertiser?.Unregister();
        _server?.Dispose();
        _turns?.Disable();
        _camera?.Dispose();
        _network?.Dispose();
        _serving?.Dispose();
        _serving = null;
        _camera = null;
        _network = null;
        _server = null;
        _advertiser = null;
        _turns = null;
        _before = default;
        _invite = null;
    }

    private void Restart()
    {
        StopAll();
        StartAll();
    }

    private void StartAll()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        try
        {
            var profile = PhoneCamera.Discover(this).FirstOrDefault(p => !p.Front && p.Usable)
                ?? throw new InvalidOperationException(Local("No compatible rear camera.", "后置相机不支持必要的曝光或白平衡控制。"));
            var camera = OpenRear(profile with { SupportsSurvey = false });
            _network = new Network(this);
            _serving = new CancellationTokenSource();
            _status.Text = Local("Scan the QR on your PC", "扫描电脑上的二维码");
            _status.SetTextColor(Bright);
            _hint.Text = Local("Use the same trusted Wi-Fi on both devices.", "让两台设备接入同一可信局域网，将后置主摄对准电脑配对页。");
            _sending.Text = Local("Preview stays on this phone.", "预览仅在本机显示");
            _address.Text = _frames.Text = string.Empty;
            _restart.Visibility = ViewStates.Gone;
            ShowProblem(null);
            _ = ScanAsync(camera, _serving.Token);
        }
#pragma warning disable CA1031 // Shown on the screen: there is nothing else this app can do.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            StopAll();
            _status.Text = Local("Camera unavailable", "无法启动后摄");
            _restart.Visibility = ViewStates.Visible;
            ShowProblem(ex.Message);
        }
    }

    private PhoneCamera OpenRear(SoftCal.Remote.CameraProfile profile)
    {
        var camera = PhoneCamera.Create(this, profile);
        _turns?.Disable();
        _camera?.Dispose();
        _camera = camera;
        SetMeasuring(false);
        camera.Faulted += (_, fault) => RunOnUiThread(() =>
        {
            if (_camera != camera) return;
            SetMeasuring(false);
            ShowProblem(fault.Message);
        });
        camera.ModeChanged += (_, manual) => RunOnUiThread(() => { if (_camera == camera) SetMeasuring(manual); });
        _lens.Text = Local("Rear camera", "后置主摄") + $" · {profile.Mode}";
        _details.Text = (camera.ManualSensor ? $"ISO {camera.MinIso}–{camera.MaxIso}   ·   {camera.MinExposureNs / 1e6:0.###}–{camera.MaxExposureNs / 1e6:0.#} ms" : "AE · ISO AUTO") + "\n" +
            $"AE-L {profile.AeLock}   AWB-L {profile.AwbLock}   AF {profile.FocusDiopters is > 0}   RAW {profile.RawSensor}\n" +
            $"Camera2 · {profile.Sensor}   {profile.Levels}\nNR {profile.NoiseModes}   Tone {profile.ToneModes}   Edge {profile.EdgeModes}\n" +
            $"{profile.Streams}\n{profile.ColorTransforms}";
        _turns = new TurnWatcher(this, camera);
        _turns.Enable();
        SizePreview();
        return camera;
    }

    private async Task ScanAsync(PhoneCamera camera, CancellationToken ct)
    {
        try
        {
            var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = true };
            reader.Options.PossibleFormats = [ZXing.BarcodeFormat.QR_CODE];
            var until = SystemClock.ElapsedRealtime() + 180000;
            while (!ct.IsCancellationRequested && _camera == camera && SystemClock.ElapsedRealtime() < until)
            {
                var pic = await camera.CaptureImageAsync(new RegionSpec(.5, .5, 1, 1, 1), 1, 0, 720, ct);
                var parsed = await Task.Run(() =>
                {
                    var y = pic.Luma().Select(x => (byte)Math.Clamp(x, 0, 255)).ToArray();
                    var result = reader.Decode(y, pic.Width, pic.Height, ZXing.RGBLuminanceSource.BitmapFormat.Gray8);
                    return DesktopInvite.Parse(result?.Text);
                }, ct);
                ct.ThrowIfCancellationRequested();
                if (parsed is not null && parsed.Service != _consumed && camera == _camera)
                {
                    _invite = parsed;
                    _consumed = parsed.Service;
                    Listen(camera, parsed, ct);
                    return;
                }
                await Task.Delay(250, ct);
            }
            if (!ct.IsCancellationRequested) Finish(Local("Scan timed out", "扫码超时，请在电脑刷新二维码"));
        }
        catch (System.OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && camera == _camera) Finish(ex.Message);
        }
    }

    private void Finish(string message)
    {
        StopAll();
        _status.Text = message;
        _status.SetTextColor(Bright);
        _sending.Text = Local("Camera off", "相机已释放");
        _hint.Text = Local("Refresh the QR on the PC to pair again.", "重新配对时，请先在电脑上刷新二维码。");
        _address.Text = _frames.Text = string.Empty;
        _overlay.Invalidate();
        _restart.Visibility = ViewStates.Visible;
    }

    private void Listen(PhoneCamera camera, DesktopInvite invite, CancellationToken ct)
    {
        var version = PackageManager?.GetPackageInfo(PackageName!, 0)?.VersionName ?? "?";
        var server = _server = new PhoneServer(camera, new PhoneDescription(Build.Manufacturer ?? string.Empty,
            Build.Model ?? string.Empty, "SoftCal Camera " + version), invite);
        server.StatusChanged += (_, state) => RunOnUiThread(() =>
        {
            if (_server != server) return;
            if (state.State == PhoneServerState.Waiting && (_shown?.State == PhoneServerState.Connected || state.Message != null))
            {
                Finish(Local("Disconnected", "连接已结束"));
                return;
            }
            Show(state);
        });
        Show(new PhoneServerStatus(PhoneServerState.Waiting, "", null, null));
        _ = Task.Run(() => server.RunAsync(ct), ct);
        _advertiser = new Advertiser(this);
        _advertiser.Failed += (_, _) => RunOnUiThread(() =>
        {
            if (_server == server) ShowProblem(Local("Type the phone address on your PC.", "请在电脑输入下方手机地址。"));
        });
        _advertiser.Register(invite.Service, server.Port);
        _restart.Visibility = ViewStates.Visible;
        Refresh();
    }

    private void SizePreview()
    {
        if (_camera is not { } camera || _holder is not { } holder)
        {
            return;
        }

        holder.SetFixedSize(camera.PreviewSize.Width, camera.PreviewSize.Height);
        var frame = holder.SurfaceFrame;
        if (frame is not null && frame.Width() == camera.PreviewSize.Width && frame.Height() == camera.PreviewSize.Height && holder.Surface is { IsValid: true } surface)
        {
            camera.AttachPreview(surface);
        }
    }

    private void OnPreviewChanged(ISurfaceHolder holder, int width, int height)
    {
        _holder = holder;
        if (_camera is { } camera && width == camera.PreviewSize.Width && height == camera.PreviewSize.Height && holder.Surface is { IsValid: true } surface)
        {
            camera.AttachPreview(surface);
        }
    }

    /// <summary>
    /// Every second: where the PC can reach the phone (Wi-Fi may come later), whether the camera delivers frames
    /// (another app may take it), what is being sent to SoftCal, and the outline of the area it measures.
    /// </summary>
    private void Refresh()
    {
        if (_network is null || _server is not { } server || IsDestroyed)
        {
            return;
        }

        if (_shown?.State != PhoneServerState.Connected && _invite is { Valid: false })
        {
            Finish(Local("Invitation expired", "配对码已过期"));
            return;
        }
        var addresses = _network.LocalAddresses();
        _address.Text = addresses.Count == 0
            ? Tr("Not on Wi-Fi: connect the phone to the same network as the PC.")
            : Tr(string.Create(CultureInfo.InvariantCulture, $"This phone: {string.Join(", ", addresses)}  ·  port {server.Port}"));
        _address.SetTextColor(addresses.Count == 0 ? Warn : Dim);

        var now = (Frames: _camera?.FramesSeen ?? 0, Statistics: server.FramesSent, Pictures: server.PicturesSent, At: SystemClock.ElapsedRealtime());
        if (_before.At > 0)
        {
            var seconds = Math.Max(0.001, (now.At - _before.At) / 1000.0);
            ShowRates((now.Frames - _before.Frames) / seconds, (now.Statistics - _before.Statistics) / seconds, (now.Pictures - _before.Pictures) / seconds);
        }

        _before = now;
        _overlay.Invalidate();
        _ui?.PostDelayed(Refresh, 1000);
    }

    /// <summary>The camera's frame rate, and what goes to SoftCal: the measured area's average color (one small message
    /// per frame, while it measures) and gray pictures (while it shows the camera's view). Nothing else leaves the
    /// phone.</summary>
    private void ShowRates(double frames, double statistics, double pictures)
    {
        if (_camera is { } camera)
        {
            var flowing = camera.IsOpen && frames >= 0.5;
            _frames.Text = Tr(!camera.IsOpen ? "Camera: off (it starts when SoftCal needs it)"
                : flowing ? string.Create(CultureInfo.InvariantCulture, $"Camera: on, {frames:0} frames a second")
                : "Camera: no frames");
            _frames.SetTextColor(!camera.IsOpen || flowing ? Dim : Warn);
        }

        _sending.Text = statistics > .5 ? Local("Measuring · local preview", "测量中 · 仅发送统计数据") :
            Local("Preview stays on this phone.", "预览仅在本机显示");
    }

    private void Show(PhoneServerStatus status)
    {
        _shown = status;
        var connected = status.State == PhoneServerState.Connected;
        _status.SetTextColor(connected ? Good : Bright);
        _status.Text = _measuring ? Local("Measuring", "正在测量") :
            connected ? Local("Connected", "已连接电脑") : Local("Waiting for PC", "已扫码，等待电脑连接");
        _hint.Text = _measuring ? Local("Keep still. Follow progress on the PC.", "保持手机稳定，进度见电脑。") :
            connected ? Local("When the dot appears, align the rear camera.", "等电脑出现圆心，竖放手机，后置主摄对准圆心。") :
            Local("If needed, enter this address on the PC.", "若未自动连接，请在电脑输入下方手机地址。");
        _restart.Visibility = connected ? ViewStates.Gone : ViewStates.Visible;
    }

    private void SetMeasuring(bool measuring)
    {
        if (_measuring == measuring) return;
        _measuring = measuring;
        var attributes = Window!.Attributes!;
        if (measuring) _brightness = attributes.ScreenBrightness;
        attributes.ScreenBrightness = measuring ? 0.15f : _brightness;
        Window.Attributes = attributes;
        if (_shown is { State: PhoneServerState.Connected } shown) Show(shown);
        _overlay.Invalidate();
    }

    private void ShowProblem(string? line)
    {
        _problem.Text = Tr(line);
        _problem.Visibility = line is null ? ViewStates.Gone : ViewStates.Visible;
    }

    private Button PushButton(string text, Color color, Action click)
    {
        var button = new Button(this) { Text = Tr(text), Background = Rounded(color), StateListAnimator = null };
        button.SetAllCaps(false);
        button.SetTextSize(ComplexUnitType.Sp, 15);
        button.SetTextColor(Color.White);
        button.SetMinHeight(Dp(48));
        button.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));
        button.Click += (_, _) => click();
        return button;
    }

    private Android.Graphics.Drawables.GradientDrawable Rounded(Color color)
    {
        var shape = new Android.Graphics.Drawables.GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Dp(10));
        return shape;
    }

    private View BuildLayout()
    {
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        page.SetPadding(Dp(24), Dp(20), Dp(24), Dp(20));

        // App header.
        var title = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        title.SetGravity(GravityFlags.CenterVertical);
        title.AddView(Label("SoftCal Camera", 18, Dim), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        page.AddView(title);
        _lens = Label(string.Empty, 14, Dim);
        page.AddView(_lens);
        page.AddView(Gap(2));

        // What the camera sees, 3:4 as the phone stands, about a third of the screen tall; the area SoftCal measures is
        // outlined over it.
        var height = Math.Min((int)((Resources?.DisplayMetrics?.HeightPixels ?? 2000) * 0.27),
            (int)(((Resources?.DisplayMetrics?.WidthPixels ?? 1080) - Dp(56)) * 4 / 3d));
        var preview = new FrameLayout(this);
        preview.SetBackgroundColor(Color.Black);
        preview.LayoutParameters = new LinearLayout.LayoutParams(height * 3 / 4, height) { Gravity = GravityFlags.CenterHorizontal };
        var surface = new SurfaceView(this);
        surface.Holder!.AddCallback(new PreviewCallbacks(this));
        preview.AddView(surface, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _overlay = new MeasuredOverlay(this, () => _camera);
        preview.AddView(_overlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        page.AddView(preview);
        page.AddView(Gap(8));
        _sending = Label("Sending nothing: SoftCal is not connected.", 15, Dim);
        page.AddView(_sending);
        page.AddView(Gap(18));

        _hint = Label(string.Empty, 16, Dim);
        page.AddView(_hint);
        page.AddView(Gap(12));
        _restart = PushButton(Local("Scan again", "重新扫码"), Accent, Restart);
        page.AddView(_restart);
        page.AddView(Gap(8));
        _status = Label("Starting the camera…", 20, Bright);
        page.AddView(_status);
        page.AddView(Gap(10));
        _address = Label(string.Empty, 14, Dim);
        page.AddView(_address);
        _frames = Label(string.Empty, 14, Dim);
        page.AddView(_frames);
        page.AddView(Gap(10));
        _problem = Label(string.Empty, 15, Light ? Color.Rgb(146, 62, 0) : Warn);
        _problem.Visibility = ViewStates.Gone;
        page.AddView(_problem);
        _details = Label("", 13, Dim);
        _details.Visibility = ViewStates.Gone;
        page.AddView(PushButton(Local("Camera details", "相机参数"), Color.Rgb(65, 79, 96), () =>
            _details.Visibility = _details.Visibility == ViewStates.Visible ? ViewStates.Gone : ViewStates.Visible));
        page.AddView(_details);
        page.AddView(Label("© 2026 Alexandre Willame · GPL-3.0 · Modified 2026-12-31", 12, Dim));

        var root = new FrameLayout(this);
        root.SetBackgroundColor(Background);
        root.SetFitsSystemWindows(true);

        // On a small phone, or with large text, the page is taller than the screen.
        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(page);

        root.AddView(scroll);
        return root;
    }

    private TextView Label(string text, float sp, Color color)
    {
        // At the side the language starts from, also for a text without a word of that language (the code, the app's name).
        var label = new TextView(this) { Text = Tr(text), TextAlignment = Android.Views.TextAlignment.ViewStart };
        label.SetTextSize(ComplexUnitType.Sp, sp);
        label.SetTextColor(color);
        return label;
    }

    private Space Gap(int dp)
    {
        var space = new Space(this);
        space.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(dp));
        return space;
    }

    private int Dp(float dp) => (int)Math.Round(dp * (Resources?.DisplayMetrics?.Density ?? 2));

    /// <summary>The preview's surface coming and going (the app leaving the screen and coming back).</summary>
    private sealed class PreviewCallbacks(MainActivity owner) : Java.Lang.Object, ISurfaceHolderCallback
    {
        public void SurfaceCreated(ISurfaceHolder holder)
        {
            owner._holder = holder;
            owner.SizePreview();
        }

        public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height) => owner.OnPreviewChanged(holder, width, height);

        public void SurfaceDestroyed(ISurfaceHolder holder)
        {
            owner._holder = null;
            owner._camera?.DetachPreview();
        }
    }

    /// <summary>Outlines, over the preview, the area SoftCal measures while it measures.</summary>
    private sealed class MeasuredOverlay(Context context, Func<PhoneCamera?> camera) : View(context)
    {
        private readonly Paint _line = new() { Color = Warn, StrokeWidth = 3 * (context.Resources?.DisplayMetrics?.Density ?? 2) };
        private readonly Paint _text = new() { Color = Warn, TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 13, context.Resources?.DisplayMetrics), AntiAlias = true };

        private readonly Paint _off = new() { Color = Color.LightGray, TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 14, context.Resources?.DisplayMetrics), AntiAlias = true, TextAlign = Paint.Align.Center };

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (camera() is not { IsOpen: true })
            {
                canvas.DrawText(Tr("Camera off"), Width / 2f, (Height / 2f) - _off.TextSize, _off);

                return;
            }

            if (camera() is not { Measured: { } measured } phone)
            {
                return;
            }

            if (measured.Region.Survey) return;

            // The region is given on the picture SoftCal sees (turned the way the phone stands); the preview is turned
            // by the sensor's mounting only.
            var region = Yuv420Statistics.Turn(measured.Region, measured.Rotation, phone.SensorOrientation);
            var (w, h) = (Width, Height);
            var left = (float)((region.CenterX - (region.Width / 2)) * w);
            var top = (float)((region.CenterY - (region.Height / 2)) * h);
            var right = (float)((region.CenterX + (region.Width / 2)) * w);
            var bottom = (float)((region.CenterY + (region.Height / 2)) * h);
            _line.SetStyle(Paint.Style.Stroke);
            canvas.DrawRect(left, top, right, bottom, _line);
            canvas.DrawText(Tr("measured"), left, Math.Max(_text.TextSize, top - (_text.TextSize / 3)), _text);
        }
    }

    /// <summary>Follows how the phone stands (its orientation sensor), so pictures are turned with up as up.</summary>
    private sealed class TurnWatcher(Context context, PhoneCamera camera) : OrientationEventListener(context)
    {
        public override void OnOrientationChanged(int orientation)
        {
            if (orientation == OrientationUnknown)
            {
                return;
            }

            var nearest = (orientation + 45) / 90 * 90 % 360;
            if (nearest == camera.DeviceRotation)
            {
                return;
            }

            // Only well into the new quarter turn, so a phone standing near 45° does not flip back and forth.
            var away = Math.Abs(((orientation - nearest + 540) % 360) - 180);
            if (away <= 30)
            {
                camera.DeviceRotation = nearest;
            }
        }
    }
}
