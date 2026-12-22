using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Accessibility;
using Toolbox.Core.Redaction;

namespace Toolbox.Core.Steps;

/// <param name="Click">"left", "right" or "double".</param>
/// <param name="Role">Number Windows gives to the kind of element: 43 is a button.</param>
/// <param name="X">Where the click was, in parts of the picture.</param>
public sealed record Step(int Id, string Click, string? Element, int Role, string Window, DateTime Time, double X, double Y, int Width, int Height);

/// <summary>
/// Takes a picture of the window at every click. Keys are not watched at all, so typed text and passwords are never
/// recorded; what is visible in the window is. Clicks in Mihenk itself are left out. Everything stays in memory.
/// </summary>
public sealed class StepRecorder : IDisposable
{
    public const int MaxSteps = 200;
    private readonly Action<Step> _added;
    private readonly ConcurrentDictionary<int, byte[]> _pictures = new();
    private readonly List<Step> _steps = [];
    private readonly Thread _thread;
    private readonly HookProc _proc;
    private uint _threadId;
    private int _next;
    private (long Tick, Point At) _last;

    public StepRecorder(Action<Step> added)
    {
        _added = added;
        _proc = OnMouse; // kept in a field: Windows holds only a pointer to it
        using var ready = new ManualResetEventSlim();
        var error = 0;
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            var hook = SetWindowsHookEx(14, _proc, GetModuleHandle(null), 0); // WH_MOUSE_LL
            if (hook == IntPtr.Zero) error = Marshal.GetLastWin32Error();
            ready.Set();
            if (hook == IntPtr.Zero) return;
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "steps" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        if (error != 0) throw new System.ComponentModel.Win32Exception(error);
    }

    public IReadOnlyList<Step> Steps { get { lock (_steps) return [.. _steps]; } }
    public byte[]? Picture(int id) => _pictures.GetValueOrDefault(id);
    /// <summary>Ends the recording and keeps the pictures.</summary>
    public void Stop() { if (_thread.IsAlive) { PostThreadMessage(_threadId, 0x12, 0, 0); _thread.Join(3000); } }
    public void Dispose() { Stop(); _pictures.Clear(); }

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message is 0x201 or 0x204)
            try { Clicked(new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4)), message == 0x204); }
            catch (Exception e) when (e is ExternalException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // a locked screen cannot be copied; the click must still arrive
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private void Clicked(Point at, bool right)
    {
        var window = GetAncestor(WindowFromPoint(at), 2);
        GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId) return;

        var (tick, before) = _last;
        _last = (Environment.TickCount64, at);
        if (!right && _last.Tick - tick < System.Windows.Forms.SystemInformation.DoubleClickTime && Math.Abs(at.X - before.X) < 6 && Math.Abs(at.Y - before.Y) < 6)
        {
            Step? again = null;
            lock (_steps) if (_steps.Count > 0 && _steps[^1].Click != "right") again = _steps[^1] = _steps[^1] with { Click = "double" };
            if (again is not null) { _added(again); return; }
        }
        if (_next >= MaxSteps) return;

        var element = Task.Run(() => Element(at)); // the program may be slow to answer; the picture must not wait
        var area = Area(window);
        if (area.Width < 1 || area.Height < 1) return;
        var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        var id = Interlocked.Increment(ref _next);
        var (name, role) = element.Wait(120) ? element.Result : (null, 0);
        var step = new Step(id, right ? "right" : "left", name, role, Title(window), DateTime.Now, (at.X - area.X + .5) / area.Width, (at.Y - area.Y + .5) / area.Height, area.Width, area.Height);
        lock (_steps) _steps.Add(step);
        Task.Run(() => { using (picture) _pictures[id] = Pictures.Png(picture); _added(step); });
    }

    /// <summary>The clicked window; for a small one such as a menu, together with the window it belongs to.</summary>
    private static Rectangle Area(IntPtr window)
    {
        var area = Bounds(window);
        if (area.Width < 500 || area.Height < 350) { var active = Bounds(GetForegroundWindow()); if (!active.IsEmpty) area = area.IsEmpty ? active : Rectangle.Union(area, active); }
        return Rectangle.Intersect(area, System.Windows.Forms.SystemInformation.VirtualScreen);
    }

    private static Rectangle Bounds(IntPtr window) => window != IntPtr.Zero && DwmGetWindowAttribute(window, 9, out var r, 16) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;

    private static string Title(IntPtr window)
    {
        var text = new char[256];
        var n = GetWindowText(window, text, text.Length);
        return new string(text, 0, Math.Max(0, n));
    }

    private static (string? Name, int Role) Element(Point at)
    {
        try
        {
            if (AccessibleObjectFromPoint(at, out var found, out var child) != 0 || found is null) return (null, 0);
            var name = found.get_accName(child)?.Trim();
            var role = found.get_accRole(child) is int r ? r : 0;
            return (string.IsNullOrEmpty(name) ? null : name.Length > 80 ? name[..80] + "…" : name, role);
        }
        catch (Exception e) when (e is COMException or NotImplementedException or ArgumentException or InvalidCastException or UnauthorizedAccessException) { return (null, 0); }
    }

    /// <summary>The picture of a step with a ring around the click and the chosen parts covered.</summary>
    public static byte[] Finish(byte[] picture, double x, double y, IEnumerable<Box> cover)
    {
        using var from = new MemoryStream(picture);
        using var image = new Bitmap(from);
        using (var g = Graphics.FromImage(image))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float radius = Math.Clamp(image.Width / 60f, 14, 26), cx = (float)(x * image.Width), cy = (float)(y * image.Height);
            using var white = new Pen(Color.White, 7);
            using var ring = new Pen(Color.FromArgb(214, 60, 48), 4);
            g.DrawEllipse(white, cx - radius, cy - radius, 2 * radius, 2 * radius);
            g.DrawEllipse(ring, cx - radius, cy - radius, 2 * radius, 2 * radius);
        }
        Pictures.Cover(image, cover);
        return Pictures.Png(image);
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint Id; public nint W, L; public uint Time; public Point At; public uint Extra; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, nint w, nint l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point at);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, [Out] char[] text, int max);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromPoint(Point at, [MarshalAs(UnmanagedType.Interface)] out IAccessible? found, [MarshalAs(UnmanagedType.Struct)] out object child);
}
