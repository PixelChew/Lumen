using System.Collections.Concurrent;

namespace Lumen.Meross.Tests;

public class LatestValueSenderTests
{
    [Fact]
    public async Task KeepsOnlyTheNewestValueWhileSending()
    {
        var sent = new ConcurrentQueue<int>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var sender = new LatestValueSender<int>(async (value, ct) =>
        {
            sent.Enqueue(value);
            started.TrySetResult();
            await finish.Task.WaitAsync(ct);
        });

        sender.Post(10);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        sender.Post(20);
        sender.Post(30);
        sender.Post(40);
        finish.SetResult();
        await sender.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { 10, 40 }, sent);
    }

    [Fact]
    public async Task KeepsGoingAfterAFailure()
    {
        var sent = new ConcurrentQueue<int>();
        var failures = 0;
        await using var sender = new LatestValueSender<int>((value, _) =>
        {
            if (value == 1) throw new InvalidOperationException();
            sent.Enqueue(value);
            return Task.CompletedTask;
        });
        sender.Failed += (_, _) => Interlocked.Increment(ref failures);

        sender.Post(1);
        await sender.WhenIdleAsync();
        sender.Post(2);
        await sender.WhenIdleAsync();

        Assert.Equal(1, failures);
        Assert.Equal(new[] { 2 }, sent);
    }
}
