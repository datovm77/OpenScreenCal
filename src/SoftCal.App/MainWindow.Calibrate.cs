using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using SoftCal.App.Services;
using SoftCal.Core.Analysis;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Displays;
using SoftCal.Core.Measurement;
using SoftCal.Icc;
using SoftCal.Windows.AdvancedColor;
using SoftCal.Windows.ColorManagement;
using SoftCal.Windows.Displays;

namespace SoftCal.App;

/// <summary>Advanced, the Windows calibration file: create calibration curves (a trial with the curves loaded), then
/// install them as a Windows color profile, or remove an installed one.</summary>
public partial class MainWindow
{
    /// <summary>A Quick measurement this old or newer, of the same display, profile and camera, is the calibration's
    /// starting point (saves 2 minutes); older, the display or the camera may have changed since.</summary>
    private static readonly TimeSpan ReuseFor = TimeSpan.FromMinutes(30);

    private CancellationTokenSource? _calibrating;
    private string? _redirected;
    private bool _redirectChecked;
    private LastMeasurement? _lastMeasured;
    private CalibrationRun? _calibration;

    /// <summary>What <see cref="_calibration"/> was made for (display, simulator or not, profile): it is installed only
    /// for that.</summary>
    private string? _calibrationFor;
    private CalibrationTarget? _calibrationTarget;
    private string? _calibrationFolder;
    private string? _calibrationStamp;

    /// <summary>The log in English, as saved (<c>CalibrateLog</c> shows it in the user's language).</summary>
    private readonly StringBuilder _calibrationLog = new();

    /// <summary>The latest full report's measurement (Advanced) and what it measured.</summary>
    internal sealed record LastMeasurement(DisplayMeasurement Measurement, MeasurementRequest Request, DateTime At);

    /// <summary>The app this copy of SoftCal runs inside, when Windows redirects its settings there (checked once).</summary>
    private string? Redirected
    {
        get
        {
            if (!_redirectChecked)
            {
                (_redirected, _redirectChecked) = (AppPaths.RedirectedTo(), true);
            }

            return _redirected;
        }
    }

    /// <summary>False (and says why) when this copy cannot change what Windows uses.</summary>
    private bool CanChangeWindows()
    {
        if (Redirected is not { } package)
        {
            return true;
        }

        Log($"Not done: this copy of SoftCal runs inside another app ({package}), and Windows keeps its settings changes inside that app, so Windows would not see them. Close SoftCal and start it from Explorer (run.bat) or the Start menu.");
        return false;
    }

    private string CalibratedDisplayName => Simulated ? "Demo display" : SelectedMonitor?.FriendlyName ?? SelectedMonitor?.DeviceName ?? "display";

    private string? InstallKey => Simulated ? null : SelectedDisplayKey ?? SelectedMonitor?.DeviceName;

    private MeasurementRequest CalibrationRequest() =>
        new(SelectedMonitor, null, Simulated, SelectedPanel, CurrentProfileName, Phone: MeasuringPhone);

    /// <summary>The display, simulator or not, and profile chosen now, as a calibration is made for them.</summary>
    private string CalibrationIdentity => $"{(Simulated ? "simulated" : InstallKey ?? "?")}|{CurrentProfileName}";

    /// <summary>Drops curves made but not installed (another display, profile or the simulator was chosen since).</summary>
    private void DiscardCalibration()
    {
        _calibration = null;
        _calibrationFor = null;
        ShowCalibrationRows(null);
        UpdateCalibrationButtons();
    }

    /// <summary>Creating or verifying measures, so the camera must have been placed in step 3 (this screen can be
    /// opened before that, when only Check and Remove make sense).</summary>
    private bool CameraPlaced => Simulated || ContactMode;

    private void PrepareCalibration()
    {
        if (_calibration is not null && _calibrationFor != CalibrationIdentity)
        {
            DiscardCalibration();
            Log("The curves created earlier were for another display, profile or the demo mode, so they were dropped.");
        }

        DemoToneOptions.Visibility=Simulated ? Visibility.Visible : Visibility.Collapsed;
        ReferenceTools.Visibility=Simulated ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.Visibility=DiscardButton.Visibility=Simulated ? Visibility.Visible : Visibility.Collapsed;
        if(!Simulated)
        {
            RemeasureCheck.Visibility=Visibility.Collapsed;
            CalibrationBaseText.Text=CameraPlaced
                ? Local("Keep brightness fixed and press Space when the lens is in place.", "亮度保持不变，镜头对准圆心后按空格。")
                : Local("Scan the QR code to calibrate. An installed profile can be removed without your phone.", "扫码后可开始校色。移除已安装的校正不需要手机。");
            RefreshInstalled();
            return;
        }
        var reusable = Reusable(CalibrationRequest());
        CalibrationBaseText.Text = Tr(Simulated
            ? "Demo mode: nothing on this PC changes."
            : !CameraPlaced
                ? "Place the camera (step 3) to create or verify. Check and Remove work without it."
            : reusable is { } last
                ? string.Create(CultureInfo.CurrentCulture, $"Starts from the report measured at {last.At:HH:mm}.")
                : "Measures the display first (about 2 minutes).");
        RemeasureCheck.Visibility = reusable is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshInstalled();
    }

    /// <summary>The last Quick measurement when it is recent and measured the same display, profile and camera.</summary>
    private LastMeasurement? Reusable(MeasurementRequest request)
    {
        if (request.Simulated || _lastMeasured is not { } last || last.Request.Simulated || DateTime.Now - last.At > ReuseFor)
        {
            return null;
        }

        return last.Request.Monitor?.DeviceName == request.Monitor?.DeviceName
            && last.Request.CameraId == request.CameraId
            && string.Equals(last.Request.Profile ?? string.Empty, request.Profile ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                ? last
                : null;
    }

    private CalibrationTarget SelectedTarget() => new(
        ToneTargetBox.SelectedIndex switch
        {
            1 => ToneTarget.Srgb,
            2 => ToneTarget.KeepNative,
            _ => ToneTarget.Gamma,
        },
        ToneTargetBox.SelectedIndex switch { 3 => 2.4, 4 => ParseGamma(), _ => 2.2 },
        NeutralGraysCheck.IsChecked == true);

    private static string Describe(CalibrationTarget target) =>
        (target.Tone switch
        {
            ToneTarget.Srgb => "sRGB curve",
            ToneTarget.KeepNative => "own tone",
            _ => string.Create(CultureInfo.InvariantCulture, $"gamma {target.Gamma:0.0#}"),
        }) + (target.NeutralGrays ? ", neutral grays" : ", grays as they are");

    private async void CalibrateStart_Click(object sender, RoutedEventArgs e)
    {
        if (Busy)
        {
            return;
        }

        if (!Simulated)
        {
            await CalibrateV11Async();
            return;
        }

        // Busy from the first moment: a second click, or the menu, must not start anything while the camera view closes.
        if (SelectedTarget().Gamma is not (>= 1.4 and <= 3.2))
        {
            Log(Local("Enter gamma from 1.4 to 3.2.", "请输入 1.4 到 3.2 之间的 Gamma。"));
            return;
        }
        var calibrating = _calibrating = new CancellationTokenSource();
        var request = CalibrationRequest();
        var identity = CalibrationIdentity;
        var before = request.Contact || RemeasureCheck.IsChecked == true ? null : Reusable(request);
        var target = SelectedTarget();
        _calibration = null;
        _calibrationFor = null;
        ShowCalibrationRows(null);
        CalibrationBeforeColumn.Header = Tr("Now (no curves)");
        CalibrationAfterColumn.Header = Tr("With the curves");
        CalibrateLog.Clear();
        _calibrationLog.Clear();
        SetCalibrating(true, cancellable: true);
        var progress = new Progress<string>(Log);
        Log(string.Create(CultureInfo.CurrentCulture, $"Target: {Describe(target)}, for {CalibratedDisplayName}{(request.Profile is { } profile ? $", profile {profile}" : string.Empty)}."));
        if (before is not null)
        {
            Log(string.Create(CultureInfo.CurrentCulture, $"Starting from the measurement made at {before.At:HH:mm}."));
        }

        try
        {
            StepAside(null);
            var run = await MeasurementSession.CalibrateAsync(request, before?.Measurement, target, RefineCheck.IsChecked == true, progress, calibrating.Token);
            calibrating.Token.ThrowIfCancellationRequested();
            if (identity != CalibrationIdentity || _monitorsStale && !SameMonitor(request.Monitor))
                throw new MeasurementStoppedException("The selected display changed.");
            _calibration = run;
            _calibrationFor = identity;
            _calibrationTarget = target;
            ShowCalibration(run, target);
            System.Media.SystemSounds.Asterisk.Play();
            SaveCalibrationFiles(run);
            if (request.Survey is { } captured)
            {
                var file = System.IO.Path.Combine(_calibrationFolder!, _calibrationStamp + ".survey.json");
                File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { Survey = captured, Decision = run.Spatial }));
            }
            Log(Local("Reports saved in ", "报告已保存至 ") + _calibrationFolder);
        }
        catch (OperationCanceledException)
        {
            Log(Local("Cancelled. Check restoration messages above.", "已取消。请查看上方恢复记录。"));
        }
        catch (Exception ex) when (ex is MeasurementStoppedException or MeasurementException)
        {
            System.Media.SystemSounds.Hand.Play();
            Log("Stopped: " + FriendlyFailure(ex.Message));
        }
#pragma warning disable CA1031 // An async void handler must never let an error crash the app; it is shown and logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            var log = AppPaths.WriteErrorLog(ex);
            Log($"{ex.GetType().Name} · {ex.Message}{Environment.NewLine}{log}");
        }
        finally
        {
            calibrating.Dispose();
            if (ReferenceEquals(_calibrating, calibrating))
            {
                _calibrating = null;
            }

            StepBack();
            SetCalibrating(false, cancellable: false);
        }
    }

    private void CalibrateCancel_Click(object sender, RoutedEventArgs e) => _calibrating?.Cancel();

    private void ShowCalibration(CalibrationRun run, CalibrationTarget target)
    {
        var targetGamma = target.Tone == ToneTarget.KeepNative ? run.BeforeReport.Tone.EffectiveGamma : target.Gamma;
        var rows = ReportComparison.Compare(run.BeforeReport, run.AfterReport, targetGamma).Select(ToItem).ToList();
        rows.Add(new ComparisonItem(
            Tr("Levels kept (red / green / blue, of 256)"),
            Directed("256 / 256 / 256"),
            Directed($"{run.Curves.LevelsKept(0)} / {run.Curves.LevelsKept(1)} / {run.Curves.LevelsKept(2)}"),
            string.Empty));
        rows.Insert(0, new ComparisonItem(Local("Relative RMS error (codes)", "相对均方根误差（码值）"),
            $"{TrialQuality.Error(run.Before, run.Before, target):F2}", $"{TrialQuality.Error(run.After, run.Before, target):F2}", ""));
        if (target.Tone == ToneTarget.Srgb) rows.RemoveRange(1, 2);
        ShowCalibrationRows(rows);
        DrawComparison(run);
    }

    /// <summary>The before/after table, shown only when it has rows.</summary>
    private void ShowCalibrationRows(IReadOnlyList<ComparisonItem>? rows)
    {
        if (rows is null) TrialChart.Visibility = Visibility.Collapsed;
        CalibrationTable.ItemsSource = rows;
        CalibrationTable.Visibility = rows is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The calibration's readings and log go next to the reports (named so they are not listed as reports).</summary>
    private void SaveCalibrationFiles(CalibrationRun run)
    {
        _calibrationFolder = ReportFolder(run.AfterReport.DisplayKey, Simulated);
        Directory.CreateDirectory(_calibrationFolder);
        _calibrationStamp = run.AfterReport.CreatedUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var stem = System.IO.Path.Combine(_calibrationFolder, _calibrationStamp + ".calibration");
        File.WriteAllText(stem + "-before.measurement.json", ReportWriter.MeasurementToJson(run.Before));
        File.WriteAllText(stem + "-after.measurement.json", ReportWriter.MeasurementToJson(run.After));
        File.WriteAllText(stem + "-before.html", ReportWriter.ToHtml(run.BeforeReport));
        File.WriteAllText(stem + "-curves.json", System.Text.Json.JsonSerializer.Serialize(new { Target = _calibrationTarget, run.Curves }));
        File.WriteAllText(stem + "-after.html", ReportWriter.ToHtml(run.AfterReport));
        SaveCalibrationLog();
    }

    private void SaveCalibrationLog()
    {
        if (_calibrationFolder is null || _calibrationStamp is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(System.IO.Path.Combine(_calibrationFolder, _calibrationStamp + ".calibration.log.txt"), _calibrationLog.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("The log could not be saved: " + ex.Message);
        }
    }

    // The simulator can only export a local file. Real calibration is committed by CalibrateV11Async.
    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (!Simulated || Busy || _calibration is not {} run || _calibrationFor!=CalibrationIdentity) return;
        try
        {
            var now=DateTime.Now;
            var fileName=CalibrationProfile.FileName(CalibratedDisplayName, CurrentProfileName, now);
            var profile=CalibrationProfile.Create(System.IO.Path.GetFileNameWithoutExtension(fileName),Primaries(),run.After,run.Curves,now.ToUniversalTime());
            Directory.CreateDirectory(CalibrationInstaller.ProfilesFolder);
            var path=System.IO.Path.Combine(CalibrationInstaller.ProfilesFolder,fileName);
            File.WriteAllBytes(path,IccWriter.Write(profile));
            Log("Demo profile saved locally: "+path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(ex.Message); }
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        DiscardCalibration();
        Log("Discarded: nothing was installed.");
        SaveCalibrationLog();
    }

    private async void CheckCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (InstallKey is not { } key || CalibrationInstaller.Current(key) is not { } record || SelectedMonitor is not { } monitor)
        {
            return;
        }

        try
        {
            var check = CalibrationInstaller.Check(record, monitor);
            Log(check.Message);
            if (check.Fixes.Count == 0 || !CanChangeWindows() || !ConfirmRepair(check.Fixes))
            {
                return;
            }

            _calibrating = new CancellationTokenSource();
            SetCalibrating(true, cancellable: false);
            try
            {
                var (repaired, log) = await CalibrationInstaller.RepairAsync(record, monitor, CancellationToken.None);
                foreach (var line in log)
                {
                    Log(line);
                }

                Log(CalibrationInstaller.Check(repaired, monitor).Message);
            }
            finally
            {
                _calibrating?.Dispose();
                _calibrating = null;
                SetCalibrating(false, cancellable: false);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or IccFormatException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            Log("Could not check: " + ex.Message);
        }
    }

    /// <summary>Asks before fixing what Check found (the log says why each is needed).</summary>
    private bool ConfirmRepair(IReadOnlyList<string> fixes) => MessageBox.Show(
        this,
        string.Join(
            Environment.NewLine,
            [
                Tr("Check found something to fix (see the log). Fix it now?"),
                string.Empty,
                .. fixes.Select(f => "• " + Tr(f)),
                string.Empty,
                Tr("Remove puts all of it back."),
            ]),
        Title,
        MessageBoxButton.OKCancel,
        MessageBoxImage.Question,
        MessageBoxResult.Cancel) == MessageBoxResult.OK;

    /// <summary>Measures the display as Windows shows it, with the installed curves left on, and compares it with the
    /// calibration run's measurement before the curves (and, in the log, with the trial).</summary>
    private async void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (Busy)
        {
            return;
        }

        // Busy from the first moment, and everything that can fail (the display may be off) inside the try.
        var calibrating = _calibrating = new CancellationTokenSource();
        SetCalibrating(true, cancellable: true);
        try
        {
            if (InstallKey is not { } key || CalibrationInstaller.Current(key) is not { } record || SelectedMonitor is not { } monitor)
            {
                return;
            }

            CalibrateLog.Clear();
            _calibrationLog.Clear();
            var check = CalibrationInstaller.Check(record, monitor);
            Log(check.Message);
            if (!check.Loaded)
            {
                Log("Verify measures what Windows shows with the calibration loaded, so it would not tell anything now.");
                return;
            }

            StepAside(null);
            var request = CalibrationRequest() with { KeepCurves = true };
            var (before, trial) = TrialReports(record, request);
            var outcome = await MeasurementSession.VerifyAsync(request, new Progress<string>(Log), calibrating.Token);
            var now = outcome.Report;
            var targetGamma = record.Target.StartsWith("own tone", StringComparison.Ordinal) && before is not null ? before.Tone.EffectiveGamma : 2.2;
            if (before is not null)
            {
                CalibrationBeforeColumn.Header = Tr("Before calibrating (no curves)");
                CalibrationAfterColumn.Header = TrFormat("Now, calibrated ({0})", now.CreatedUtc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture));
                ShowCalibrationRows(ReportComparison.Compare(before, now, targetGamma).Select(ToItem).ToList());
            }

            double? drift = null;
            if (trial is not null)
            {
                drift = Math.Abs(HalfCode(now) - HalfCode(trial));
                Log(string.Create(
                    CultureInfo.CurrentCulture,
                    $"Trial at {trial.CreatedUtc.ToLocalTime():HH:mm}: gamma {trial.Tone.EffectiveGamma:0.00}, half of white at code {HalfCode(trial):0.0}. Now: gamma {now.Tone.EffectiveGamma:0.00}, half of white at code {HalfCode(now):0.0}."));
            }

            Log(drift switch
            {
                null => "Done.",
                <= 1.5 => "Done: the display shows what the trial measured, so the installed calibration works as intended.",
                _ => "Done, but the display differs from the trial by more than a code: the monitor (or the camera's position) changed since. Create the calibration again if it stays so.",
            });
            SaveVerification(outcome);
        }
        catch (OperationCanceledException)
        {
            Log("Cancelled. Nothing was changed.");
        }
        catch (Exception ex) when (ex is MeasurementStoppedException or MeasurementException)
        {
            System.Media.SystemSounds.Hand.Play();
            Log("Stopped: " + FriendlyFailure(ex.Message));
        }
#pragma warning disable CA1031 // An async void handler must never let an error crash the app; it is shown and logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            var log = AppPaths.WriteErrorLog(ex);
            Log($"Stopped by an unexpected error: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}Details: {log}");
        }
        finally
        {
            calibrating.Dispose();
            if (ReferenceEquals(_calibrating, calibrating))
            {
                _calibrating = null;
            }

            StepBack();
            SetCalibrating(false, cancellable: false);
        }
    }

    /// <summary>The code giving half of white (the tree's first level).</summary>
    private static double HalfCode(DisplayReport report) =>
        report.Tone.Points.OrderBy(p => Math.Abs(p.Fraction - 0.5)).First().Code;

    /// <summary>The calibration run's reports: the display before the curves, and with the trial curves. Older records
    /// have no stamp: the newest run before the installation is taken.</summary>
    private static (DisplayReport? Before, DisplayReport? Trial) TrialReports(InstalledCalibration record, MeasurementRequest request)
    {
        var folder = System.IO.Path.Combine(AppPaths.Reports, record.DisplayKey);
        var stamp = record.TrialStamp;
        if (stamp is null && Directory.Exists(folder))
        {
            stamp = Directory.GetFiles(folder, "*.calibration-before.measurement.json")
                .Where(f => File.GetLastWriteTime(f) <= record.InstalledAt.LocalDateTime)
                .Select(f => System.IO.Path.GetFileName(f).Split('.')[0])
                .Order(StringComparer.Ordinal)
                .LastOrDefault();
        }

        if (stamp is null)
        {
            return (null, null);
        }

        var context = MeasurementSession.Context(request, request.CameraName ?? "camera");
        DisplayReport? Load(string name)
        {
            var path = System.IO.Path.Combine(folder, $"{stamp}.calibration-{name}.measurement.json");
            try
            {
                return File.Exists(path) && ReportWriter.MeasurementFromJson(File.ReadAllText(path)) is { } m
                    ? DisplayAnalysis.Analyze(m, context) with { CreatedUtc = File.GetLastWriteTimeUtc(path) }
                    : null;
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
            {
                return null;
            }
        }

        return (Load("before"), Load("after"));
    }

    private void SaveVerification(MeasurementOutcome outcome)
    {
        var folder = ReportFolder(outcome.Report.DisplayKey, Simulated);
        Directory.CreateDirectory(folder);
        var stem = System.IO.Path.Combine(folder, outcome.Report.CreatedUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".verify");
        File.WriteAllText(stem + ".measurement.json", ReportWriter.MeasurementToJson(outcome.Measurement));
        File.WriteAllText(stem + ".html", ReportWriter.ToHtml(outcome.Report));
        File.WriteAllText(stem + ".log.txt", _calibrationLog.ToString());
    }

    private async void Revert_Click(object sender, RoutedEventArgs e)
    {
        if (Busy)
        {
            return;
        }

        InstalledCalibration? found;
        try
        {
            found = InstallKey is { } installKey ? CalibrationInstaller.Current(installKey) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("Could not read the installed calibration: " + ex.Message);
            return;
        }

        if (found is not { } record || SelectedMonitor is not { } monitor || !CanChangeWindows())
        {
            return;
        }

        // Only a calibration from before SoftCal had its own loader turned Windows' loader on.
        var restoreLoader = RestoreLoaderCheck.IsChecked == true && !record.UsesSoftCalLoader && CalibrationInstaller.NeedsWindowsLoaderBack(record);
        var othersNeedLoader = CalibrationInstaller.ForLoader().Any(r => r.DisplayKey != record.DisplayKey);
        var text = string.Join(
            Environment.NewLine,
            $"Remove SoftCal's calibration from {CalibratedDisplayName}?",
            string.Empty,
            $"• Removes {record.ProfileFile} from the display and from Windows' color profiles.",
            $"• Makes {record.PreviousDefault ?? "no profile"} your default again{(record.PerUserWasOn ? string.Empty : ", and turns 'Use my settings for this device' back off (Windows then uses the system's profile, as before)")}.",
            Local("• Restores the saved GPU curves (legacy records use linear).", "• 恢复备份的显卡曲线（旧版记录使用线性曲线）。"),
            record.Hardware
                ? string.Empty
                : !othersNeedLoader
                ? "• Removes SoftCal's loader from your startup apps and stops it."
                : "• Keeps SoftCal's loader for the other calibrated display.",
            restoreLoader
                ? $"• Turns 'Use Windows display calibration' back {(record.LoaderSwitchWasOn ? "on" : "off")}, as it was (administrator prompt)."
                : "• Leaves 'Use Windows display calibration' as it is now.");
        if (MessageBox.Show(this, Tr(text), Title, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }

        _calibrating = new CancellationTokenSource();
        SetCalibrating(true, cancellable: false);
        try
        {
            foreach (var line in await CalibrationInstaller.RevertAsync(record, monitor, restoreLoader, CancellationToken.None))
            {
                Log(line);
            }

            // Its profile does not keep it either: applying that profile no longer brings it back.
            if (SettingsKey is { } profilesKey && OwnerOf(record) is { } owner)
            {
                try
                {
                    Profiles.SetCalibration(profilesKey, owner, null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Log($"The profile {owner} still names it ({ex.Message}).");
                }
            }

            Log("Removed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or System.Security.SecurityException)
        {
            Log("Remove stopped: " + ex.Message);
        }
        finally
        {
            _calibrating?.Dispose();
            _calibrating = null;
            SetCalibrating(false, cancellable: false);
            SaveCalibrationLog();
        }
    }

    /// <summary>The display's primaries and white from its EDID (the camera does not measure absolute color); sRGB's
    /// when the EDID is missing.</summary>
    private RgbPrimaries Primaries()
    {
        if (!Simulated && SelectedMonitor?.Edid is { } bytes)
        {
            try
            {
                return Edid.Parse(bytes).Chromaticities;
            }
            catch (EdidFormatException)
            {
                // Fall through to sRGB.
            }
        }

        return RgbPrimaries.Srgb;
    }

    private void RefreshInstalled()
    {
        var record = InstallKey is { } key ? CalibrationInstaller.Current(key) : null;
        var owner = record is null ? null : OwnerOf(record);
        InstalledText.Text = Simulated
            ? Tr("Demo mode: nothing is installed on this PC.")
            : record is null
                ? Tr("No SoftCal calibration installed.")
                : TrFormat(
                    "Installed: the calibration of {0} ({1}, {2}).",
                    owner ?? Tr("no profile"),
                    Tr(record.Target),
                    record.InstalledAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture))
                    + (record.Hardware ? " " + Tr("Windows applies it itself (hardware calibration).") : string.Empty)
                    + (string.Equals(owner, CurrentProfileName, StringComparison.OrdinalIgnoreCase) ? string.Empty : " " + TrFormat("To switch to {0}'s, load {1} in step 2.", CurrentProfileName, CurrentProfileName));
        RestoreLoaderCheck.Visibility = record is { Hardware:false, UsesSoftCalLoader: false } ? Visibility.Visible : Visibility.Collapsed;
        UpdateCalibrationButtons();
    }

    /// <summary>The profile an installed calibration belongs to (null: none, e.g. made before profiles for a picture
    /// mode no profile is named after).</summary>
    private string? OwnerOf(InstalledCalibration record)
    {
        if (SettingsKey is not { } key)
        {
            return null;
        }

        try
        {
            AdoptInstalledCalibration(key);
            return Profiles.List(key).FirstOrDefault(p => string.Equals(p.Calibration?.File, record.ProfileFile, StringComparison.OrdinalIgnoreCase))?.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void UpdateCalibrationButtons()
    {
        var busy = _calibrating is not null;
        CalibrateStartButton.IsEnabled = !busy && CameraPlaced && !BlockedHere && (Simulated || MeasuringPhone?.Capabilities is {Raw:true,ManualSensor:true});
        BlueMeasure.Visibility=!Simulated && ContactMode?Visibility.Visible:Visibility.Collapsed;
        BlueMeasure.Content=Local("Measure V21","V21 实时校色");
        BlueMeasure.IsEnabled=CalibrateStartButton.IsEnabled && _desktop==null;
        RefreshBlue();
        ReferenceTools.IsEnabled = !busy;
        InstallButton.IsEnabled = !busy && _calibration is not null;
        InstallButton.Content = Tr(Simulated ? "Save the file" : "Install…");
        DiscardButton.IsEnabled = !busy && _calibration is not null;
        var installed = !busy && InstallKey is { } key && CalibrationInstaller.Current(key) is not null && SelectedMonitor is not null;
        CheckCalibrationButton.IsEnabled = installed;
        VerifyButton.IsEnabled = installed && CameraPlaced && !BlockedHere;
        RevertButton.IsEnabled = installed;
    }

    private void SetCalibrating(bool on, bool cancellable)
    {
        CalibrateCancelButton.IsEnabled = on && cancellable;
        CalibrateBusy.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        ToneTargetBox.IsEnabled = CustomGamma.IsEnabled = !on;
        NeutralGraysCheck.IsEnabled = !on;
        RefineCheck.IsEnabled = !on;
        RemeasureCheck.IsEnabled = !on;
        if (!on)
        {
            RefreshInstalled();
        }

        UpdateCalibrationButtons();
        UpdateNavigation();
    }

    /// <summary>Shown in the user's language (the measuring's own technical lines have no translation); kept in English
    /// for the file.</summary>
    private void Log(string line)
    {
        _calibrationLog.AppendLine(line);
        CalibrateLog.Visibility = Visibility.Visible;
        CalibrateLog.AppendText(Tr(line) + Environment.NewLine);
        CalibrateLog.ScrollToEnd();
    }
}
