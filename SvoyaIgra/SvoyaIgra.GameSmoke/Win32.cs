using System.Runtime.InteropServices;
using System.Text;

namespace SvoyaIgra.GameSmoke;

/// <summary>Finds and closes Win32 dialogs (MessageBox, class #32770) owned by this process.</summary>
internal static class Win32
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WmClose = 0x0010;

    public static List<(IntPtr Hwnd, string Text)> MessageBoxes()
    {
        var found = new List<(IntPtr, string)>();
        var self = (uint)Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == self && IsWindowVisible(hwnd) && ClassName(hwnd) == "#32770")
            {
                var texts = new List<string>();
                EnumChildWindows(hwnd, (child, _) =>
                {
                    if (ClassName(child) == "Static" && Text(child) is { Length: > 0 } t) texts.Add(t);
                    return true;
                }, IntPtr.Zero);
                found.Add((hwnd, string.Join(" ", texts)));
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static void Close(IntPtr hwnd) => PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);

    private static string ClassName(IntPtr hwnd) { var sb = new StringBuilder(256); GetClassName(hwnd, sb, sb.Capacity); return sb.ToString(); }
    private static string Text(IntPtr hwnd) { var sb = new StringBuilder(1024); GetWindowText(hwnd, sb, sb.Capacity); return sb.ToString(); }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetKeyboardState(byte[] keys);

    /// <summary>No key is down for this thread any more; the keyboard and other programs are not touched.</summary>
    public static void ReleaseKeysForThisThread() => SetKeyboardState(new byte[256]);

}
