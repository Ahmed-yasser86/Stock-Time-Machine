using System.Threading.Channels;

namespace StockTimeMachine;

// Serializes progress callbacks without blocking the reporting thread.
// IProgress<T>.Report is synchronous by contract, so a slow sink (a database
// write or an SSE flush) previously had to be awaited inside it. Here Report
// only enqueues; a single reader awaits each write in order. FlushAsync stops
// accepting reports and waits until every queued write has completed.
public sealed class OrderedProgress<T> : IProgress<T>, IAsyncDisposable
{
    private readonly Channel<T> _queue;
    private readonly Task _writer;

    public OrderedProgress(Func<T, Task> write, Action<Exception>? onError = null)
    {
        _queue = Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true });
        _writer = ConsumeAsync(write, onError);
    }

    public void Report(T value) => _queue.Writer.TryWrite(value);

    private async Task ConsumeAsync(Func<T, Task> write, Action<Exception>? onError)
    {
        await foreach (var item in _queue.Reader.ReadAllAsync())
        {
            try
            {
                await write(item);
            }
            catch (Exception ex) when (onError is not null)
            {
                onError(ex);
            }
        }
    }

    // No further reports are accepted; awaits the queued writes. A sink
    // failure surfaces here unless an error handler was supplied.
    public async Task FlushAsync()
    {
        _queue.Writer.TryComplete();
        await _writer;
    }

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        try
        {
            await _writer;
        }
        catch (Exception)
        {
            // Disposal never masks the caller's own outcome with a sink error.
        }
    }
}
