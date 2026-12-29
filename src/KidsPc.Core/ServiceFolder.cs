namespace KidsPc.Core;

/// <summary>Where the installed service keeps its settings and logs.</summary>
public static class ServiceFolder
{
    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KidsPc");
}
