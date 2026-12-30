using System.Security.Cryptography;
using System.Globalization;

namespace SoftCal.Remote;

/// <summary>A short-lived desktop QR. Only the independent discovery identifier is advertised.</summary>
public sealed class DesktopInvite
{
    private const string Prefix = "softcal-pc:v1:";
    private DesktopInvite(string id, string secret, long expiry) => (Id, Secret, Expires) = (id, secret, expiry);
    private string Id { get; }
    public string Secret { get; }
    public long Expires { get; }
    public string Service => "SoftCal-" + Id;
    public string Payload => Prefix + Id + ":" + Expires.ToString(CultureInfo.InvariantCulture) + ":" + Secret;
    public static DesktopInvite Create() => new(Convert.ToHexString(RandomNumberGenerator.GetBytes(10)),
        string.Concat(Enumerable.Range(0, 8).Select(_ => Pairing.NewCode())), DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 180);
    public bool Valid => Expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static DesktopInvite? Parse(string? value)
    {
        if (value is not { Length: < 110 } || !value.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var fields = value[Prefix.Length..].Split(':');
        if (fields is not [var id, var ts, var key] || id.Length != 20 || !id.All(char.IsAsciiHexDigitUpper)
            || key.Length != 48 || !key.All(char.IsAsciiDigit) || ts.Length != 10 ||
            !long.TryParse(ts, NumberStyles.None, CultureInfo.InvariantCulture, out var expiry)) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return expiry > now && expiry <= now + 240 ? new DesktopInvite(id, key, expiry) : null;
    }
}
