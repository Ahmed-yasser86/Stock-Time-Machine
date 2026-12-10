using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// Report must never block the pipeline on a slow sink; the single reader
// delivers in order and FlushAsync waits for all of it.
public class OrderedProgressTests
{
    [Fact]
    public async Task Report_SlowSink_DoesNotBlockTheReporter()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new List<int>();
        await using var progress = new OrderedProgress<int>(async item =>
        {
            if (item == 1)
            {
                firstStarted.TrySetResult();
                await release.Task;
            }
            written.Add(item);
        });

        progress.Report(1);
        await firstStarted.Task;
        var second = Task.Run(() => progress.Report(2));

        // The sink is still blocked on item 1, yet the reporter returns.
        Assert.Same(second, await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(5))));
        release.TrySetResult();
        await progress.FlushAsync();

        Assert.Equal(new[] { 1, 2 }, written);
    }

    [Fact]
    public async Task FlushAsync_WaitsForEveryQueuedWriteInOrder()
    {
        var written = new List<int>();
        await using var progress = new OrderedProgress<int>(async item =>
        {
            await Task.Yield();
            written.Add(item);
        });

        progress.Report(1);
        progress.Report(2);
        progress.Report(3);
        await progress.FlushAsync();

        Assert.Equal(new[] { 1, 2, 3 }, written);
    }

    [Fact]
    public async Task SinkFailure_ReachesTheErrorHandler_AndLaterWritesContinue()
    {
        var errors = new List<Exception>();
        var written = new List<int>();
        await using var progress = new OrderedProgress<int>(
            async item =>
            {
                await Task.Yield();
                if (item == 2)
                    throw new InvalidOperationException("sink down");
                written.Add(item);
            },
            errors.Add);

        progress.Report(1);
        progress.Report(2);
        progress.Report(3);
        await progress.FlushAsync();

        Assert.Equal(new[] { 1, 3 }, written);
        Assert.Single(errors);
    }
}
