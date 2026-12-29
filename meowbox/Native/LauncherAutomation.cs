using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using System.Runtime.InteropServices;
using System.Text;
using Button = FlaUI.Core.AutomationElements.Button;
using TextBox = FlaUI.Core.AutomationElements.TextBox;

namespace meowbox.Native;

public static class LauncherAutomation
{
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static List<IntPtr> FindWindowsForPid(uint targetPid, Func<string, bool>? titleMatches = null)
    {
        var found = new List<IntPtr>();

        EnumWindows((hWnd, lParam) =>
        {
            GetWindowThreadProcessId(hWnd, out var pid);
            if(pid != targetPid || !IsWindowVisible(hWnd)) return true;

            if(titleMatches != null)
            {
                var sb = new StringBuilder(256);
                GetWindowText(hWnd, sb, sb.Capacity);
                if(!titleMatches(sb.ToString())) return true;
            }

            found.Add(hWnd);
            return true;
        }, IntPtr.Zero);

        return found;
    }
    
    private static string DescribeVisibleWindows(uint targetPid)
    {
        var seen = new List<string>();

        EnumWindows((hWnd, lParam) =>
        {
            if(!IsWindowVisible(hWnd)) return true;

            var sb = new StringBuilder(256);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString();
            if(title.Length == 0) return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            if(pid == targetPid || title.Contains("XIVLauncher", StringComparison.OrdinalIgnoreCase))
                seen.Add($"'{title}' pid {pid}");

            return true;
        }, IntPtr.Zero);

        return seen.Count == 0 ? "none" : string.Join(", ", seen);
    }

    private static Window? WaitForWindow(UIA3Automation automation, uint targetPid, Func<string, bool> titleMatches, DateTime deadline) =>
        WaitFor(() => FirstWindow(automation, FindWindowsForPid(targetPid, titleMatches), _ => true), deadline);
    
    private static Window? WaitForWindowContaining(UIA3Automation automation, uint targetPid, string automationId, DateTime deadline) =>
        WaitFor(() => FirstWindow(automation, FindWindowsForPid(targetPid),
            w => w.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) != null), deadline);

    private static Window? FirstWindow(UIA3Automation automation, List<IntPtr> handles, Func<Window, bool> accept)
    {
        foreach(var handle in handles)
        {
            try
            {
                if(automation.FromHandle(handle)?.AsWindow() is { } window && accept(window)) return window;
            }
            catch { /* something didn't work */ }
        }
        return null;
    }

    private static T? WaitFor<T>(Func<T?> find, DateTime deadline) => Retry.WhileNull(
        find,
        timeout: deadline - DateTime.UtcNow,
        interval: TimeSpan.FromMilliseconds(150),
        throwOnTimeout: false,
        ignoreException: true).Result;

    public static bool SubmitOtp(uint targetPid, string code, bool withoutFocus, TimeSpan timeout, string titleContains = "OTP")
    {
        var deadline = DateTime.UtcNow + timeout;

        using var automation = CreateAutomation(withoutFocus);
        if(WaitForWindow(automation, targetPid, t => t.Contains(titleContains, StringComparison.OrdinalIgnoreCase), deadline) is not { } window) return false;

        if(WaitFor(() => window.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))?.AsTextBox(), deadline) is not { } otpBox) return false;
        if(WaitFor(() => window.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("OK")))?.AsButton(), deadline) is not Button okButton) return false;

        if(!withoutFocus) otpBox.Focus();
        otpBox.Text = code;
        Retry.WhileFalse(() => okButton.IsEnabled, timeout: TimeSpan.FromSeconds(2), interval: TimeSpan.FromMilliseconds(50), throwOnTimeout: false);

        okButton.Invoke();
        return true;
    }
    
    private static UIA3Automation CreateAutomation(bool withoutFocus)
    {
        var automation = new UIA3Automation();
        // UIA otherwise brings the window forward on every SetValue, Toggle and Invoke.
        if(withoutFocus) automation.NativeAutomation2.AutoSetFocus = 0;
        return automation;
    }

    private static void SetText(TextBox box, string value)
    {
        box.Focus();

        var valuePattern = box.Patterns.Value.PatternOrDefault;
        if(valuePattern != null && !valuePattern.IsReadOnly)
        {
            try { valuePattern.SetValue(value); return; }
            catch { /* something didn't work */ }
        }

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(VirtualKeyShort.DELETE);
        Keyboard.Type(value);
    }
    
    // The launcher only reads the username box when it loses focus inside its own window.
    private static bool CommitUsername(Window window, TextBox userBox, DateTime deadline) =>
        TabUntil(window, () => userBox.Properties.HasKeyboardFocus.Value, deadline) &&
        TabUntil(window, () => !userBox.Properties.HasKeyboardFocus.Value, deadline);

    private static bool TabUntil(Window window, Func<bool> isReached, DateTime deadline)
    {
        var handle = window.Properties.NativeWindowHandle.Value;
        while(!isReached())
        {
            if(DateTime.UtcNow >= deadline) return false;

            PostMessage(handle, WM_KEYDOWN, (IntPtr)VirtualKeyShort.TAB, IntPtr.Zero);
            PostMessage(handle, WM_KEYUP, (IntPtr)VirtualKeyShort.TAB, IntPtr.Zero);
            Thread.Sleep(100);
        }
        return true;
    }

    // The login button has no automation id and its text is localised, but it always follows the Steam checkbox.
    private static Button? FindLoginButton(Window window) =>
        window.FindFirstDescendant(cf => cf.ByAutomationId("SteamCheckBox"))?.Parent.FindAllChildren()
            .SkipWhile(e => e.Properties.AutomationId.ValueOrDefault != "SteamCheckBox")
            .FirstOrDefault(e => e.ControlType == ControlType.Button)?.AsButton();

    public static string? FillLogin(uint targetPid, string username, string password, bool useOtp, bool withoutFocus, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        using var automation = CreateAutomation(withoutFocus);
        if(WaitForWindowContaining(automation, targetPid, "LoginUsername", deadline) is not { } window)
            return $"login window not found for pid {targetPid}; visible windows: {DescribeVisibleWindows(targetPid)}";

        if(window.FindFirstDescendant(cf => cf.ByAutomationId("LoginUsername"))?.AsTextBox() is not { } userBox)
            return "username field vanished";

        if(WaitFor(() => window.FindFirstDescendant(cf => cf.ByAutomationId("LoginPassword"))?.AsTextBox(), deadline) is not { } passwordBox)
            return "password field not found";

        if(withoutFocus)
        {
            userBox.Patterns.Value.Pattern.SetValue(username);
            passwordBox.Patterns.Value.Pattern.SetValue(password);
            if(!CommitUsername(window, userBox, deadline)) return "could not commit the username";
        }
        else
        {
            window.SetForeground();

            SetText(userBox, username);
            SetText(passwordBox, password);
        }

        if(WaitFor(() => window.FindFirstDescendant(cf => cf.ByAutomationId("OtpCheckBox"))?.AsCheckBox(), deadline) is not { } otpCheckBox) return "OTP checkbox not found";
        if(otpCheckBox.IsChecked != useOtp) otpCheckBox.IsChecked = useOtp;

        if(withoutFocus)
        {
            if(WaitFor(() => FindLoginButton(window), deadline) is not { } loginButton) return "login button not found";

            ForegroundLock.Acquire();
            loginButton.Invoke();
            return null;
        }

        passwordBox.Focus();
        Keyboard.Type(VirtualKeyShort.ENTER);
        return null;
    }
}
