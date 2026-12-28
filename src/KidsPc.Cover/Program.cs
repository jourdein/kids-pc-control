using System.Diagnostics;
using System.Security.Principal;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

internal static class Program
{
    private static int Main(string[] args)
    {
        long trialStart = 0;
        bool isWorker = args is [Trial.WorkerArgument, var start] && long.TryParse(start, out trialStart);
        if (!isWorker && args is not ["--trial"])
            return Refuse("KidsPc.Cover does nothing on its own yet. Use --trial for the 60-second lock screen trial.");

        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            if (!identity.IsSystem)
                return Refuse("The trial must run as SYSTEM. From an administrator prompt: psexec -s -i KidsPc.Cover.exe --trial");
        }
        if (SessionId() == 0)
            return Refuse("The trial must run in the signed-in session, not session 0. Add -i to the psexec command.");

        return isWorker ? Trial.RunWorker(trialStart) : Trial.Supervise();
    }

    private static int Refuse(string message)
    {
        CoverLog.Write(message);
        if (AttachConsole(ATTACH_PARENT_PROCESS))
            Console.Error.WriteLine(message);
        else if (SessionId() != 0) // Nobody could see or close a box in session 0.
            MessageBox(IntPtr.Zero, message, "KidsPc.Cover", MB_ICONINFORMATION | MB_SETFOREGROUND);
        return 1;
    }

    private static int SessionId()
    {
        using Process current = Process.GetCurrentProcess();
        return current.SessionId;
    }
}
