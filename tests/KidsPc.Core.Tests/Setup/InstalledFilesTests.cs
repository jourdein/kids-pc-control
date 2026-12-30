namespace KidsPc.Core.Tests;

public sealed class InstalledFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kidspc files ").FullName;
    private string Source => Path.Combine(_root, "un zipped");
    private string Installed => Path.Combine(_root, "Program Files", "KidsPc");
    private InstalledFiles Files => new(Source, Installed);

    public InstalledFilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Program Files"));
        Write(Source, "new");
        File.WriteAllText(Path.Combine(Source, "notes.txt"), "not part of the program");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Write(string folder, string version)
    {
        foreach (var part in new[] { "service", "cover" })
        {
            Directory.CreateDirectory(Path.Combine(folder, part, "en"));
            File.WriteAllText(Path.Combine(folder, part, "a.dll"), version);
            File.WriteAllText(Path.Combine(folder, part, "en", "b.dll"), version);
        }
    }

    private string? Version() => File.Exists(Path.Combine(Installed, "cover", "en", "b.dll"))
        ? File.ReadAllText(Path.Combine(Installed, "cover", "en", "b.dll")) : null;

    private string[] InProgramFiles() => [.. Directory.GetDirectories(Path.Combine(_root, "Program Files")).Select(d => Path.GetFileName(d)!)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCopyTakesTheirPlaceAndNothingElseIsLeft(bool update)
    {
        if (update)
            Write(Installed, "old");

        Files.Stage();
        Assert.Equal(update ? "old" : null, Version());
        Files.Swap();
        Files.DropSpares();

        Assert.Equal("new", Version());
        Assert.Equal(["KidsPc"], InProgramFiles());
        Assert.False(File.Exists(Path.Combine(Installed, "notes.txt")));
    }

    [Theory]
    [InlineData("service")]
    [InlineData("cover")]
    public void AnIncompleteDownloadChangesNothing(string missing)
    {
        Write(Installed, "old");
        Directory.Delete(Path.Combine(Source, missing), recursive: true);

        Assert.ThrowsAny<IOException>(Files.Stage);

        Assert.Equal("old", Version());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEarlierVersionCanComeBack(bool update)
    {
        if (update)
            Write(Installed, "old");
        Files.Stage();
        Files.Swap();

        Files.Restore();
        Files.DropSpares();

        Assert.Equal(update ? "old" : null, Version());
        Assert.Equal(update ? ["KidsPc"] : [], InProgramFiles());
    }

    [Fact]
    public void RestoringBeforeTheSwapKeepsWhatIsThere()
    {
        Write(Installed, "old");
        Files.Stage();

        Files.Restore();

        Assert.Equal("old", Version());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HalfASwapIsUndoneOrDoneAgain(bool runAgain)
    {
        Write(Installed, "old");
        Files.Stage();
        Directory.Move(Installed, Installed + ".old");

        if (runAgain)
        {
            Files.Stage();
            Assert.Equal("old", Version());
            Files.Swap();
            Assert.Equal("new", Version());
        }
        else
        {
            Files.Restore();
            Assert.Equal("old", Version());
        }
    }

    [Fact]
    public void RemovesAllAndCanDoItAgain()
    {
        Write(Installed, "old");
        Files.Stage();

        Assert.True(Files.Remove(_ => Assert.Fail("Nothing is in use.")));
        Assert.True(Files.Remove(_ => Assert.Fail("Nothing is there.")));

        Assert.Empty(InProgramFiles());
    }

    [Fact]
    public void WhatIsInUseIsMovedAwaySoThatANewInstallIsSafe()
    {
        Write(Installed, "old");
        var atRestart = new List<string>();
        var files = new InstalledFiles(Source, Installed)
        {
            DeleteFile = f =>
            {
                if (File.ReadAllText(f) == "old" && Path.GetFileName(f) == "a.dll")
                    throw new UnauthorizedAccessException("in use");
                File.Delete(f);
            },
        };

        Assert.False(files.Remove(atRestart.Add));

        Assert.False(Directory.Exists(Installed));
        Assert.All(atRestart, f => Assert.DoesNotContain(Installed + Path.DirectorySeparatorChar, f));
        Files.Stage();
        Files.Swap();
        foreach (var path in atRestart) // As Windows does it: in order, and folders only if they are empty.
        {
            if (File.Exists(path))
                File.Delete(path);
            else
                Directory.Delete(path);
        }
        Assert.Equal("new", Version());
        Assert.Equal(["KidsPc"], InProgramFiles());
    }

    [Fact]
    public void LinksAreRemovedAndNeverFollowed()
    {
        var precious = Path.Combine(_root, "precious");
        Write(precious, "precious");
        Write(Installed, "old");
        Directory.CreateSymbolicLink(Path.Combine(Installed, "link"), precious);

        var files = new InstalledFiles(Source, Installed) { DeleteFile = _ => throw new IOException("in use") };
        files.Remove(_ => { });

        Assert.True(File.Exists(Path.Combine(precious, "service", "a.dll")));
        Assert.False(Directory.Exists(Installed));
    }
}
