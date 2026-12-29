using System.IO;
using KidsPc.Core;

namespace KidsPc.Cover;

/// <summary>Diagnostics. Never pass anything the user typed.</summary>
internal static class CoverLog
{
    private const string FileName = "KidsPc.Cover.log";
    private static LogFile s_file = new(Path.Combine(AppContext.BaseDirectory, FileName));

    public static string FilePath => s_file.FilePath;

    /// <summary>Call first in a process that the service has started. Otherwise the log is next to the exe.</summary>
    public static void UseServiceFolder() => s_file = new(Path.Combine(ServiceFolder.Path, FileName));

    public static void Write(string message) => s_file.Write(message);

    /// <summary>For polling: writes only when the result of this call differs from its last one.</summary>
    public static void WriteChanged(string call, string result) => s_file.WriteChanged(call, result);
}
