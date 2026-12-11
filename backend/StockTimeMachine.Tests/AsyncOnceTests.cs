using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-007: lazy initialization must be safe under concurrent callers.
public class AsyncOnceTests
{
    [Fact]
    public async Task RunAsync_ConcurrentCallers_RunActionExactlyOnce()
    {
        var once = new AsyncOnce();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;

        Task Caller() => once.RunAsync(async _ =>
        {
            Interlocked.Increment(ref runs);
            started.TrySetResult();
            await release.Task;
        });

        var first = Caller();
        await started.Task;
        var others = Enumerable.Range(0, 20).Select(_ => Caller()).ToArray();
        release.SetResult();
        await Task.WhenAll(others.Append(first));

        Assert.Equal(1, runs);
        Assert.True(once.IsComplete);
    }

    [Fact]
    public async Task RunAsync_AfterFailure_IsNotCached_NextCallerRetries()
    {
        var once = new AsyncOnce();
        var attempts = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => once.RunAsync(_ =>
        {
            attempts++;
            throw new InvalidOperationException("boom");
        }));
        await once.RunAsync(_ =>
        {
            attempts++;
            return Task.CompletedTask;
        });

        Assert.Equal(2, attempts);
        Assert.True(once.IsComplete);
    }

    [Fact]
    public async Task RunAsync_AfterCompletion_SkipsAction()
    {
        var once = new AsyncOnce();
        var runs = 0;

        await once.RunAsync(_ => { runs++; return Task.CompletedTask; });
        await once.RunAsync(_ => { runs++; return Task.CompletedTask; });

        Assert.Equal(1, runs);
    }
}
