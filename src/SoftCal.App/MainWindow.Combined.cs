using SoftCal.Windows.Displays;

namespace SoftCal.App;

public partial class MainWindow
{
    private static bool SameMonitor(DisplayMonitor? monitor) => monitor is not null && DisplayEnumerator.List().Any(m =>
        m.DeviceName == monitor.DeviceName && m.MonitorDevicePath == monitor.MonitorDevicePath &&
        m.Bounds == monitor.Bounds && m.RefreshRateHz == monitor.RefreshRateHz &&
        (m.Edid ?? []).SequenceEqual(monitor.Edid ?? []));
}
