using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Viewer.Core;

namespace Viewer.App;

// The wizard waits for a short-lived relay. A hidden worker owns the download,
// so closing a finished wizard or a viewer never abandons a partial package.
// The session-local mapping contains only the relay PID, worker PID and percent.
internal sealed class SetupMedia : IDisposable
{
    internal const string BackgroundEvent = @"Local\MoaView.Setup.BackgroundMedia";
    private const string MapName = @"Local\MoaView.Setup.Progress";
    private const int RelayId = 0, WorkerId = 4, Progress = 8, Capacity = 12;
    private const int Background = 10;
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _state;

    private SetupMedia(MemoryMappedFile map, MemoryMappedFileAccess access)
    {
        // A view keeps the bytes alive but not the Windows object name. The
        // next process must still be able to open the name after handoff.
        _map = map;
        try { _state = map.CreateViewAccessor(0, Capacity, access); }
        catch { map.Dispose(); throw; }
    }

    public void Dispose()
    {
        _state.Dispose();
        _map.Dispose();
    }

    private static SetupMedia Open(bool write) => new(
        MemoryMappedFile.OpenExisting(MapName, write ? MemoryMappedFileRights.ReadWrite : MemoryMappedFileRights.Read),
        write ? MemoryMappedFileAccess.ReadWrite : MemoryMappedFileAccess.Read);

    // No download URL or file name comes from the wizard, command line or mapping.
    internal static int Run()
    {
        using var background = EventWaitHandle.OpenExisting(BackgroundEvent);
        using var session = new SetupMedia(MemoryMappedFile.CreateNew(MapName, Capacity), MemoryMappedFileAccess.ReadWrite);
        session._state.Write(RelayId, Environment.ProcessId);
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "MoaView.exe"))
        {
            ArgumentList = { "--setup-media-worker", Environment.ProcessId.ToString() },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory
        }) ?? throw new InvalidOperationException();
        using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        int last = -1;
        do
        {
            int percent = session._state.ReadInt32(Progress);
            if (percent is >= 0 and < 100 && percent != last) output.WriteLine(last = percent);
            // Never hand off until the worker has its own handle on the mapping.
            if (session._state.ReadInt32(WorkerId) == process.Id && percent is >= 0 and < 100 &&
                background.WaitOne(0) && !process.HasExited) return Background;
        } while (!process.WaitForExit(100));
        if (process.ExitCode != 0 || session._state.ReadInt32(Progress) != 100) return 1;
        output.WriteLine(100);
        return 0;
    }

    private sealed class Reporter(MemoryMappedViewAccessor view) : IProgress<int>
    {
        public void Report(int value) => view.Write(Progress, Math.Clamp(value, 0, 99));
    }

    internal static int RunWorker(int relay)
    {
        using var session = Open(write: true);
        using var active = new Mutex(false, @"Local\MoaView.Setup.MediaWorker", out bool created);
        if (!created || relay <= 0 || session._state.ReadInt32(RelayId) != relay ||
            session._state.ReadInt32(WorkerId) != 0) return 2;
        session._state.Write(WorkerId, Environment.ProcessId);
        bool success = false;
        try
        {
            PlaybackComponents.InstallAsync(new Reporter(session._state), CancellationToken.None).GetAwaiter().GetResult();
            success = true;
            return 0;
        }
        finally { session._state.Write(Progress, success ? 100 : -1); }
    }

    internal static SetupMedia? Observe()
    {
        if (!AppStorage.Installed || !PlaybackComponents.PublicBuild) return null;
        try { return Open(write: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal int Percent
    {
        get
        {
            int value = _state.ReadInt32(Progress);
            if (value is < 0 or >= 100) return value == 100 ? 100 : -1;
            int pid = _state.ReadInt32(WorkerId);
            if (pid <= 0) pid = _state.ReadInt32(RelayId);
            try
            {
                using var worker = Process.GetProcessById(pid);
                if (!worker.HasExited) return value;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return _state.ReadInt32(Progress) == 100 ? 100 : -1;
        }
    }
}
