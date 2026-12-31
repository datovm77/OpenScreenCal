using SoftCal.Windows.Patches;
using Xunit;

namespace SoftCal.Windows.Tests;

public sealed class PatchShutdownTests
{
    private static TaskCompletionSource Pending() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task Render_failure_releases_pending_statistics_and_queued_work_and_rejects_future_posts()
    {
        var dispatch = new PatchDispatch();
        var stats = Pending();
        var queued = Pending();
        var notifications = 0;
        bool Notify() { notifications++; return true; }
        var paints = 0;
        dispatch.Send(() => paints++, Notify, stats.Task, e => stats.TrySetException(e));
        dispatch.Drain();
        dispatch.Send(() => paints++, Notify, queued.Task, e => queued.TrySetException(e));
        var error = new InvalidOperationException("GetBuffer");
        dispatch.Stop(error);
        dispatch.Drain();
        Assert.True(stats.Task.IsFaulted);
        Assert.True(queued.Task.IsFaulted);
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => stats.Task));
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => queued.Task));
        Assert.Throws<InvalidOperationException>(() => dispatch.Send(() => paints++, Notify));
        Assert.Equal(2, notifications);
        Assert.Equal(1, paints);
        Assert.True(dispatch.Empty);
    }

    [Fact]
    public async Task Failed_notification_never_runs_an_orphaned_paint()
    {
        var dispatch = new PatchDispatch();
        var painted = Pending();
        var invoked = false;
        dispatch.Send(() => invoked = true, () => false, painted.Task, e => painted.TrySetException(e));
        dispatch.Drain();
        Assert.False(invoked);
        Assert.True(dispatch.Closed);
        Assert.True(painted.Task.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => painted.Task);
        Assert.NotNull(dispatch.Failure);
    }

    [Fact]
    public async Task Callback_failure_cannot_escape_and_faults_current_readback()
    {
        var dispatch = new PatchDispatch();
        var read = Pending();
        dispatch.Send(() => throw new IOException("copy"), () => true, read.Task, e => read.TrySetException(e));
        dispatch.Drain();
        Assert.True(dispatch.Closed);
        Assert.True(read.Task.IsFaulted);
        await Assert.ThrowsAsync<IOException>(() => read.Task);
    }

    [Fact]
    public async Task Normal_shutdown_refuses_new_posts_and_retains_later_cleanup_failure()
    {
        var dispatch = new PatchDispatch();
        var next = Pending();
        dispatch.Stop();
        dispatch.Send(() => { }, () => true, next.Task, e => next.TrySetException(e));
        Assert.True(next.Task.IsFaulted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => next.Task);
        Assert.Null(dispatch.Failure);
        var timeout = new TimeoutException();
        dispatch.Stop(timeout);
        dispatch.Stop();
        Assert.Same(timeout, dispatch.Failure);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Strict_exit_needs_positive_confirmation_and_does_not_join_itself(int seconds)
    {
        var calls = 0;
        bool Join(TimeSpan deadline)
        {
            calls++;
            Assert.Equal(TimeSpan.FromSeconds(seconds), deadline);
            return false;
        }

        Assert.Throws<InvalidOperationException>(() => PatchWorkers.ConfirmExit(false, Join, seconds, "test"));
        Assert.Throws<InvalidOperationException>(() => PatchWorkers.ConfirmExit(true, Join, seconds, "test"));
        Assert.Equal(1, calls);
        PatchWorkers.ConfirmExit(false, _ => true, seconds, "test");
    }

    [Fact]
    public void Each_remaining_release_runs_after_an_earlier_failure()
    {
        var failures = new List<Exception>();
        var steps = new List<int>();
        PatchWorkers.Release(failures.Add,
            () => throw new IOException("popup"),
            () => steps.Add(1),
            () => PatchWorkers.ConfirmExit(false, _ => false, 2, "watch"),
            () => steps.Add(2));
        Assert.Equal(new[] { 1, 2 }, steps);
        Assert.Collection(failures, e => Assert.IsType<IOException>(e), e => Assert.IsType<InvalidOperationException>(e));
    }
}
