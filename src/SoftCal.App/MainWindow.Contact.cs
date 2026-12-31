using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SoftCal.App.Services;
using SoftCal.Core.Analysis;
using SoftCal.Core.Instruments;
using SoftCal.Core.Measurement;
using SoftCal.Instruments.Phone;
using SoftCal.Instruments.Webcam;
using SoftCal.Languages;

namespace SoftCal.App;

public partial class MainWindow
{
    private static string Local(string en, string zh) => Texts.Language.Code == "zh-Hans" ? zh : en;

    private void InitContact()
    {
        ContactShortcut.Content = Local("Android · calibrate", "Android 手机 · 开始校色");
        ManualPhone.Header = Local("Enter phone address", "手动输入手机地址");
        ToneHelp.Text = Local("Gamma 2.2 · SDR · Rear RAW", "Gamma 2.2 · SDR · 后置 RAW");
        SessionNotice.Text = Local("V21 uses live correction while the app runs. MHC2 can stay active after exit.",
            "V21 在软件运行时实时校色；MHC2 通过 Windows 配置在退出后继续生效。");
        CalibrateStartButton.Content = Local("Calibrate · MHC2", "开始校色 · MHC2");
        Gamma24.Content = "Gamma 2.4";
        CustomTone.Content = Local("Custom gamma", "自定义 Gamma");
        CustomGamma.Text = "2.2";
        ToneTargetBox.SelectionChanged += (_, _) => CustomGamma.Visibility = ToneTargetBox.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
        ScanButton.Content = Local("Refresh QR", "刷新二维码");
        ThemeButton.Content = "☀ / ☾";
        ThemeButton.ToolTip = Local("Light / Dark", "浅色 / 深色");
        ReferenceTools.Header = Local("Advanced · Reference data", "高级 · 参考标定数据");
        ImportReference.Content = Local("Import JSON", "导入标定 JSON");
        ExportReference.Content = Local("Export JSON", "导出标定 JSON");
        AnalyzeReference.Content = Local("Validate & export LUT", "验证并导出 LUT");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !Busy) return;
            _calibrating?.Cancel();
            _measuring?.Cancel();
            _advising?.Cancel();
            e.Handled = true;
        };
    }

    private void ContactShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (Busy || _readingDdc || SelectedMonitor is null || Simulated || _preflight?.Findings.Any(BlocksMeasuring) == true)
        {
            MonitorGuide.Text = Local("Finish display checks first. Use a real display.", "请先选择真实显示器并完成显示检查。");
            return;
        }
        // A software-only trial needs no guessed values from the monitor menu.
        ShowStep(CameraIndex);
        OnEnter(CameraIndex);
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var app = Application.Current;
        var light = app.ThemeMode != ThemeMode.Light;
        app.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
        string[] keys = ["Bg", "Nav", "Card", "CardHover", "Line", "Text", "TextDim", "TextOff", "AccentSoft", "Good", "GoodSoft", "Warn", "WarnSoft", "Bad", "BadSoft"];
        string[] colors = light
            ? ["F4F6FA","E8EEF7","FFFFFF","E6F0FF","CBD5E1","112038","44556B","627189","D9E9FF","166638","DCFAEC","874000","FFF1CF","AD3020","FCE1DD"]
            : ["16181C","101216","1F2228","262A31","2E323A","ECEEF1","A3A9B3","565C66","1B3358","45C46F","173322","F2B24C","3A2F18","F0645A","3D1A1C"];
        for (var i = 0; i < keys.Length; i++)
            app.Resources[keys[i] + "Brush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + colors[i]));
    }

    private double ParseGamma() => double.TryParse(CustomGamma.Text.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_connectingPhone || Busy || _phone != null) return;
        RenewInvite();
        ShowPhoneState();
    }

    private static string FriendlyFailure(string message) => Local(message, message switch
    {
        "No verified improvement. Trial discarded." => "复测未能确认改善，已放弃本次曲线。",
        _ when message.Contains("clipp", StringComparison.OrdinalIgnoreCase) => "通道过曝，请降低显示器亮度或切换摄像头。",
        _ when message.Contains("blocked", StringComparison.Ordinal) => "镜头被遮挡或画面太暗，请重新对准圆心。",
        _ when message.Contains("black level", StringComparison.Ordinal) => "黑场过亮，请检查环境漏光和手机屏幕反光。",
        _ when message.Contains("moved", StringComparison.Ordinal) => "检测到移动，请重新放置并保持稳定。",
        _ when message.Contains("flicker", StringComparison.Ordinal) => "读数波动或灰阶无法分辨，请检查频闪并尝试后摄。",
        _ => message,
    });

    private void DrawComparison(CalibrationRun run)
    {
        TrialChart.Visibility = Visibility.Visible;
        TrialLines.Children.Clear();
        void Plot(DisplayReport report, Brush stroke, string label, double x)
        {
            var line = new Polyline { Stroke = stroke, StrokeThickness = 2 };
            line.Points.Add(new Point(8, 140));
            foreach (var p in report.Tone.Points.OrderBy(p => p.Code))
                line.Points.Add(new Point(8 + 330 * p.Code / 255, 140 - 130 * p.Fraction));
            line.Points.Add(new Point(338, 10));
            TrialLines.Children.Add(line);
            var text = new TextBlock { Text = label, Foreground = stroke };
            Canvas.SetLeft(text, x);
            Canvas.SetTop(text, 5);
            TrialLines.Children.Add(text);
        }
        Plot(run.BeforeReport, Brushes.DarkOrange, Local("Before", "校正前"), 12);
        Plot(run.AfterReport, Brushes.DodgerBlue, Local("After", "校正后"), 88);
    }
}
