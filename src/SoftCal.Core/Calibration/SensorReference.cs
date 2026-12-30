using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoftCal.Core.Color;

namespace SoftCal.Core.Calibration;

/// <summary>Offline references only. RGB must be black-corrected linear RAW, exposure/gain normalized to the
/// same reference as the supplied matrix. XYZ uses a common relative scale. No default sensor matrices.</summary>
public sealed record ReferencePatch(Vec3 Raw, Xyz Reference, Xyz? Target = null, Vec3? CorrectedRaw = null);

public sealed record SensorReference(
    string Brand, string Model, string CameraId, string Facing, string Sensor, string Format,
    double[] Black, double White, Matrix3 Response, string Spectrum, string Method, string Source,
    DateOnly Date, string Algorithm, double Error, double Confidence,
    string Display, string Space, Vec3 Red, Vec3 Green, Vec3 Blue, Vec3 DisplayWhite,
    ReferencePatch[] Validation)
{
    public static JsonSerializerOptions Json { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static SensorReference Parse(string json)
    {
        var data = JsonSerializer.Deserialize<SensorReference>(json, Json) ?? throw new InvalidDataException("Empty calibration.");
        data.Validate();
        return data;
    }

    public Xyz Estimate(Vec3 signal)
    {
        var xyz = Xyz.FromVec3(Response * signal);
        if (!(xyz.Y > 0 && xyz.X >= 0 && xyz.Z >= 0 && double.IsFinite(xyz.X + xyz.Y + xyz.Z)))
            throw new InvalidDataException("Invalid XYZ. Check sensor model and exposure normalization.");
        return xyz;
    }

    private void Validate()
    {
        string[] required = [Brand, Model, CameraId, Sensor, Spectrum, Method, Source, Algorithm, Display];
        if (required.Any(string.IsNullOrWhiteSpace) || Format != "RAW_SENSOR" || Facing is not ("front" or "back")
            || Space is not ("sRGB" or "Display P3") || Date == default || Date > DateOnly.FromDateTime(DateTime.Now)
            || !(Confidence is > 0 and <= 1) || !(Error >= 0) || Black is not { Length: 4 } || Black.Any(b => !(b >= 0 && b < White))
            || Validation is not { Length: >= 6 } || Validation.Any(p => p is null) || Validation.Select(p => p.Raw).Distinct().Count() < 6)
            throw new InvalidDataException("Incomplete RAW calibration or independent validation set.");
        _ = Response.Inverse();
        foreach (var p in Validation)
        {
            if (p.Reference.Y <= 0 || p.Reference.X < 0 || p.Reference.Z < 0)
                throw new InvalidDataException("Invalid reference XYZ.");
            _ = Estimate(p.Raw);
        }
        _ = ToDisplay();
    }

    private Matrix3 Primaries() => Matrix3.FromColumns(Estimate(Red).ToVec3(), Estimate(Green).ToVec3(), Estimate(Blue).ToVec3());

    private Matrix3 ToDisplay()
    {
        var matrix = Primaries();
        var white = Estimate(DisplayWhite).ToVec3();
        var residual = (matrix * Vec3.One - white).Map(Math.Abs).Max / white.Y;
        if (!(residual <= .05)) throw new InvalidDataException("Primary sum disagrees with measured white.");
        var target = Space == "sRGB" ? RgbPrimaries.Srgb : RgbPrimaries.DisplayP3;
        var transform = matrix.Inverse() * target.RgbToXyz() * white.Y;
        var gains = transform * Vec3.One;
        if (!(gains.Min > 0 && double.IsFinite(gains.Max))) throw new InvalidDataException("D65 outside measured gamut.");
        return transform * (1 / Math.Max(1, gains.Max));
    }

    public double ValidationError()
    {
        var white = Illuminants.D65.ToXyz(Estimate(DisplayWhite).Y);
        return Validation.Average(p => DeltaE.Ciede2000(Lab.FromXyz(Estimate(p.Raw), white), Lab.FromXyz(p.Reference, white)));
    }

    public (double Before, double After)? Verification()
    {
        if (Validation.Any(p => p.Target is null || p.CorrectedRaw is null)) return null;
        var white = Illuminants.D65.ToXyz(Estimate(DisplayWhite).Y);
        double ErrorOf(ReferencePatch p, Vec3 channel) =>
            DeltaE.Ciede2000(Lab.FromXyz(Estimate(channel), white), Lab.FromXyz(p.Target!.Value, white));
        return (Validation.Average(p => ErrorOf(p, p.Raw)), Validation.Average(p => ErrorOf(p, p.CorrectedRaw!.Value)));
    }

    public double AreaRatio()
    {
        var measured = new RgbPrimaries(Estimate(Red).ToChromaticity(), Estimate(Green).ToChromaticity(),
            Estimate(Blue).ToChromaticity(), Estimate(DisplayWhite).ToChromaticity());
        return measured.AreaUvPrime() / (Space == "sRGB" ? RgbPrimaries.Srgb : RgbPrimaries.DisplayP3).AreaUvPrime();
    }

    /// <summary>Linear-light .cube, red fastest. Use in a linear pipeline, never as a second Windows gamma ramp.</summary>
    public string Cube()
    {
        Validate();
        if (Confidence < .9 || Error > 2 || !(ValidationError() <= 2))
            throw new InvalidDataException("Reference validation insufficient for experimental LUT.");
        if (Verification() is { } check && !(check.After < check.Before))
            throw new InvalidDataException("Corrected validation samples did not improve.");
        var matrix = ToDisplay();
        var text = new StringBuilder("# Experimental linear RGB · D65 · " + Space + "\nLUT_3D_SIZE 17\n");
        for (var b = 0; b <= 16; b++)
        for (var g = 0; g <= 16; g++)
        for (var r = 0; r <= 16; r++)
        {
            var v = (matrix * (new Vec3(r, g, b) / 16)).Map(x => Math.Clamp(x, 0, 1));
            text.AppendLine(FormattableString.Invariant($"{v.X:F7} {v.Y:F7} {v.Z:F7}"));
        }
        return text.ToString();
    }
}
