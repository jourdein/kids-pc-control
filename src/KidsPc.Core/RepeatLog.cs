namespace KidsPc.Core;

/// <summary>
/// For what may happen again every second: writes a message the first time and then at most every 10 minutes,
/// with how often it came in between. Safe from any thread.
/// </summary>
public sealed class RepeatLog(TimeProvider clock, LogFile log)
{
    private const int MostMessages = 1000;
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, (long WrittenAt, int Skipped)> _messages = [];

    public void Write(string message)
    {
        int skipped;
        lock (_messages)
        {
            if (_messages.TryGetValue(message, out var last) && clock.GetElapsedTime(last.WrittenAt) < Interval)
            {
                _messages[message] = last with { Skipped = last.Skipped + 1 };
                return;
            }
            skipped = last.Skipped;
            if (_messages.Count >= MostMessages)
                _messages.Clear();
            _messages[message] = (clock.GetTimestamp(), 0);
        }
        log.Write(skipped == 0 ? message : $"{message} ({skipped} more times since this was last logged)");
    }
}
