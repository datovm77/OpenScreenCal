using SoftCal.App.Services;
using Xunit;

namespace SoftCal.App.Tests;

public sealed class ContactGuideTests
{
    [Fact]
    public async Task OverlayLeavesTheMeasuredSquareUntouched()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var guide = new ContactGuide();
                guide.Stage(1, 2, 5, "RGB");
                var buffer = new byte[800 * 600 * 4];
                guide.Draw(buffer, 800, 600);
                Assert.Contains(buffer.Take(800 * 70 * 4), b => b != 0);
                Assert.DoesNotContain(buffer.Skip(800 * 120 * 4), b => b != 0);
                finished.SetResult();
            }
            catch (Exception ex) { finished.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
