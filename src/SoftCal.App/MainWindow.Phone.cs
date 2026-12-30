using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SoftCal.Instruments.Phone;
using SoftCal.Remote;

namespace SoftCal.App;

public partial class MainWindow
{
    private PhoneFinder? _phoneFinder;
    private PhoneClient? _phone;
    private DesktopInvite? _invite;
    private bool _connectingPhone;
    private string? _phoneNote;
    private readonly CancellationTokenSource _phoneLifetime = new();
    private readonly DispatcherTimer _qrTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool UsePhone => !Simulated;
    private PhoneClient? MeasuringPhone => UsePhone && _phone is { IsConnected: true, Capabilities.Camera.Front: false } phone &&
        PhoneInstrument.CannotMeasureReason(phone.Capabilities) == null ? phone : null;
    private bool ContactMode => MeasuringPhone != null;

    private void RestoreCameraChoice()
    {
        _qrTimer.Tick += (_, _) =>
        {
            if (_invite is not { Valid: false }) return;
            ClearInvite();
            _phoneNote = Local("Refresh the expired QR code.", "二维码已过期，点击刷新后重新扫码。");
            ShowPhoneState();
        };
    }

    private void RenewInvite()
    {
        _invite = DesktopInvite.Create();
        _phoneNote = null;
        PhoneList.Text = "";
        const int size = 384;
        var matrix = new ZXing.QrCode.QRCodeWriter().encode(_invite.Payload, ZXing.BarcodeFormat.QR_CODE, size, size);
        byte[] data = new byte[size * size];
        for (int i = 0; i < data.Length; i++) data[i] = matrix[i % size, i / size] ? (byte)0 : (byte)255;
        DesktopQr.Source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, data, size);
        _qrTimer.Start();
    }

    private void ClearInvite()
    {
        _qrTimer.Stop();
        _invite = null;
        DesktopQr.Source = null;
    }

    private void ShowCameraKind()
    {
        PhonePanel.Visibility = UsePhone ? Visibility.Visible : Visibility.Collapsed;
        if (UsePhone && _step == CameraIndex && _phone == null)
        {
            if (_invite == null) RenewInvite();
            if (_phoneFinder == null)
            {
                var finder = _phoneFinder = new PhoneFinder();
                finder.Changed += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    if (_phoneFinder != finder || _invite is not { Valid: true } ticket || _connectingPhone || _phone != null) return;
                    var endpoints = finder.Phones.Where(p => p.Name == ticket.Service).SelectMany(p => p.Endpoints).Distinct().ToArray();
                    if (endpoints.Length > 0) _ = PairPhoneAsync(endpoints);
                });
                try { finder.Start(); }
                catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
                {
                    ManualPhone.IsExpanded = true;
                    _phoneNote = Local("Enter the phone address after scanning.", "扫码后请输入手机显示的地址。");
                }
            }
        }
        else StopFindingPhones();
        ShowPhoneState();
        UpdateNavigation();
    }

    private void StopFindingPhones()
    {
        ClearInvite();
        var old = _phoneFinder;
        _phoneFinder = null;
        old?.Dispose();
    }

    private async void PhoneConnect_Click(object sender, RoutedEventArgs e)
    {
        if (PhoneAddress.Parse(PhoneList.Text) is { } endpoint) await PairPhoneAsync([endpoint]);
        else
        {
            _phoneNote = Local("Enter the phone address and port.", "请输入手机显示的 IP 和端口。");
            ShowPhoneState();
        }
    }

    private async Task PairPhoneAsync(Uri[] endpoints)
    {
        if (_phone != null || _connectingPhone || _invite is not { Valid: true } ticket) return;
        _connectingPhone = true;
        _phoneNote = null;
        ShowPhoneState();
        try
        {
            foreach (var endpoint in endpoints)
            {
                if (_invite != ticket || !ticket.Valid) return;
                try
                {
                    var client = await PhoneClient.ConnectAsync(endpoint, ticket.Secret, Environment.MachineName, null, _phoneLifetime.Token);
                    if (_invite != ticket || !ticket.Valid || _step != CameraIndex || !UsePhone || _phoneLifetime.IsCancellationRequested ||
                        client.Capabilities.Camera is not { Front: false })
                    {
                        await client.DisposeAsync();
                        _phoneNote = Local("Refresh and scan again with the rear camera.", "请刷新二维码并用后置主摄重新扫码。");
                        return;
                    }
                    client.Disconnected += (_, _) => Dispatcher.BeginInvoke(() => Lost(client));
                    _phone = client;
                    StopFindingPhones();
                    if (!client.IsConnected) Lost(client);
                    else
                    {
                        System.Media.SystemSounds.Asterisk.Play();
                    }
                    return;
                }
                catch (PhoneLinkException) { _phoneNote = Local("Check Wi-Fi and scan again.", "请检查局域网连接，刷新后重新扫码。"); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException or System.Net.WebSockets.WebSocketException)
        {
            _phoneNote = Local("Pairing failed. Refresh the QR code.", "配对失败，请刷新二维码。");
        }
        finally
        {
            _connectingPhone = false;
            if (!_phoneLifetime.IsCancellationRequested) { ShowPhoneState(); UpdateNavigation(); }
        }
    }

    private void Lost(PhoneClient client)
    {
        if (_phone != client) return;
        _phone = null;
        _ = client.DisposeAsync();
        if (_step == CameraIndex) ShowCameraKind();
        else UpdateNavigation();
    }

    private async void PhoneDisconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_phone is not { } phone || Busy) return;
        _phone = null;
        await phone.DisposeAsync();
        ShowCameraKind();
    }

    private void ShowPhoneState()
    {
        var connected = _phone is { IsConnected: true };
        PhonePairing.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        PhoneDisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        PhoneDisconnectButton.IsEnabled = !Busy;
        ScanButton.IsEnabled = !_connectingPhone;
        PhoneConnectButton.IsEnabled = !_connectingPhone && _invite is { Valid: true };
        ContactDiagram.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        DesktopQr.Visibility = !connected && UsePhone ? Visibility.Visible : Visibility.Collapsed;
        ContactHint.Visibility = UsePhone ? Visibility.Visible : Visibility.Collapsed;
        ContactHint.Text = Local("Stand the phone upright. Align its rear camera with the dot without pressing.",
            "待圆心出现，将手机竖放在屏幕中间，后置主摄对准圆心。轻靠放稳，避免按压。");
        PreviewStatus.Text = Simulated ? Tr("Demo mode: there is no camera to show.") : connected ?
            Local("Rear camera connected. Preview on phone.", "后置主摄已连接，取景画面在手机上。") :
            Local("Scan with SoftCal Camera within 3 minutes.", "用 SoftCal Camera 扫码，有效期 3 分钟。");
        PhoneStatus.Foreground = (Brush)FindResource(ContactMode ? "GoodBrush" : "TextDimBrush");
        PhoneStatus.Text = _phone is { IsConnected: true } p ?
            PhoneInstrument.Name(p.Phone) + "\n" + (PhoneInstrument.CannotMeasureReason(p.Capabilities) ?? p.Capabilities.Camera?.Mode)
            : _connectingPhone ? Local("Connecting…", "正在连接…") : _phoneNote ??
            Local("Waiting for your phone on this Wi-Fi.", "等待扫码。若未自动连接，请输入扫码后手机显示的地址。");
    }

    private void ClosePhone()
    {
        _phoneLifetime.Cancel();
        StopFindingPhones();
        if (_phone is not { } phone) return;
        _phone = null;
        try { phone.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1)); }
        catch (AggregateException) { }
    }
}
