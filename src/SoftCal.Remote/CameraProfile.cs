namespace SoftCal.Remote;

/// <summary>Camera2 metadata. Colour transforms describe the device, never a display calibration.</summary>
public sealed record CameraProfile(
    string Id, bool Front, bool RawSensor, bool BayerUsable, bool Manual, bool ManualPost,
    bool ReadSettings, bool AeLock, bool AwbLock, bool Preset, float? FocusDiopters,
    string Streams, string NoiseModes, string ToneModes, string EdgeModes, string ColorTransforms,
    string Levels, string Sensor, bool SupportsSurvey = false)
{
    public bool FixedExposure => !Manual && AeLock && ReadSettings;
    public bool Usable => (Manual || (Front && FixedExposure)) && (Preset || AwbLock || BayerUsable);
    public string Mode => !Usable ? "—" : (BayerUsable ? "RAW" : "YUV 420") + (Manual ? " · M" : " · AE-L");

    public static CameraProfile[] UserModes(IEnumerable<CameraProfile> cameras) =>
        [.. Ranked(cameras).GroupBy(c => c.Front).Select(group => group.First()).OrderByDescending(c => c.Front)];

    public static IEnumerable<CameraProfile> Ranked(IEnumerable<CameraProfile> cameras) =>
        cameras.OrderByDescending(c => c.Usable).ThenByDescending(c => c.Front)
            .ThenByDescending(c => c.BayerUsable).ThenByDescending(c => c.Manual);
}
