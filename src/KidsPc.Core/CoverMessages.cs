using System.Text.Json;

namespace KidsPc.Core;

/// <summary>What the lock screen shows.</summary>
/// <param name="BackAt">The second line: when the lock ends, or what to do about it.</param>
/// <param name="PinPausedUntil">In the settings' time zone.</param>
public record CoverView(string Title, string? BackAt, DateTimeOffset? PinPausedUntil, bool CanEnterPin = true);

/// <summary>A PIN typed at the PC.</summary>
/// <param name="Minutes">15, 30 or 60; null lasts until the next break.</param>
public record PinAttempt(string Pin, int? Minutes)
{
    /// <summary>Leaves out the PIN, so that it cannot end up in a log.</summary>
    public override string ToString() => nameof(PinAttempt);
}

public enum PinOutcome { Unlocked, Wrong, Paused, TryAgain }

/// <param name="PausedUntil">In the settings' time zone, if the outcome is Paused.</param>
public record PinReply(PinOutcome Outcome, DateTimeOffset? PausedUntil);

/// <summary>From the service to the lock screen: a view every second, and a reply to each attempt.</summary>
public record ServiceMessage(CoverView? View, PinReply? Reply);

/// <summary>The messages on the pipe between the service and the lock screen, one JSON object per line.</summary>
public static class CoverMessages
{
    public const string PipeName = "KidsPc.Cover";

    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The message as one line, with its line end.</summary>
    public static byte[] Line<T>(T message) => [.. JsonSerializer.SerializeToUtf8Bytes(message, Json), (byte)'\n'];

    /// <exception cref="InvalidDataException">It is something else. The text is left out, as it may hold a PIN.</exception>
    public static T Read<T>(ReadOnlySpan<byte> line) where T : class
    {
        T? message = null;
        try
        {
            message = JsonSerializer.Deserialize<T>(line, Json);
        }
        catch (JsonException)
        {
        }
        return message ?? throw new InvalidDataException($"That is not a {typeof(T).Name}.");
    }

    /// <summary>
    /// The event that stops one lock screen. Its process id and start time cannot be known beforehand, so
    /// nobody else can create an event of this name first.
    /// </summary>
    public static string StopEventName(int processId, DateTime processStart) =>
        $@"Global\KidsPc.Cover.Stop.{processId}.{processStart.ToFileTimeUtc()}";
}

/// <summary>Splits a stream into lines, refusing one that is too long to be a message.</summary>
public sealed class LineReader(Stream stream)
{
    public const int LongestLine = 4096;

    private readonly byte[] _buffer = new byte[LongestLine + 1];
    private int _count;

    /// <summary>Returns the next line without its end, or null once the stream has ended.</summary>
    /// <exception cref="InvalidDataException">The line is too long.</exception>
    public async Task<byte[]?> ReadAsync(CancellationToken stop)
    {
        while (true)
        {
            var end = Array.IndexOf(_buffer, (byte)'\n', 0, _count);
            if (end >= 0)
            {
                var line = _buffer[..end];
                _count -= end + 1;
                Buffer.BlockCopy(_buffer, end + 1, _buffer, 0, _count);
                return line;
            }
            if (_count == _buffer.Length)
                throw new InvalidDataException("The line is too long.");

            var read = await stream.ReadAsync(_buffer.AsMemory(_count), stop).ConfigureAwait(false);
            if (read == 0)
                return null;
            _count += read;
        }
    }
}
