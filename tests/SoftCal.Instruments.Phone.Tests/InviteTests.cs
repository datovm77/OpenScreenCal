using SoftCal.Remote;
using Xunit;

namespace SoftCal.Instruments.Phone.Tests;

public sealed class InviteTests
{
    [Fact]
    public async Task ScannedSessionPairsAndCannotBeReused()
    {
        var invite = DesktopInvite.Create();
        await using var mock = TestPhone.Start();
        using var server = new PhoneServer(mock.Camera, new PhoneDescription("Test", "Rear", "SoftCal Camera"), invite, 0);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool active = false;
        server.StatusChanged += (_, state) =>
        {
            if (state.State == PhoneServerState.Connected) active = true;
            else if (active) ended.TrySetResult();
        };
        using var ttl = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serving = server.RunAsync(ttl.Token);
        var address = PhoneAddress.ToUri("127.0.0.1", server.Port);
        Task<PhoneClient> Pair() => PhoneClient.ConnectAsync(address, invite.Secret, "PC", mock.PcClock, ttl.Token);
        try
        {
            await using (var client = await Pair()) Assert.True(client.IsConnected);
            await ended.Task.WaitAsync(ttl.Token);
            await Assert.ThrowsAsync<PhoneLinkException>(Pair);
        }
        finally
        {
            await ttl.CancelAsync();
            await serving;
        }
    }
}
