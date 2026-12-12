using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BackloggdLogger.Core;
using Microsoft.Win32;

namespace BackloggdLogger;

interface ISteamSource
{
    uint RunningAppId();
    string? AppName(uint appId);

    // The folder the Steam app is installed in (steamapps\common\<dir>), when it can be read.
    string? InstallFolder(uint appId) => null;
}

interface IProcessSource
{
    IReadOnlySet<string> RunningExePaths(IEnumerable<string> trackedPaths);

    // The full paths of running processes whose exe name is a known emulator (EmulatorTitles.Detect).
    IReadOnlyList<string> RunningKnownEmulators();

    // The titles of the visible top-level windows of every running process of these exes, keyed
    // by the lowercased exe path. Exes that aren't running have no entry.
    IReadOnlyDictionary<string, IReadOnlyList<string>> WindowTitles(IEnumerable<string> exePaths);
}

sealed class RegistrySteamSource : ISteamSource
{
    readonly Dictionary<uint, string?> _names = new();

    public uint RunningAppId()
    {
        // Steam leaves RunningAppID set when it closes or crashes while a game runs.
        if (!SteamRunning()) return 0;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        var id = key?.GetValue("RunningAppID") is int v ? unchecked((uint)v) : 0;
        return GameIds.IsSteamShortcut(id) ? 0 : id;
    }

    static bool SteamRunning() => ProcessList.Get().Any(p => string.Equals(p.Name, "steam", StringComparison.OrdinalIgnoreCase));

    readonly Dictionary<uint, string?> _folders = new();

    public string? InstallFolder(uint appId)
    {
        if (_folders.TryGetValue(appId, out var cached)) return cached;
        string? folder = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath)
            {
                var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                var libraries = File.Exists(vdf) ? SteamFiles.LibraryPaths(File.ReadAllText(vdf)) : new[] { steamPath };
                foreach (var lib in libraries)
                {
                    var acf = Path.Combine(lib, "steamapps", $"appmanifest_{appId}.acf");
                    if (!File.Exists(acf)) continue;
                    if (SteamFiles.InstallDir(File.ReadAllText(acf)) is { } dir) folder = Path.GetFullPath(Path.Combine(lib, "steamapps", "common", dir));
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { folder = null; }
        // Not found is kept too, like a found folder, so a game without one isn't looked up on every poll.
        _folders[appId] = folder;
        return folder;
    }

    public string? AppName(uint appId)
    {
        if (_names.TryGetValue(appId, out var cached)) return cached;
        string? name = null;
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            if (key?.GetValue("SteamPath") is string steamPath)
            {
                var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                try
                {
                    var libraries = File.Exists(vdf) ? SteamFiles.LibraryPaths(File.ReadAllText(vdf)) : new[] { steamPath };
                    foreach (var lib in libraries)
                    {
                        var acf = Path.Combine(lib, "steamapps", $"appmanifest_{appId}.acf");
                        if (!File.Exists(acf)) continue;
                        name = SteamFiles.AppName(File.ReadAllText(acf));
                        break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { name = null; }
            }
        }
        if (name is not null) _names[appId] = name;
        return name;
    }
}

sealed class WindowsProcessSource : IProcessSource
{
    public IReadOnlySet<string> RunningExePaths(IEnumerable<string> trackedPaths) =>
        Running(trackedPaths).Values.ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Whether a process name is a known emulator's, worked out once per name.
    readonly Dictionary<string, bool> _isEmulator = new(StringComparer.Ordinal);

    // Names are compared first; the full path is read only for a match.
    public IReadOnlyList<string> RunningKnownEmulators()
    {
        var found = new List<string>();
        foreach (var p in ProcessList.Get())
        {
            if (!_isEmulator.TryGetValue(p.Name, out var emu)) _isEmulator[p.Name] = emu = EmulatorTitles.Detect(p.Name + ".exe") is not null;
            if (!emu) continue;
            var path = ProcessList.PathOf(p.Id);
            if (path is not null && !found.Contains(path, StringComparer.OrdinalIgnoreCase)) found.Add(path);
        }
        return found;
    }

    // One window walk per poll, and only while one of the exes runs.
    public IReadOnlyDictionary<string, IReadOnlyList<string>> WindowTitles(IEnumerable<string> exePaths)
    {
        var byPid = Running(exePaths);
        var titles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (byPid.Count == 0) return titles;
        var lists = byPid.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(p => p, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, title) in TopWindows.Titles(byPid.Keys.ToHashSet()))
            lists[byPid[pid]].Add(title);
        foreach (var (path, list) in lists) titles[path] = list;
        return titles;
    }

    // Running processes of these exes: process id to lowercased exe path. A process that exits
    // or can't be opened while it is read is skipped.
    static Dictionary<int, string> Running(IEnumerable<string> paths)
    {
        var running = new Dictionary<int, string>();
        // One walk over the processes however many exes are looked for (every installed Epic and
        // GOG game is): names are compared first, and the full path is read only for a match.
        var byName = paths.ToLookup(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase);
        if (byName.Count == 0) return running;
        foreach (var p in ProcessList.Get())
        {
            if (!byName.Contains(p.Name)) continue;
            var path = ProcessList.PathOf(p.Id);
            if (path is not null && byName[p.Name].Contains(path, StringComparer.OrdinalIgnoreCase))
                running[p.Id] = path.ToLowerInvariant();
        }
        return running;
    }
}

// Running processes by id and name, kept up to date between polls instead of listed afresh. A full list costs
// the kernel a walk over every thread of every process (10+ ms on a busy PC). Here the first call walks all
// processes once and keeps a handle to each; later calls ask the kernel only for the processes created since
// (new ones join the end of its list, after the last one seen) and see exits by waiting on the held handles.
// One update serves every check of the same poll: a list under half a second old is reused, which is shorter
// than the 1 s minimum poll, so each poll still sees a fresh one.
static class ProcessList
{
    sealed record Entry(IntPtr Handle, bool Waitable, int Id, string Name, string Path);

    static readonly object Gate = new();
    static readonly Dictionary<int, Entry> Live = new();
    static IntPtr _tail;
    static bool _broken;
    static List<(int Id, string Name)>? _list;
    static long _takenAt;

    // Benchmark hook (tools/Bench): the next Get updates the list, as the next poll would.
    internal static void Reset() => _takenAt = Environment.TickCount64 - 500;

    public static List<(int Id, string Name)> Get()
    {
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_list is not null && now - _takenAt < 500) return _list;
            _takenAt = now;
            if (_broken) return _list = Fallback();
            try
            {
                var changed = DropExited() | AddNew();
                if (changed || _list is null) _list = Live.Values.Select(e => (e.Id, e.Name)).ToList();
                return _list;
            }
            catch (Exception ex)
            {
                // Can't be followed this way on this PC: every later call lists processes the .NET way.
                _broken = true;
                Log.Write("errors", "process list: " + ex.Message);
                return _list = Fallback();
            }
        }
    }

    // The full exe path of a process in the list, without opening it again.
    public static string? PathOf(int pid)
    {
        lock (Gate) return !_broken && Live.TryGetValue(pid, out var e) ? e.Path : ProcessPaths.Get(pid);
    }

    static List<(int Id, string Name)> Fallback()
    {
        var list = new List<(int Id, string Name)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { list.Add((p.Id, p.ProcessName)); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return list;
    }

    const uint QueryLimited = 0x1000;
    const uint Synchronize = 0x100000;
    const int StillActive = 259;
    const int StatusNoMoreEntries = unchecked((int)0x8000001A);
    const uint WaitTimeout = 0x102;
    const int MaxWait = 64;

    [DllImport("ntdll.dll")]
    static extern int NtGetNextProcess(IntPtr process, uint access, uint attributes, uint flags, out IntPtr next);

    [DllImport("kernel32.dll")]
    static extern int GetProcessId(IntPtr process);

    [DllImport("kernel32.dll")]
    static extern bool GetExitCodeProcess(IntPtr process, out int code);

    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    static extern uint WaitForMultipleObjects(int count, IntPtr[] handles, bool all, uint ms);

    static bool Exited(IntPtr h) => !GetExitCodeProcess(h, out var code) || code != StillActive;

    // Processes created since the last call, from the one after the last seen. The kernel also hands out a process
    // that has ended while someone still holds it open; those are skipped like processes without a readable path
    // (System, Registry), which are never games.
    static bool AddNew()
    {
        var added = false;
        while (true)
        {
            var status = NtGetNextProcess(_tail, QueryLimited, 0, 0, out var next);
            if (status == StatusNoMoreEntries) return added;
            if (status < 0) throw new System.ComponentModel.Win32Exception($"NtGetNextProcess 0x{status:X8}");
            if (_tail != IntPtr.Zero) CloseHandle(_tail);
            _tail = next;
            var pid = GetProcessId(next);
            if (Live.ContainsKey(pid) || Exited(next)) continue;
            if (ProcessPaths.Of(next) is not { } path) continue;
            // A handle that can be waited on, so its exit is seen with the others in one call. Without the right
            // (a process of another user) its exit code is read instead.
            var own = OpenProcess(QueryLimited | Synchronize, false, pid);
            var waitable = own != IntPtr.Zero;
            if (!waitable && !DuplicateQuery(next, out own)) continue;
            var name = System.IO.Path.GetFileName(path);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            Live[pid] = new Entry(own, waitable, pid, name, path);
            added = true;
        }
    }

    // Ended processes leave the list and their handles are closed, which also frees the process for the system.
    static bool DropExited()
    {
        var gone = new List<Entry>();
        var batch = new IntPtr[MaxWait];
        var owners = new Entry[MaxWait];
        var n = 0;
        void Flush()
        {
            // WaitForMultipleObjects names the first ended handle; it is moved out and the rest is waited on again.
            while (n > 0)
            {
                var r = WaitForMultipleObjects(n, batch, false, 0);
                if (r == WaitTimeout) break;
                if (r >= n)
                {
                    for (var i = 0; i < n; i++) if (Exited(batch[i])) gone.Add(owners[i]);
                    break;
                }
                gone.Add(owners[r]);
                n--;
                batch[r] = batch[n];
                owners[r] = owners[n];
            }
            n = 0;
        }
        foreach (var e in Live.Values)
        {
            if (!e.Waitable)
            {
                if (Exited(e.Handle)) gone.Add(e);
                continue;
            }
            batch[n] = e.Handle;
            owners[n++] = e;
            if (n == MaxWait) Flush();
        }
        Flush();
        foreach (var e in gone)
        {
            Live.Remove(e.Id);
            CloseHandle(e.Handle);
        }
        return gone.Count > 0;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, bool inherit, uint options);

    static bool DuplicateQuery(IntPtr h, out IntPtr copy)
    {
        var self = GetCurrentProcess();
        return DuplicateHandle(self, h, self, out copy, 0, false, 2 /* DUPLICATE_SAME_ACCESS */);
    }
}

static class TopWindows
{
    const int GW_OWNER = 4;
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80;

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    // For a window of another process GetWindowText reads the stored caption and sends no
    // message, so a hung emulator can't stall the poll.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, char[] text, int max);

    // Visible, unowned, non-tool windows with a title. The game window of RPCS3 or Ryujinx is a
    // window of its own next to the main one; dialogs (settings, logs) are owned and left out.
    public static List<(int Pid, string Title)> Titles(IReadOnlySet<int> pids)
    {
        var found = new List<(int, string)>();
        var buffer = new char[512];
        EnumProc proc = (hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out var pid);
                if (!pids.Contains((int)pid)) return true;
                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
                var n = GetWindowText(hwnd, buffer, buffer.Length);
                if (n > 0) found.Add(((int)pid, new string(buffer, 0, n)));
            }
            catch (Exception) { }
            return true;
        };
        EnumWindows(proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        return found;
    }
}

static class ProcessPaths
{
    const uint QueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    public static string? Get(int pid)
    {
        var h = OpenProcess(QueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero) return null;
        try { return Of(h); }
        finally { CloseHandle(h); }
    }

    // The full exe path of an open process handle.
    public static string? Of(IntPtr h)
    {
        var sb = new StringBuilder(1024);
        var size = sb.Capacity;
        return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
    }
}

static class Fullscreen
{
    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    // 2 = QUNS_BUSY, 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE, 7 = QUNS_APP
    public static bool IsBusy() => SHQueryUserNotificationState(out var s) == 0 && (s is 2 or 3 or 4 or 7);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr hWnd, int index);

    const int GWL_STYLE = -16;
    const int WS_CAPTION = 0x00C00000;

    // A window in front that covers its whole monitor without a title bar (a borderless game, a fullscreen video).
    // The desktop, the taskbar and a maximized window don't count.
    public static bool ForegroundCoversMonitor()
    {
        var w = GetForegroundWindow();
        if (w == IntPtr.Zero || !GetWindowRect(w, out var r)) return false;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(w, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        var mon = MonitorFromWindow(w, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref info)) return false;
        var m = info.rcMonitor;
        var covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        return covers && (GetWindowLong(w, GWL_STYLE) & WS_CAPTION) != WS_CAPTION;
    }
}
