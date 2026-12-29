using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace meowbox.Native;

// Everything the launcher starts joins its job, so each game can be traced back to the launcher it came from.
public sealed class LaunchedProcesses : IDisposable
{
    private const uint PROCESS_TERMINATE = 0x0001;
    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const int JobObjectBasicProcessIdList = 3;
    private const int MaxProcessIds = 256;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, IntPtr lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(IntPtr hJob, int infoClass, ref JOBOBJECT_BASIC_PROCESS_ID_LIST info, int infoLength, IntPtr lpReturnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private readonly IntPtr _job;

    public LaunchedProcesses(uint launcherPid)
    {
        _job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if(_job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

        var launcher = OpenProcess(PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, launcherPid);
        try
        {
            if(launcher == IntPtr.Zero || !AssignProcessToJobObject(_job, launcher)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if(launcher != IntPtr.Zero) CloseHandle(launcher);
        }
    }

    // Null once the launcher and everything it started have exited without a game.
    public uint? WaitForGame()
    {
        while(true)
        {
            var pids = GetRunningPids();
            if(pids.Length == 0) return null;

            foreach(var pid in pids)
                if(IsGame(pid)) return pid;

            Thread.Sleep(500);
        }
    }

    // Closing the job leaves its processes running.
    public void Dispose() => CloseHandle(_job);

    private uint[] GetRunningPids()
    {
        var list = new JOBOBJECT_BASIC_PROCESS_ID_LIST { ProcessIds = new UIntPtr[MaxProcessIds] };
        if(!QueryInformationJobObject(_job, JobObjectBasicProcessIdList, ref list, Marshal.SizeOf<JOBOBJECT_BASIC_PROCESS_ID_LIST>(), IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        return [.. list.ProcessIds.Take((int)list.NumberOfProcessIdsInList).Select(id => (uint)id)];
    }

    private static bool IsGame(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.Equals("ffxiv_dx11", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; /* it exited in the meantime */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_PROCESS_ID_LIST
    {
        public uint NumberOfAssignedProcesses;
        public uint NumberOfProcessIdsInList;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxProcessIds)]
        public UIntPtr[] ProcessIds;
    }
}
