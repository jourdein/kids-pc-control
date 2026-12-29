namespace KidsPc.Core;

/// <summary>
/// A size-limited log that several processes can write to. Never pass it a PIN, a token or a hash.
/// </summary>
/// <param name="maxBytes">Past this size the log becomes ".old", replacing the one before it.</param>
public sealed class LogFile(string path, long maxBytes = 1_000_000)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _lastResults = [];

    public string FilePath => path;

    /// <summary>For polling: writes only when the result of this call differs from its last one.</summary>
    public void WriteChanged(string call, string result)
    {
        lock (_lastResults)
        {
            if (_lastResults.TryGetValue(call, out var last) && last == result)
                return;
            _lastResults[call] = result;
        }
        Write($"{call}: {result}");
    }

    /// <summary>Best effort: a logging failure must never stop a lock from starting or ending.</summary>
    public void Write(string message)
    {
        if (!_lock.TryEnter(500))
            return;
        try
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{Environment.ProcessId}] {message}{Environment.NewLine}";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

            // AppendAllText shuts out other writers, so on a clash wait and retry.
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    if (new FileInfo(path) is { Exists: true } file && file.Length >= maxBytes)
                        File.Move(path, path + ".old", overwrite: true);
                    File.AppendAllText(path, line);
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
            _lock.Exit();
        }
    }
}
