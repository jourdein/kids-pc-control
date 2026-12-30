namespace KidsPc.Core;

/// <summary>
/// The installer's way to have the service close its lock screens when it stops, which an ordinary stop does
/// not do. It is a file because only administrators can write to that folder, while Windows lets every user
/// send a service control codes of its own.
/// </summary>
public sealed class CoverCloseRequest(string folder)
{
    private readonly string _file = Path.Combine(folder, "close-lock-screens");

    public bool IsMade => File.Exists(_file);

    public void Make() => File.WriteAllText(_file, "");

    /// <summary>One left behind would let a later stop take a lock away.</summary>
    public void Clear()
    {
        if (IsMade)
            File.Delete(_file);
    }
}
