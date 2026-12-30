using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static MaksymShostak.OniModPipeline.RetailPlayer.WorkshopWindowLifetime;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Windows-only guard for one held scene. The caller retains the authenticated Process, links Lost to the
/// recorder, checks RequireCurrent at launch and acceptance, then disposes before requesting player exit.
/// </summary>
internal sealed class WorkshopMediaWindow : IDisposable
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2);
    private const uint CheckMessage = 0x8001; // private thread queue, WM_APP + 1
    private readonly Thread worker;
    private readonly WorkshopWindowLifetime lifetime;
    private readonly Peer player;
    private readonly object gate = new();
    private volatile TaskCompletionSource<Client>? pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private uint thread;
    private Exception? failure;
    private bool detachFailed;
    private bool disposed;

    internal ulong Handle { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal CancellationToken Lost { get; }
    internal string? LossReason => lifetime.LossReason ?? Volatile.Read(ref failure)?.GetType().Name;

    /// <summary>Carry the first refusal across constructor cleanup and out of the permit gate.</summary>
    internal sealed class BindingDiagnostic
    {
        internal string? Reason { get; set; }
        private string? ambiguity;

        internal readonly record struct Metadata(string? ClassName, uint? Style, uint? ExtendedStyle, Rect? Frame)
        {
            internal string Describe()
            {
                static string Flag(uint? value, uint mask) =>
                    value is uint bits ? ((bits & mask) != 0).ToString() : "unknown";
                var token = ClassName is { Length: > 0 and <= 60 } name &&
                    name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-') ? name : "unknown";
                return $"class={token} tool={Flag(ExtendedStyle, 0x80)} noactivate={Flag(ExtendedStyle, 0x08000000)} " +
                    $"popup={Flag(Style, 0x80000000)}";
            }
        }

        internal void DescribeAmbiguity(bool first, Client a, Client b, Func<Client, Metadata> inspect)
        {
            static string Describe(Client c) =>
                $"{c.Width}x{c.Height} enabled={c.Enabled} minimized={c.Minimized} cloaked={c.Cloaked} owned={c.Owned}";
            // Enumeration stops at two. Never include a title, handle or process/thread identifier.
            ambiguity = $" scan={(first ? "first" : "confirm")} visible>=2 [{Describe(a)}] [{Describe(b)}]";
            try
            {
                var left = inspect(a);
                var right = inspect(b);
                string overlap = "unknown";
                if (left.Frame is Rect x && right.Frame is Rect y)
                    overlap = (Math.Max(x.Left, y.Left) < Math.Min(x.Right, y.Right) &&
                        Math.Max(x.Top, y.Top) < Math.Min(x.Bottom, y.Bottom)).ToString();
                ambiguity += $" [{left.Describe()}] [{right.Describe()}] sameThread={a.ThreadId == b.ThreadId} frameOverlap={overlap}";
            }
            catch { /* Optional evidence must never replace the original refusal. */ }
        }

        internal void Capture(WorkshopWindowLifetime observer) =>
            Reason = observer.LossReason ?? Reason ?? "window-observer";

        internal static WorkshopMediaWindow Bind(Func<BindingDiagnostic, WorkshopMediaWindow> bind, Action<string>? report)
        {
            var diagnostic = new BindingDiagnostic();
            try { return bind(diagnostic); }
            catch when (report != null && diagnostic.Reason != null)
            {
                var detail = diagnostic.Reason == "window-ambiguous" ? diagnostic.ambiguity : null;
                try { report($"Workshop window binding failed ({diagnostic.Reason}){detail}."); }
                catch { /* Preserve the binding failure. */ }
                throw;
            }
        }
    }

    /// <summary>Bind only after hooks, queue round trip and a second matching snapshot. Never owns the caller's Process.</summary>
    internal WorkshopMediaWindow(Process authenticatedPlayer, bool proofOfConcept, BindingDiagnostic diagnostic)
    {
        diagnostic.Reason = "window-platform";
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var host = Process.GetCurrentProcess();
        diagnostic.Reason = "desktop-visibility";
        WorkshopDesktop.RequireVisible(host.SessionId);
        diagnostic.Reason = "player-identity";
        if (authenticatedPlayer.Id <= 0 || authenticatedPlayer.Id == host.Id ||
            authenticatedPlayer.SessionId != host.SessionId || authenticatedPlayer.HasExited)
            throw new InvalidDataException("A live authenticated player in this session is required.");

        player = new((uint)authenticatedPlayer.Id, authenticatedPlayer.StartTime.ToUniversalTime().ToFileTimeUtc(),
            (uint)host.SessionId);
        if (ReadPeer(authenticatedPlayer.SafeHandle, player.ProcessId) != player)
            throw new InvalidDataException("Authenticated process handle does not match the player.");
        diagnostic.Reason = "window-observer";
        lifetime = new(player, proofOfConcept);
        Lost = lifetime.Lost;
        worker = new Thread(() => ObservePlayer(proofOfConcept ? diagnostic : null))
            { IsBackground = true, Name = "Workshop window observer" };
        var ready = pending!;
        try
        {
            worker.Start();
            var client = AwaitCheck(ready);
            diagnostic.Reason = "player-identity";
            if (authenticatedPlayer.HasExited) throw new InvalidDataException("The authenticated player exited.");
            Handle = (ulong)(nuint)client.Handle;
            Width = client.Width;
            Height = client.Height;
        }
        catch
        {
            diagnostic.Capture(lifetime);
            Dispose();
            throw;
        }
    }

    /// <summary>Synchronize with the observer at capture boundaries. A timeout or mismatch permanently ends the take.</summary>
    internal void RequireCurrent()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Lost.ThrowIfCancellationRequested();
            var check = new TaskCompletionSource<Client>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = check;
            if (!PostThreadMessageW(thread, CheckMessage, 0, 0))
            {
                var error = new Win32Exception();
                lifetime.Invalidate("window-check-post");
                throw error;
            }
            AwaitCheck(check);
        }
    }

    private Client AwaitCheck(TaskCompletionSource<Client> check)
    {
        try
        {
            var client = check.Task.WaitAsync(Deadline, Lost).GetAwaiter().GetResult();
            Lost.ThrowIfCancellationRequested();
            return client;
        }
        catch (Exception error)
        {
            lifetime.Invalidate(error is TimeoutException ? "window-check-timeout" : null);
            throw new InvalidDataException("Player window observation failed.", Volatile.Read(ref failure) ?? error);
        }
    }

    /// <summary>Own every hook and the pinned process handle on the same thread for their complete lifetime.</summary>
    private void ObservePlayer(BindingDiagnostic? diagnostic)
    {
        var hooks = new List<nint>(5);
        WinEvent callback = OnEvent;
        void Listen(uint first, uint last)
        {
            // Zero module and WINEVENT_OUTOFCONTEXT keep all code here. PID is checked before thread creation.
            nint hook = SetWinEventHook(first, last, 0, callback, player.ProcessId, 0, 0);
            if (hook == 0) throw new Win32Exception();
            hooks.Add(hook);
        }

        try
        {
            using var process = OpenProcess(0x00101000, false, player.ProcessId); // SYNCHRONIZE | QUERY_LIMITED_INFORMATION
            if (process.IsInvalid) throw new Win32Exception();
            if (ReadPeer(process, player.ProcessId) != player) throw new InvalidDataException("Player identity changed.");
            thread = GetCurrentThreadId();
            PeekMessageW(out _, 0, 0, 0, 0);
            Listen(0x8000, 0x8003); // window create, destroy, show and hide
            Listen(0x8017, 0x8017); // cloaked
            Listen(0x0010, 0x0010); // dialog start
            Listen(0x0016, 0x0016); // minimize start
            Listen(0x800B, 0x800B); // location change

            Check(process, diagnostic);
            if (!PostThreadMessageW(thread, CheckMessage, 0, 0)) throw new Win32Exception();
            long nextScan = Environment.TickCount64 + 200;
            while (!Lost.IsCancellationRequested)
            {
                // A finite batch keeps exit and periodic validation responsive under heavy event traffic.
                bool requested = false;
                for (int i = 0; i < 64 && PeekMessageW(out var message, 0, 0, 0, 1); i++)
                {
                    if (message.Code == 0x0012) throw new InvalidDataException("Window observer stopped.");
                    requested |= message.Code == CheckMessage && message.Window == 0;
                }
                if (requested || rescan || Environment.TickCount64 >= nextScan)
                {
                    rescan = false;
                    var client = Check(process, diagnostic);
                    if (requested) pending?.TrySetResult(client);
                    if (requested) diagnostic = null;
                    nextScan = Environment.TickCount64 + 200;
                }
                // Wait on process termination as well as messages. The using scope keeps this handle alive.
                nint handle = process.DangerousGetHandle();
                uint result = MsgWaitForMultipleObjectsEx(1, ref handle, 200, 0x04FF, 4);
                GC.KeepAlive(process);
                if (result == 0) throw new InvalidDataException("Player exited during the take.");
                if (result != 1 && result != 258) throw new Win32Exception();
            }
        }
        catch (Exception error) { Volatile.Write(ref failure, error); }
        finally
        {
            lifetime.Invalidate(checkingDesktop ? "desktop-visibility" : null);
            foreach (var hook in hooks)
                if (!UnhookWinEvent(hook)) detachFailed = true;
            GC.KeepAlive(callback);
        }
    }

    private bool rescan;
    private bool checkingDesktop;
    private nint selected;

    /// <summary>Process only whole-window notifications, never letting exceptions cross a native callback.</summary>
    private void OnEvent(nint hook, uint code, nint hwnd, int obj, int child, uint source, uint timestamp)
    {
        try
        {
            lifetime.OnEvent(code, hwnd, obj, child);
            if (obj != 0 || child != 0 || hwnd == 0) return;
            if (code == 0x8002 && hwnd != selected && (GetAncestor(hwnd, 2) is var root && (root == 0 || root == hwnd)))
                lifetime.Invalidate("other-top-level-show");
            if (code == 0x800B && hwnd == selected) rescan = true;
        }
        catch (Exception error)
        {
            Volatile.Write(ref failure, error);
            lifetime.Invalidate();
        }
    }

    /// <summary>Read the kernel creation time from the pinned live process and compare its session on each scan.</summary>
    internal static Peer ReadPeer(SafeProcessHandle process, uint expectedPid)
    {
        if (GetProcessId(process) != expectedPid ||
            !GetProcessTimes(process, out long started, out _, out _, out _) ||
            !ProcessIdToSessionId(expectedPid, out uint session)) throw new Win32Exception();
        if (WaitForSingleObject(process, 0) != 258) throw new InvalidDataException("Player no longer live.");
        return new(expectedPid, started, session);
    }

    /// <summary>EnumWindows supplies top-level windows. Ignore foreign PIDs before inspecting any window state.</summary>
    private Client Check(SafeProcessHandle process, BindingDiagnostic? diagnostic)
    {
        var visible = new List<Client>(2);
        Exception? error = null;
        bool Visit(nint hwnd, nint unused)
        {
            try
            {
                uint tid = GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != player.ProcessId || !IsWindowVisible(hwnd)) return true;
                if (tid == 0 || GetAncestor(hwnd, 2) != hwnd ||
                    DwmGetWindowAttribute(hwnd, 14, out int cloak, sizeof(int)) != 0)
                    throw new InvalidDataException("Cannot verify the player window.");
                var rect = ClientPixels(hwnd);
                visible.Add(new(hwnd, pid, tid, rect.Right, rect.Bottom, IsWindowEnabled(hwnd),
                    IsIconic(hwnd), cloak != 0, GetWindow(hwnd, 4) != 0));
                if (GetWindowThreadProcessId(hwnd, out uint owner) != tid || owner != pid || !IsWindowVisible(hwnd))
                    throw new InvalidDataException("Player window changed during inspection.");
                return visible.Count < 2;
            }
            catch (Exception exception) { error = exception; return false; }
        }

        if (!EnumWindows(Visit, 0) && visible.Count < 2)
            throw new InvalidDataException("Cannot enumerate player windows.", error);
        // A visible HWND can survive a disconnect. Recheck before acknowledging any requested or periodic scan.
        checkingDesktop = true;
        WorkshopDesktop.RequireVisible(checked((int)player.Session));
        checkingDesktop = false;
        var peer = ReadPeer(process, player.ProcessId);
        if (visible.Count == 2 && peer == player && !Lost.IsCancellationRequested)
            diagnostic?.DescribeAmbiguity(selected == 0, visible[0], visible[1], InspectAmbiguousWindow);
        var client = lifetime.Observe(peer, visible);
        selected = client.Handle;
        return client;
    }

    private static BindingDiagnostic.Metadata InspectAmbiguousWindow(Client client)
    {
        nint hwnd = client.Handle;
        bool Matches() => GetWindowThreadProcessId(hwnd, out uint pid) == client.ThreadId && pid == client.ProcessId;
        if (!Matches()) return default;
        var buffer = new char[62]; // One extra character distinguishes truncation from a valid 60-character token.
        int length = GetClassNameW(hwnd, buffer, buffer.Length);
        uint? Style(int index)
        {
            uint value = GetWindowLongW(hwnd, index);
            return value == 0 && Marshal.GetLastPInvokeError() != 0 ? null : value;
        }
        var style = Style(-16);
        var extended = Style(-20);
        // DWMWA_EXTENDED_FRAME_BOUNDS is in physical screen pixels. Report only intersection.
        bool measured = !client.Minimized && !client.Cloaked;
        Rect frame = default;
        if (measured) measured = ReadFrame(hwnd, 9, out frame, Marshal.SizeOf<Rect>()) == 0 &&
            frame.Left < frame.Right && frame.Top < frame.Bottom;
        return Matches() ? new(new string(buffer, 0, length), style, extended, measured ? frame : null) : default;
    }

    /// <summary>Restrict per-monitor V2 awareness to the native client measurement on this dedicated thread.</summary>
    private static Rect ClientPixels(nint hwnd)
    {
        nint previous = SetThreadDpiAwarenessContext(-4);
        if (previous == 0) throw new Win32Exception();
        try
        {
            if (!GetClientRect(hwnd, out var rect)) throw new Win32Exception();
            return rect;
        }
        finally
        {
            if (SetThreadDpiAwarenessContext(previous) == 0) throw new Win32Exception();
        }
    }

    /// <summary>End observation, join the hook owner and report incomplete cleanup instead of assuming success.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            lifetime.Invalidate();
            if (worker.IsAlive && !worker.Join(Deadline))
                throw new TimeoutException("Player window observer did not stop.");
            disposed = true;
        }
        lifetime.Dispose();
        if (detachFailed) throw new InvalidOperationException("Failed to remove a player window event hook.");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Code;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
    private delegate bool Visitor(nint hwnd, nint parameter);
    private delegate void WinEvent(nint hook, uint code, nint hwnd, int obj, int child, uint source, uint time);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetProcessId(SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint timeout);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint thread, uint code, nuint w, nint l);
    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out Message message, nint hwnd, uint first, uint last, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, ref nint handle, uint timeout, uint wake, uint flags);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Visitor visitor, nint parameter);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint hwnd, [Out] char[] buffer, int capacity);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowLongW(nint hwnd, int index);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int ReadFrame(nint hwnd, uint attribute, out Rect frame, int bytes);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint kind);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint kind);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out int value, int bytes);
}
