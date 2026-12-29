using System.Text;

namespace KidsPc.Core.Tests;

public class CoverMessagesTests
{
    private static readonly DateTimeOffset Pause = new(2026, 12, 28, 15, 5, 0, TimeSpan.FromHours(8));

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private static LineReader Lines(string text) => new(Bytes(text));

    [Fact]
    public async Task MessagesSurviveTheTrip()
    {
        var view = new ServiceMessage(new CoverView("Break\ntime", "Back at 3:00pm", Pause), null);
        var reply = new ServiceMessage(null, new PinReply(PinOutcome.Paused, Pause));
        var attempt = new PinAttempt("123456", 15);
        using var pipe = new MemoryStream();
        pipe.Write(CoverMessages.Line(view));
        pipe.Write(CoverMessages.Line(reply));
        pipe.Write(CoverMessages.Line(attempt));
        pipe.Position = 0;
        var lines = new LineReader(pipe);

        Assert.Equal(view, CoverMessages.Read<ServiceMessage>((await lines.ReadAsync(default))!));
        Assert.Equal(reply, CoverMessages.Read<ServiceMessage>((await lines.ReadAsync(default))!));
        Assert.Equal(attempt, CoverMessages.Read<PinAttempt>((await lines.ReadAsync(default))!));
        Assert.Null(await lines.ReadAsync(default));
    }

    [Fact]
    public void PauseKeepsItsTimeZone()
    {
        var line = CoverMessages.Line(new PinReply(PinOutcome.Paused, Pause));

        Assert.Equal(TimeSpan.FromHours(8), CoverMessages.Read<PinReply>(line).PausedUntil!.Value.Offset);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"Pin":null,"Minutes":15}""")]
    [InlineData("""{"Pin":"123456","Minutes":"soon"}""")]
    public void AnythingElseIsRefusedWithoutRepeatingIt(string line)
    {
        var e = Assert.Throws<InvalidDataException>(() => CoverMessages.Read<PinAttempt>(Encoding.UTF8.GetBytes(line)));

        Assert.DoesNotContain("123456", e.ToString());
    }

    [Fact]
    public void PinIsNotInTheText() => Assert.DoesNotContain("123456", new PinAttempt("123456", 15).ToString());

    [Fact]
    public async Task LongLineIsRefused()
    {
        var most = new string('a', LineReader.LongestLine);

        Assert.Equal(most, Encoding.UTF8.GetString((await Lines(most + "\n").ReadAsync(default))!));
        await Assert.ThrowsAsync<InvalidDataException>(() => Lines(most + "a\n").ReadAsync(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Lines(most + most + most).ReadAsync(default));
    }

    [Fact]
    public async Task UnfinishedLineIsNotAMessage() => Assert.Null(await Lines("{\"Pin\"").ReadAsync(default));

    [Fact]
    public async Task LineArrivingInPiecesIsJoined()
    {
        var lines = new LineReader(new OneByteStream(Bytes("one\ntwo\n")));

        Assert.Equal("one", Encoding.UTF8.GetString((await lines.ReadAsync(default))!));
        Assert.Equal("two", Encoding.UTF8.GetString((await lines.ReadAsync(default))!));
    }

    private sealed class OneByteStream(MemoryStream inner) : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer[..1], cancellationToken);
    }
}
