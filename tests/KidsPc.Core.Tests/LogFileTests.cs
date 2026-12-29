namespace KidsPc.Core.Tests;

public sealed class LogFileTests : IDisposable
{
    private readonly TestPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private string PathTo(string name) => Path.Combine(_pc.Folder, "new folder", name);

    [Fact]
    public void WritesOneLineEachAndMakesTheFolder()
    {
        var log = new LogFile(PathTo("a.log"));

        log.Write("one");
        log.Write("two");

        var lines = File.ReadAllLines(log.FilePath);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("one", lines[0]);
    }

    [Fact]
    public void RepeatedResultsAreWrittenOnce()
    {
        var log = new LogFile(PathTo("a.log"));
        foreach (var result in new[] { "ok", "ok", "failed", "failed", "ok" })
            log.WriteChanged("Pipe", result);

        Assert.Equal(3, File.ReadAllLines(log.FilePath).Length);
    }

    [Fact]
    public void SizeIsLimited()
    {
        var log = new LogFile(PathTo("a.log"), maxBytes: 1000);
        for (var i = 0; i < 200; i++)
            log.Write($"line {i} {new string('x', 50)}");

        var files = Directory.GetFiles(Path.GetDirectoryName(log.FilePath)!);
        Assert.Equal(2, files.Length);
        Assert.All(files, f => Assert.InRange(new FileInfo(f).Length, 1, 1200));
        Assert.Contains("line 199", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void FailureToWriteIsIgnored() => new LogFile(_pc.Folder).Write("The path is a folder.");
}
