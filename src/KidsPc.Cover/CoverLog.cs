using System.IO;

namespace KidsPc.Cover;

/// <summary>Diagnostics next to the exe. Never pass anything the user typed.</summary>
internal static class CoverLog
{
    public static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "KidsPc.Cover.log");
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string> LastByCall = [];

    /// <summary>For polling: writes only when the result of this call differs from its last one.</summary>
    public static void WriteChanged(string call, string result)
    {
        lock (LastByCall)
        {
            if (LastByCall.TryGetValue(call, out string? last) && last == result) return;
            LastByCall[call] = result;
        }
        Write($"{call}: {result}");
    }

    /// <summary>Best effort: a logging failure must never stop the lock from ending.</summary>
    public static void Write(string message)
    {
        if (!Monitor.TryEnter(Gate, 500)) return;
        try
        {
            string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{Environment.ProcessId}] {message}{Environment.NewLine}";
            // Two processes write here. AppendAllText shuts out other writers, so on a clash wait and retry.
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    File.AppendAllText(FilePath, line);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(20);
                }
            }
        }
        catch (Exception)
        {
            // Nowhere left to report it.
        }
        finally
        {
            Monitor.Exit(Gate);
        }
    }
}
