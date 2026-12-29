using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Viewer.Smoke;

internal static partial class Program
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal int Size;
        internal string? Reserved, Desktop, Title;
        internal int X, Y, Width, Height, Cols, Rows, Fill, Flags;
        internal short Show, ReservedSize;
        internal nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal int ProcessId, ThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, string? device, nint mode, uint flags, uint access, nint attributes);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    [DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint id);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformation(nint handle, int index, StringBuilder name, int size, out int needed);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder command, nint processAttrs,
        nint threadAttrs, bool inherit, uint flags, nint environment, string? workingDir, ref StartupInfo startup, out ProcessInfo child);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(nint process, out int code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    // WPF focus needs an active HWND. Keep the viewer and LibVLC worker windows
    // together on a private desktop without switching the user's input desktop.
    private static int RunOnFocusDesktop(string? expected)
    {
        const string prefix = "MoaViewCheck";
        if (Viewer.Core.AppStorage.Installed) throw new InvalidOperationException("Use a disposable portable profile");
        if (expected != null)
        {
            const int objectName = 2;
            var current = new StringBuilder(256);
            if (!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), objectName, current, 2 * current.Capacity, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!expected.StartsWith(prefix, StringComparison.Ordinal) || current.ToString() != expected)
                throw new InvalidOperationException("Expected private focus test desktop");
            return Run(["--controller-focus"]);
        }

        string name = prefix + Guid.NewGuid().ToString("N");
        const uint createWindowsAndMenus = 0x06, readWriteAndEnumerate = 0xC1;
        var desktop = CreateDesktop(name, null, 0, 0, createWindowsAndMenus | readWriteAndEnumerate, 0);
        if (desktop == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            string exe = Path.Combine(AppContext.BaseDirectory, "Viewer.Smoke.exe");
            Directory.CreateDirectory(Reports);
            using var log = new FileStream(Path.Combine(Reports, name + ".log"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.Read | FileShare.Inheritable, 4096, FileOptions.DeleteOnClose);
            const int useStdHandles = 0x100, noConsole = 0x08000000;
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name, Flags = useStdHandles,
                Output = log.SafeFileHandle.DangerousGetHandle(), Error = log.SafeFileHandle.DangerousGetHandle() };
            var command = new StringBuilder($"\"{exe}\" --controller-focus {name}");
            if (!CreateProcess(exe, command, 0, 0, true, noConsole, 0, null, ref startup, out var child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (WaitForSingleObject(child.Process, uint.MaxValue) != 0 || !GetExitCodeProcess(child.Process, out var code))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                log.Position = 0;
                using var reader = new StreamReader(log);
                Console.Write(reader.ReadToEnd());
                return code;
            }
            finally { CloseHandle(child.Thread); CloseHandle(child.Process); }
        }
        finally { CloseDesktop(desktop); }
    }
}
