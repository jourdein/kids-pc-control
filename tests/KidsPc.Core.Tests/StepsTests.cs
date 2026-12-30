using System.Collections.Concurrent;

namespace KidsPc.Core.Tests;

public class StepsTests
{
    [Fact]
    public async Task ALoopOutlivesFailuresAndStopsWhenAsked()
    {
        var written = new ConcurrentQueue<string>();
        using var stop = new CancellationTokenSource();
        var ticks = 0;
        using var enough = new SemaphoreSlim(0);

        var loop = Steps.Repeat("Work", TimeSpan.FromMilliseconds(1), () =>
        {
            if (++ticks == 20) enough.Release();
            if (ticks < 10) throw new OperationCanceledException("Even this one.");
        }, written.Enqueue, stop.Token);

        Assert.True(await enough.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(loop.IsCompleted);
        await stop.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(2, written.Count); // Failed once, then works again.
        Assert.StartsWith("Work failed", written.First());
    }

    [Fact]
    public async Task ASlowLoopDoesNotHoldUpTheCaller()
    {
        using var stop = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();

        var loop = Steps.Repeat("Slow", TimeSpan.FromMilliseconds(1), release.Wait, _ => { }, stop.Token);

        Assert.False(loop.IsCompleted);
        await stop.CancelAsync();
        release.Set();
        await loop.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
