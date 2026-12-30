using SoftCal.Remote;
using Xunit;

namespace SoftCal.App.Tests;

public class DesktopQrTests
{
    [Fact]
    public void DesktopCanBeReadByTheRearScanner()
    {
        var invite = DesktopInvite.Create();
        var qr = new ZXing.QrCode.QRCodeWriter().encode(invite.Payload, ZXing.BarcodeFormat.QR_CODE, 384, 384);
        byte[] pixels = new byte[232 * 232];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = qr[(i % 232) * 384 / 232, (i / 232) * 384 / 232] ? (byte)0 : (byte)255;
        var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = true };
        reader.Options.PossibleFormats = [ZXing.BarcodeFormat.QR_CODE];
        var result = reader.Decode(pixels,232,232,ZXing.RGBLuminanceSource.BitmapFormat.Gray8);
        var decoded = DesktopInvite.Parse(result?.Text);
        Assert.NotNull(decoded);
        Assert.Equal(invite.Secret, decoded.Secret);
        Assert.Equal(invite.Service, decoded.Service);
        Assert.DoesNotContain(invite.Secret, decoded.Service);
        Assert.Null(DesktopInvite.Parse(invite.Payload + "1"));
        Assert.Null(DesktopInvite.Parse(invite.Payload.Replace(invite.Expires.ToString(System.Globalization.CultureInfo.InvariantCulture), "1000000000", StringComparison.Ordinal)));
        Assert.Null(DesktopInvite.Parse("https://example.org"));
        Assert.Null(DesktopInvite.Parse("softcal://192.168.1.1:47630/012345"));
    }
}
