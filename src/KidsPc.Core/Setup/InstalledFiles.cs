namespace KidsPc.Core;

/// <summary>
/// The program's folder, with the next version beside it as ".new" and the one before as ".old", so that
/// putting a version in place is only two renames. While there is an ".old", it is the last version known to
/// work, and it is deleted only by <see cref="DropEarlier"/>.
/// </summary>
/// <param name="source">Where the program was unzipped. It holds the folders "service" and "cover".</param>
public sealed class InstalledFiles(string source, string installed)
{
    private static readonly string[] s_parts = ["service", "cover"];
    private static readonly string[] s_programs = [Path.Combine("service", "KidsPc.Service.exe"), Path.Combine("cover", "KidsPc.Cover.exe")];

    // About 5 seconds, to outlast something like a virus scanner looking at new files.
    private const int MoveTries = 10;

    private readonly string _new = installed + ".new";
    private readonly string _old = installed + ".old";
    private readonly string _unused = installed + ".unused-";

    /// <summary>For tests, as only Windows keeps a running program from being deleted or moved.</summary>
    internal Action<string> DeleteFile { get; init; } = File.Delete;
    internal Action<string, string> MoveFolder { get; init; } = Directory.Move;
    internal TimeSpan MoveDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Copies the program beside the installed one. First finishes what a power loss may have cut short.</summary>
    public void Stage()
    {
        if (!IsComplete(installed) && IsComplete(_old))
        {
            PutAside();
            Move(_old, installed);
        }
        if (Missing(source) is { } missing)
            throw new FileNotFoundException($"{Path.Combine(source, missing)} is missing. Unzip the whole download, and run it from there.");

        DropStaged();
        foreach (var part in s_parts)
            Copy(new(Path.Combine(source, part)), Path.Combine(_new, part));
    }

    /// <summary>Deletes only the copy.</summary>
    public void DropStaged() => Delete(_new);

    /// <summary>
    /// Puts the copy in place. An ".old" that is still there means that what is installed was never found to
    /// work, so the ".old" stays the one to go back to.
    /// </summary>
    public void Swap()
    {
        if (Directory.Exists(_old))
            PutAside();
        else if (Directory.Exists(installed))
            Move(installed, _old);
        Move(_new, installed);
    }

    /// <summary>Undoes <see cref="Swap"/>, however far it came. Throws if the version from before is not back.</summary>
    public void Restore()
    {
        if (!Directory.Exists(_new) && Directory.Exists(installed))
            Move(installed, _new);
        if (!Directory.Exists(installed) && Directory.Exists(_old))
            Move(_old, installed);
    }

    /// <summary>Call it once the installed version is known to work. Does nothing if that one is not complete.</summary>
    public void DropEarlier()
    {
        if (!IsComplete(installed))
            return;
        if (Directory.Exists(_old))
            Move(_old, UnusedName()); // At once, so that a half-deleted one is never taken for a version to go back to.
        foreach (var folder in Unused())
            Delete(folder);
    }

    /// <summary>
    /// Deletes the program, which may be the one that is running. What is in use is moved to a folder of its own
    /// first, so that what Windows deletes at the next restart is never a version installed in the meantime.
    /// </summary>
    /// <param name="deleteAtRestart">Called with files first, and then the folders they are in.</param>
    /// <returns>False if something is left until then.</returns>
    public bool Remove(Action<string> deleteAtRestart)
    {
        var parked = new List<string>();
        var parking = $"{installed}.removed-{Guid.NewGuid():N}";
        var foldersInUse = new List<string>();
        foreach (var folder in new[] { installed, _new, _old }.Concat(Unused()))
            RemoveFolder(new(folder), file =>
            {
                Directory.CreateDirectory(parking);
                var to = Path.Combine(parking, parked.Count.ToString());
                File.Move(file, to);
                parked.Add(to);
            }, foldersInUse);

        parked.ForEach(deleteAtRestart);
        if (parked.Count > 0)
            deleteAtRestart(parking);
        foldersInUse.ForEach(deleteAtRestart); // Windows leaves them if they are not empty by then.
        return parked.Count + foldersInUse.Count == 0;
    }

    private static string? Missing(string folder) => s_programs.FirstOrDefault(p => !File.Exists(Path.Combine(folder, p)));

    private static bool IsComplete(string folder) => Missing(folder) is null;

    private string UnusedName() => _unused + Guid.NewGuid().ToString("N");

    private string[] Unused()
    {
        var parent = Path.GetDirectoryName(installed)!;
        return Directory.Exists(parent) ? Directory.GetDirectories(parent, Path.GetFileName(_unused) + "*") : [];
    }

    private void PutAside()
    {
        if (Directory.Exists(installed))
            Move(installed, UnusedName());
    }

    /// <summary>Removes links without following them.</summary>
    private static void Delete(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private void RemoveFolder(DirectoryInfo folder, Action<string> park, List<string> foldersInUse)
    {
        if (!folder.Exists)
            return;
        if (folder.LinkTarget is null)
        {
            foreach (var file in folder.GetFiles())
            {
                try
                {
                    DeleteFile(file.FullName);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    park(file.FullName);
                }
            }
            foreach (var inner in folder.GetDirectories())
                RemoveFolder(inner, park, foldersInUse);
        }
        try
        {
            folder.Delete();
        }
        catch (IOException) when (folder.LinkTarget is null)
        {
            foldersInUse.Add(folder.FullName); // Such as the current folder of a Command Prompt.
        }
    }

    /// <summary>
    /// Each file is on the disk before the swap, or a power loss after it could leave the new version empty. Only
    /// the content is copied, so none keeps the mark that Windows gives to downloads.
    /// </summary>
    private static void Copy(DirectoryInfo from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in from.GetFiles())
        {
            using var source = file.OpenRead();
            using var target = new FileStream(Path.Combine(to, file.Name), FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(target);
            target.Flush(flushToDisk: true);
        }
        foreach (var folder in from.GetDirectories())
            Copy(folder, Path.Combine(to, folder.Name));
    }

    private void Move(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                MoveFolder(from, to);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == MoveTries)
                    throw new IOException($"The folder {from} is in use. Close other windows that use it, or restart the PC, and try again.", e);
                Thread.Sleep(MoveDelay);
            }
        }
    }
}
