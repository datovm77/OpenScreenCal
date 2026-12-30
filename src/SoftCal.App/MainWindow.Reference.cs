using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using SoftCal.App.Services;
using SoftCal.Core.Calibration;

namespace SoftCal.App;

public partial class MainWindow
{
    private SensorReference? _reference;

    private void ImportReference_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "Sensor reference|*.json" };
        var folder = Path.Combine(AppPaths.Root, "sensors");
        try
        {
            Directory.CreateDirectory(folder);
            picker.InitialDirectory = folder;
            if (picker.ShowDialog(this) != true) return;
            _reference = null;
            if (new FileInfo(picker.FileName).Length > 4_194_304) throw new InvalidDataException("File too large.");
            var profile = SensorReference.Parse(File.ReadAllText(picker.FileName));
            var json = JsonSerializer.Serialize(profile, SensorReference.Json);
            var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
            File.WriteAllText(Path.Combine(folder, id + ".json"), json);
            _reference = profile;
            Log(Local("Offline reference only · ", "仅用于离线参考数据 · ") +
                $"{profile.Brand} {profile.Model} / {profile.CameraId} · {profile.Display} · {profile.Spectrum} · {profile.Source}");
        }
        catch (Exception ex) { Log(ex.Message); }
    }

    private void ExportReference_Click(object sender, RoutedEventArgs e) => ExportReferenceFile(false);
    private void AnalyzeReference_Click(object sender, RoutedEventArgs e) => ExportReferenceFile(true);

    private void ExportReferenceFile(bool cube)
    {
        if (_reference is not { } profile)
        {
            Log(Local("Import reference measurements first.", "请先导入真实的参考测量文件。"));
            return;
        }
        try
        {
            if (cube)
            {
                var xyz = profile.Estimate(profile.DisplayWhite);
                var xy = xyz.ToChromaticity();
                Log(Local("Offline estimates", "离线估算") + $" · xyY {xy.X:F4} {xy.Y:F4} {xyz.Y:F4} · " +
                    Local("validation mean ΔE00", "标定验证平均 ΔE00") + $" {profile.ValidationError():F2} · " +
                    Local("u′v′ area ratio", "u′v′ 面积比") + $" / {profile.Space} {profile.AreaRatio():P1}");
                if (profile.Verification() is { } result) Log($"ΔE00  {result.Before:F2} → {result.After:F2}");
            }
            var data = cube ? profile.Cube() : JsonSerializer.Serialize(profile, SensorReference.Json);
            var dialog = new SaveFileDialog { Filter = cube ? "Experimental linear RGB|*.cube" : "Sensor reference|*.json" };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, data);
        }
        catch (Exception ex) { Log(ex.Message); }
    }
}
