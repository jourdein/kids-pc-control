using System.ComponentModel;
using System.Runtime.InteropServices;

namespace KidsPc.Cover;

internal static class Win32Error
{
    public static Win32Exception LastError(string call)
    {
        int error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error, $"{call} failed: error {error} ({Marshal.GetPInvokeErrorMessage(error)})");
    }

    // Call straight after the P/Invoke, before anything can overwrite the error code.
    public static string Result(bool ok)
    {
        if (ok) return "ok";
        int error = Marshal.GetLastPInvokeError();
        return $"failed, error {error} ({Marshal.GetPInvokeErrorMessage(error)})";
    }
}
