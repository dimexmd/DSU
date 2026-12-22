using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DSU;

// Only needed when the main DSU process itself was started elevated.
// Use the same account's linked UAC token, never another desktop user's credentials.
internal static class LimitedWinget
{
    [StructLayout(LayoutKind.Sequential)]
    struct Startup
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short ShowWindow, ReservedSize;
        public nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out nint value, int size, out int returned);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, int logonFlags, string application,
        StringBuilder command, int flags, nint environment, string? directory, ref Startup startup, out ProcessInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(SafeProcessHandle process, out int code);
    [DllImport("kernel32.dll")]
    static extern bool TerminateProcess(SafeProcessHandle process, int code);

    internal static async Task<(int code, string output)> RunAsync(string args, TimeSpan timeout, CancellationToken ct)
    {
        const int TokenLinkedToken = 19, CreateNoWindow = 0x08000000;
        var exe = Winget.FindExe() ?? throw new FileNotFoundException("winget");
        using var identity = WindowsIdentity.GetCurrent();
        if (!GetTokenInformation(identity.AccessToken, TokenLinkedToken, out var raw, IntPtr.Size, out _))
            throw new Win32Exception();
        using var limited = new SafeAccessTokenHandle(raw);
        using var user = new WindowsIdentity(raw);
        if (user.User != identity.User || new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException();
        var startup = new Startup { Size = Marshal.SizeOf<Startup>() };
        var command = new StringBuilder($"\"{exe}\" {args}");
        if (!CreateProcessWithTokenW(limited, 0, exe, command, CreateNoWindow, 0, null, ref startup, out var info))
            throw new Win32Exception();
        using var process = new SafeProcessHandle(info.Process, true);
        using var thread = new SafeWaitHandle(info.Thread, true);
        using var wait = new EventWaitHandle(false, EventResetMode.AutoReset);
        wait.SafeWaitHandle = new SafeWaitHandle(info.Process, false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(timeout);
        if (await Task.Run(() => WaitHandle.WaitAny(new WaitHandle[] { wait, stop.Token.WaitHandle })) != 0)
        {
            TerminateProcess(process, Winget.TimeoutCode);
            return (Winget.TimeoutCode, "");
        }
        if (!GetExitCodeProcess(process, out int code)) throw new Win32Exception();
        return (code, "");
    }
}
