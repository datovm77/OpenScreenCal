using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using SoftCal.App.Services;
using SoftCal.Windows.Gamma;
using SoftCal.Windows.ColorManagement;

namespace SoftCal.App;
public partial class MainWindow
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    private sealed class TrialLog(string folder,Action<string> show):IProgress<string>
    {
        private readonly object _gate=new();
        public void Report(string message)
        {
            lock(_gate) File.AppendAllText(Path.Combine(folder,"run.log"),$"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
            show(message);
        }
    }
    private static string CreateTrialDir()
    {
        var dir=Path.Combine(AppPaths.Reports,$"MHC-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private async Task CalibrateV11Async(bool blue=false)
    {
        if (Busy || BlockedHere || Simulated || !ContactMode || SelectedMonitor is not {} screen || MeasuringPhone is not {} sensor) return;
        if (InstallKey is not {} installKey || !CanChangeWindows()) return;
        if (sensor.Capabilities is not {Raw:true,ManualSensor:true} || screen.AdvancedColor?.AdvancedColorActive!=false ||
            !CalibrationInstaller.SupportsHardware(screen))
        {
            Log(Local("Use a manual RAW rear camera and an MHC2 display in SDR with Auto Color Management off.",
                "需要支持手动 RAW 的后摄和支持 MHC2 的显示器，请关闭 HDR 与自动颜色管理。"));
            return;
        }
        if (CalibrationInstaller.Current(installKey)!=null)
        {
            Log(Local("Remove the current calibration before measuring a fresh baseline.","请先移除已有校正，再测量原屏。"));
            return;
        }
        var identity=CalibrationIdentity;
        var mode=CurrentProfileName;
        if (MessageBox.Show(this,blue?Local(
            "Measure V21 using local screen capture and the phone? Capture frames stay in memory. After verification you can save the model and keep OpenScreenCal running for live correction. Esc stops it.",
            "使用手机和本机桌面捕获验证 V21？不保存桌面画面。验证通过后可保存模型，运行软件时实时校色，按 Esc 可停止。"):Local(
            "Temporarily test Windows color profiles and restore your original settings? You can keep a verified result afterwards.",
            "测量期间将临时切换 Windows 颜色配置，测完恢复原设置。通过复测后可选择保留。现在开始？"),blue?"OpenScreenCal · V21":"MHC2",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        string dir;
        try {dir=CreateTrialDir();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Log(e.Message);return;}
        var logger=new TrialLog(dir,line=>Dispatcher.BeginInvoke(()=>Log(line)));
        if (_step!=CalibrateIndex) {logger.Report("STOP · display busy");return;}
        using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(35));
        _calibrating=cts;
        CalibrateLog.Clear();
        _calibrationLog.Clear();
        SetCalibrating(true,true);
        using var esc=new System.Threading.Timer(_=>{
            if (GetAsyncKeyState(27)<0 || File.Exists(Path.Combine(dir,"cancel")))
                try {cts.Cancel();}catch(ObjectDisposedException){}
        },null,80,50);
        async Task Place(CancellationToken token)
        {
            logger.Report("GUIDE_VISIBLE");
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            while(GetAsyncKeyState(32)<0) await Task.Delay(25,timeout.Token);
            while(GetAsyncKeyState(32)>=0) await Task.Delay(25,timeout.Token);
            logger.Report("SPACE_ACCEPTED");
        }
        try
        {
            MhcTrial.Preflight(screen);
            var request=CalibrationRequest() with{WaitForPlacement=Place};
            logger.Report($"PAIRED · camera={sensor.Capabilities.Camera?.Id} raw={sensor.Capabilities.Raw} hz={screen.RefreshRateHz}");
            var target=DisplayTarget.Of(screen)!.Value;
            var key=PerUserProfiles.DeviceKey(screen)!;
            var initial=PerUserProfiles.IsOn(key);
            var prior=DisplayProfileAssociation.GetDefault(target);
            var systemPrior=DisplayProfileAssociation.GetDefault(target,true);
            var original=new GdiGammaRampDevice(screen.DeviceName).Read();
            StepAside(null);
            int[][]? nodes=null;
            VerifiedMhc? verified=null;
            if(blue)nodes=await MeasurementSession.VerifyBlueAsync(request,logger,cts.Token);
            else verified=await MeasurementSession.VerifyHardwareAsync(request,dir,logger,cts.Token);
            StepBack();
            bool Restored()=>SameMonitor(screen) && identity==CalibrationIdentity && PerUserProfiles.IsOn(key)==initial &&
                prior==DisplayProfileAssociation.GetDefault(target) && systemPrior==DisplayProfileAssociation.GetDefault(target,true) && new GdiGammaRampDevice(screen.DeviceName).Read().SameAs(original)
                && !AppSafety.Journal.Pending().Any();
            if(!Restored()) throw new MeasurementStoppedException("Check restoration before continuing.");
            logger.Report(Local("Measurement report ","测量记录 ")+dir);
            System.Media.SystemSounds.Asterisk.Play();
            if(blue)
            {
                cts.Token.ThrowIfCancellationRequested();
                if(nodes==null || !Restored())throw new MeasurementStoppedException("No verified V21 model.");
                MhcTrial.Preflight(screen);
                var model=BlueProfile.Create(screen,nodes);
                if(MessageBox.Show(this,Local(
                    "Verification passed. Save this display's V21 model, replacing any previous V21 model, and enable it now? Remove the phone first. Live correction requires this app to stay open.",
                    "复测通过。请移开手机。保存并启用这台显示器的 V21 模型？这会替换旧的 V21 模型。实时校色需要保持软件运行。"),
                    "OpenScreenCal",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
                cts.Token.ThrowIfCancellationRequested();
                if(!Restored() || BlockedHere)throw new MeasurementStoppedException("Display changed.");
                MhcTrial.Preflight(screen);
                model.ValidateFor(screen);
                _blueStore.Save(model);
                RefreshBlue();
                await StartBlue(screen,model);
                return;
            }
            if(verified==null)
            {
                logger.Report(Local("Verification failed. Original settings restored.", "复测未通过，已恢复原设置。"));
                return;
            }
            cts.Token.ThrowIfCancellationRequested();
            logger.Report(Local("Verified. Original settings restored.", "复测通过，试测配置已撤回。"));
            if(MessageBox.Show(this,Local(
                $"Keep the verified correction for {CalibratedDisplayName} as your Windows default profile? Use Remove to undo it.",
                $"将通过复测的校正设为 {CalibratedDisplayName} 的 Windows 用户默认颜色配置？可通过“移除”恢复。"),
                Title,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            cts.Token.ThrowIfCancellationRequested();
            if(!Restored() || BlockedHere || CalibrationInstaller.Current(installKey)!=null)
                throw new MeasurementStoppedException("Display or profile changed. Measure again.");
            MhcTrial.Preflight(screen);
            SetCalibrating(true,false);
            const string description="gamma 2.2, neutral grays";
            var filename=$"SoftCal-V11-{Guid.NewGuid():N}.icc";
            var (record,lines)=await CalibrationInstaller.InstallAsync(screen,installKey,mode,verified.Profile,
                filename,verified.Curves,description,null,CancellationToken.None);
            foreach(var line in lines)logger.Report(line);
            if(record==null)throw new MeasurementStoppedException("Windows did not install the profile.");
            try
            {
                if(!record.Hardware || !CalibrationInstaller.Check(record,screen).Loaded ||
                   DisplayProfileAssociation.GetDefault(target)!=filename || PerUserProfiles.IsOn(key)!=true ||
                   !File.ReadAllBytes(Path.Combine(ColorProfileStore.ColorDirectory(),filename)).SequenceEqual(SoftCal.Icc.IccWriter.Write(verified.Profile)))
                    throw new MeasurementStoppedException("Installation readback failed.");
            }
            catch
            {
                foreach(var line in await CalibrationInstaller.RevertAsync(record,screen,false,CancellationToken.None))logger.Report(line);
                throw new MeasurementStoppedException("Installation verification failed. Check recovery log.");
            }
            logger.Report(Local("Saved to Windows. Use Remove to restore.","已保留 Windows 校正。点击“移除”可恢复原配置。"));
            if(SettingsKey is {} profilesKey)
                Profiles.SetCalibration(profilesKey,mode,new ProfileCalibration(filename,description,DateTime.Now,null));
        }
        catch(OperationCanceledException){logger.Report("CANCELLED");}
        catch(Exception ex)
        {
            File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());
            logger.Report($"STOP · {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            StepBack();
            if (ReferenceEquals(_phone,sensor))
            {
                _phone=null;
                try { await sensor.DisposeAsync(); } catch(Exception e) {logger.Report(e.Message);}
            }
            _calibrating=null;
            SetCalibrating(false,false);
            logger.Report($"END · pending={AppSafety.Journal.Pending().Count}");
        }
    }
}
