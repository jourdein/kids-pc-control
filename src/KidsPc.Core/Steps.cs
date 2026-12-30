namespace KidsPc.Core;

/// <summary>Runs steps that repeat, logging a failure once however often it repeats. Use it from one thread.</summary>
/// <param name="write">Must not throw.</param>
public sealed class Steps(Action<string> write)
{
    private readonly Dictionary<string, string> _failures = [];

    /// <summary>Runs one step. Its failure is logged, and does not stop the caller.</summary>
    public void Run(string name, Action action)
    {
        try
        {
            action();
            if (_failures.Remove(name))
                write($"{name}: works again.");
        }
        catch (Exception e)
        {
            var failure = e.ToString();
            if (_failures.TryGetValue(name, out var last) && last == failure)
                return;
            _failures[name] = failure;
            write($"{name} failed: {failure}");
        }
    }

    /// <summary>
    /// Repeats one step on a thread of its own until stopped, so that however long it takes, it holds up
    /// nothing else. The task ends without an exception, once a step that is running has finished.
    /// </summary>
    /// <param name="interval">The time between the end of one step and the start of the next.</param>
    public static Task Repeat(string name, TimeSpan interval, Action action, Action<string> write, CancellationToken stop) =>
        Task.Factory.StartNew(() =>
        {
            var steps = new Steps(write);
            do steps.Run(name, action);
            while (!stop.WaitHandle.WaitOne(interval));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
