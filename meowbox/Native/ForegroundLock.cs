using System.Runtime.InteropServices;

namespace meowbox.Native;

public static class ForegroundLock
{
    private const uint LSFW_LOCK = 1;
    private const uint LSFW_UNLOCK = 2;
    private const byte UnassignedKey = 0xE8;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool LockSetForegroundWindow(uint uLockCode);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    // Windows drops the lock by itself once the user clicks another window or presses ALT.
    public static void Acquire()
    {
        // Only the process behind the latest input may lock, and meowbox is in the background for most of a batch launch.
        keybd_event(UnassignedKey, 0, 0, UIntPtr.Zero);
        keybd_event(UnassignedKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        LockSetForegroundWindow(LSFW_LOCK);
    }

    public static void Release() => LockSetForegroundWindow(LSFW_UNLOCK);
}
