using System.IO;
using System.Security.Cryptography;
using SoftCal.Core.Calibration;
using SoftCal.Core.Color;
using SoftCal.Core.Displays;
using SoftCal.Icc;
using SoftCal.Windows.ColorManagement;
using SoftCal.Windows.Displays;
using SoftCal.Windows.Gamma;
using SoftCal.Windows.Safety;

namespace SoftCal.App.Services;

// One unique profile per session. Never replace another profile or touch startup/loader preferences.
internal sealed record MhcOriginal(string File, string Digest, string? Previous, string? SystemDefault, bool UserOn);
internal sealed class MhcRecovery : IStateRestorer
{
    public string Kind => MhcTrial.Kind;
    public RestoreResult Restore(JournalEntry entry)
    {
        var old = StateJournal.Read<MhcOriginal>(entry) ?? throw new InvalidDataException("Invalid MHC2 snapshot.");
        var monitor = DisplayEnumerator.List().SingleOrDefault(x => x.MonitorDevicePath == entry.Key);
        if (monitor == null) return RestoreResult.Deferred("Reconnect the original display.");
        return MhcTrial.Restore(monitor,old);
    }
}

internal sealed class MhcTrial : IDisposable
{
    public const string Kind = "mhc-test";
    private readonly DisplayMonitor _monitor;
    private readonly string _path;
    private readonly string _key;
    private readonly DisplayTarget _target;
    private readonly MhcOriginal _old;
    private bool _done;
    private readonly IProgress<string> _log;
    private static void Check(bool ok,string message)
    {
        if (!ok) throw new MeasurementStoppedException("MHC2 · "+message);
    }
    private static bool Same(string? a,string? b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private static bool Owned(MhcOriginal state)
    {
        var f = state.File;
        return f.StartsWith("SoftCalTrial-",StringComparison.Ordinal) && f.EndsWith(".icc",StringComparison.Ordinal) &&
            f.Length == 49 && Guid.TryParseExact(f[13..^4],"N",out _) &&
            Hash(File.ReadAllBytes(Path.Combine(ColorProfileStore.ColorDirectory(),f))) == state.Digest;
    }

    internal static IccProfile Profile(CalibrationCurves curves, RgbPrimaries primaries, DisplayLuminance light, string name)
    {
        Check(Enumerable.Range(0,3).All(c=>curves[c].Count==256 && curves[c][0]==0 && curves[c][255]==255 &&
            curves[c].Select((v,k)=>double.IsFinite(v) && Math.Abs(v-k)<=1.76 &&
            (k==0 || v-curves[c][k-1] is >=.5 and <=1.5)).All(b=>b)),"unsafe adjustment");
        var trc = Enumerable.Range(0,1024).Select(k=>Math.Pow(k/1023d,2.2)).ToArray();
        var ramps = new VideoCardGamma(curves.Ramp(0),curves.Ramp(1),curves.Ramp(2));
        return IccProfile.ForDisplay(name,primaries,[trc,trc,trc],null,DateTime.UtcNow) with
        {
            Hardware = new HardwareCalibration(ramps,Matrix3.Identity,light.MinNits,light.PeakNits) {FullNits=light.FullNits}
        };
    }

    internal static void Preflight(DisplayMonitor screen)
    {
        Check(DisplayEnumerator.List().Any(m=>m.MonitorDevicePath==screen.MonitorDevicePath && m.DeviceName==screen.DeviceName &&
            DisplayTarget.Of(m)==DisplayTarget.Of(screen) && m.Bounds==screen.Bounds && m.RefreshRateHz==screen.RefreshRateHz &&
            m.AdvancedColor?.AdvancedColorActive==false && (m.Edid??[]).SequenceEqual(screen.Edid??[])),"display or SDR state changed");
        Check(screen.AdvancedColor?.AdvancedColorActive == false && CalibrationInstaller.SupportsHardware(screen),"SDR display with hardware calibration required");
        Check(screen.Edid is {Length: > 0} && screen.MonitorDevicePath is {Length: >0},"missing display identity");
        Check(PerUserProfiles.DeviceKey(screen) is { } key && PerUserProfiles.IsOn(key).HasValue,"cannot back up profile scope");
        Check(MeasurementSession.HardwareProfile(screen)==null,"existing hardware calibration is active");
        Check(new GdiGammaRampDevice(screen.DeviceName).Read().IsIdentity,"existing video LUT is active");
        Check(!AppSafety.Journal.Pending().Any(),"pending state recovery");
    }

    internal IccProfile TestedProfile { get; }

    internal MhcTrial(DisplayMonitor screen, CalibrationCurves curves,string directory,IProgress<string> log,DisplayLuminance light)
    {
        Preflight(screen);
        _log=log;
        _monitor=screen;
        _path=screen.MonitorDevicePath!;
        _key=PerUserProfiles.DeviceKey(screen)!;
        _target=DisplayTarget.Of(screen)!.Value;
        var file=$"SoftCalTrial-{Guid.NewGuid():N}.icc";
        TestedProfile=Profile(curves,Edid.Parse(screen.Edid!).Chromaticities,light,"SoftCal V11 "+Path.GetFileNameWithoutExtension(file));
        var payload=IccWriter.Write(TestedProfile);
        var decoded=IccReader.Read(payload);
        Check(decoded.Vcgt == null && decoded.Hardware is { } hw &&
            Enumerable.Range(0,3).All(c=>hw.Curves[c].SequenceEqual(curves.Ramp(c))),"ICC round trip mismatch");
        _old=new(file,Hash(payload),DisplayProfileAssociation.GetDefault(_target),DisplayProfileAssociation.GetDefault(_target,true),
            PerUserProfiles.IsOn(_key) ?? throw new IOException("Missing scope"));
        Check(!ColorProfileStore.IsInstalled(file) && !AppSafety.Journal.Contains(Kind,_path),"profile collision");
        Directory.CreateDirectory(directory);
        var local=Path.Combine(directory,file);
        using (var output=new FileStream(local,FileMode.CreateNew,FileAccess.Write)) output.Write(payload);
        Guardian.EnsureStarted();
        AppSafety.Journal.Save(Kind,_path,_old);
        try
        {
            ColorProfileStore.Install(local);
            Check(Owned(_old),"store mismatch");
            if (!_old.UserOn) PerUserProfiles.Set(_key,true);
            Check(PerUserProfiles.IsOn(_key)==true && Same(DisplayProfileAssociation.GetDefault(_target),_old.Previous),"profile scope changed baseline");
            log.Report("MHC2_READY · ICC readback exact, no vcgt");
        }
        catch { Dispose(); throw; }
    }

    public void Verify(bool enabled)
    {
        Check(!_done && DisplayEnumerator.List().Any(s=>s.MonitorDevicePath==_path && DisplayTarget.Of(s)==_target &&
            s.AdvancedColor?.AdvancedColorActive==false && s.Bounds==_monitor.Bounds && s.RefreshRateHz==_monitor.RefreshRateHz),"display changed");
        Check(PerUserProfiles.IsOn(_key)==true && Same(DisplayProfileAssociation.GetDefault(_target),enabled?_old.File:_old.Previous)
            && Same(DisplayProfileAssociation.GetDefault(_target,true),_old.SystemDefault),"default association mismatch");
        Check(new GdiGammaRampDevice(_monitor.DeviceName).Read().IsIdentity,"unexpected video LUT");
    }

    private bool _enabled;
    public void Switch(bool on)
    {
        Verify(_enabled);
        if (on == _enabled) return;
        Check(Owned(_old),"trial profile changed");
        if (on) DisplayProfileAssociation.Add(_target,_old.File,true);
        else Detach(_target,_old);
        _enabled=on;
        Verify(on);
        _log.Report(on?"MHC2_ON":"MHC2_OFF");
    }

    private static void Detach(DisplayTarget target,MhcOriginal old)
    {
        if (Same(DisplayProfileAssociation.GetDefault(target),old.File))
        {
            DisplayProfileAssociation.Remove(target,old.File);
            if (old.Previous is {} previous && !Same(DisplayProfileAssociation.GetDefault(target),previous))
                DisplayProfileAssociation.SetDefault(target,previous);
        }
        Check(Same(DisplayProfileAssociation.GetDefault(target),old.Previous),"prior default not restored");
    }

    internal static RestoreResult Restore(DisplayMonitor monitor, MhcOriginal old)
    {
        try
        {
            if (PerUserProfiles.DeviceKey(monitor) is not {} key || DisplayTarget.Of(monitor) is not {} t)
                return RestoreResult.Deferred("Missing display target");
            if (ColorProfileStore.IsInstalled(old.File))
            {
                Check(Owned(old),"cannot verify the test file");
                Detach(t,old);
            }
            if (PerUserProfiles.IsOn(key)!=old.UserOn) PerUserProfiles.Set(key,old.UserOn);
            Check(PerUserProfiles.IsOn(key)==old.UserOn && Same(DisplayProfileAssociation.GetDefault(t),old.Previous)
                && Same(DisplayProfileAssociation.GetDefault(t,true),old.SystemDefault),"restore mismatch");
            if (ColorProfileStore.IsInstalled(old.File))
                Check(Owned(old) && ColorProfileStore.Uninstall(old.File) && !ColorProfileStore.IsInstalled(old.File),"temporary ICC still registered");
            return RestoreResult.Restored("MHC2 default and scope restored");
        }
        catch (Exception e) { return RestoreResult.Failed(e.Message); }
    }

    public void Dispose()
    {
        if (_done) return;
        var current=DisplayEnumerator.List().SingleOrDefault(s=>s.MonitorDevicePath==_path && DisplayTarget.Of(s)==_target)
            ?? throw new MeasurementStoppedException("Reconnect the original display for profile recovery.");
        var result=Restore(current,_old);
        Check(result.Outcome==RestoreOutcome.Restored,"restore failed: "+result);
        AppSafety.Journal.Remove(Kind,_path);
        _done=true;
        _log.Report("MHC2_RESTORED · profile, scope and store verified");
    }
}
