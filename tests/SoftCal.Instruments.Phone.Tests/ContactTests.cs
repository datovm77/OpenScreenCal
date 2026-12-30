using SoftCal.Remote;
using Xunit;

namespace SoftCal.Instruments.Phone.Tests;

// Synthetic capability tables and loopback only, never hardware evidence.
public sealed class ContactTests
{
    private static CameraProfile Front => new("1", true, false, false, false, false, true, true, true, false, 0,
        "YUV", "", "", "", "", "", "");

    [Fact]
    public void FixedFocusAndLockedAeNeedNoRaw()
    {
        var front = Front;
        var rear = front with { Id = "0", Front = false, RawSensor = true, BayerUsable = true, Manual = true };
        Assert.Equal(front, CameraProfile.Ranked([rear, front]).First());
        Assert.True(front.FixedExposure);
        Assert.Equal(rear, CameraProfile.Ranked([front with { ReadSettings = false }, rear]).First());
        Assert.False((front with { AwbLock = false }).Usable);
        Assert.False((front with { AeLock = false }).Usable);
        Assert.False((front with { Front = false }).Usable);
        Assert.True((front with { Manual = true, AeLock = false }).Usable);
    }

    [Fact]
    public void QrAcceptsOnlyLocalEndpointsAndExactCodes()
    {
        var pair = PhoneAddress.FromQr("softcal://192.168.43.1:47630/012345");
        Assert.Equal("012345", pair?.Code);
        Assert.Equal("/softcal", pair?.Endpoint.AbsolutePath);
        Assert.Null(PhoneAddress.FromQr("softcal://8.8.8.8:47630/123456"));
        Assert.Null(PhoneAddress.FromQr("https://192.168.1.3:123/123456"));
        Assert.Null(PhoneAddress.FromQr("softcal://192.168.1.3:123/12345"));
    }

    [Fact]
    public void FramesHaveStreamSequenceTimeAndFiniteStatistics()
    {
        var f = new FrameMessage(10, 1, 2, .01, default, default, default, 50, null, 11);
        Assert.True(f.ValidFor(11, 9, .9));
        Assert.False(f.ValidFor(11, 10, .9));
        Assert.False(f.ValidFor(11, 9, 1));
        Assert.False(f.ValidFor(12, 9, .9));
        Assert.False((f with { Bands = [double.NaN] }).ValidFor(11, 9, .9));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyCombinedModeMaySwitchInTheSameConnection(bool combined)
    {
        var token = TestContext.Current.CancellationToken;
        await using var phone = TestPhone.Start();
        phone.Camera.WithLens(Front with { SupportsSurvey = combined });
        await using var client = await phone.ConnectAsync(token);
        if (combined)
        {
            await client.SelectLensAsync(false, token);
            Assert.False(client.Capabilities.Camera!.Front);
            await client.SelectLensAsync(true, token);
        }
        else await Assert.ThrowsAsync<PhoneLinkException>(() => client.SelectLensAsync(false, token));
        Assert.True(client.Capabilities.Camera!.Front);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task SessionCanReconnectAfterDisconnect()
    {
        var token = TestContext.Current.CancellationToken;
        await using var phone = TestPhone.Start();
        var first = await phone.ConnectAsync(token);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.Server.StatusChanged += (_, s) => { if (s.State == PhoneServerState.Waiting) ready.TrySetResult(); };
        await first.DisposeAsync();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        await using var second = await phone.ConnectAsync(token);
        Assert.True(second.IsConnected);
    }
}
