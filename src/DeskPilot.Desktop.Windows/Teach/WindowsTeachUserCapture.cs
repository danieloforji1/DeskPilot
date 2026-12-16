using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;
using DeskPilot.Core.P6.Teach;

namespace DeskPilot.Desktop.Windows.Teach;

/// <summary>
/// Low-level mouse/keyboard hooks that record user demonstrations into <see cref="TeachSession"/>.
/// Only authorized processes; skips password fields and DeskPilot's own windows. UIA resolves click targets.
/// </summary>
public sealed class WindowsTeachUserCapture : ITeachUserCapture
{
    private const int WhMouseLl = 14;
    private const int WhKeyboardLl = 13;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int LlkhfInjected = 0x10;

    private readonly ConcurrentQueue<QueuedEvent> _queue = new();
    private readonly StringBuilder _typeBuffer = new();
    private readonly object _typeGate = new();

    private TeachSession? _session;
    private Dispatcher? _dispatcher;
    private DispatcherTimer? _drainTimer;
    private DispatcherTimer? _typeFlushTimer;
    private nint _mouseHook;
    private nint _keyboardHook;
    private HookProc? _mouseProc;
    private HookProc? _keyboardProc;
    private bool _disposed;
    private DateTime _lastClickUtc = DateTime.MinValue;
    private int _lastClickX, _lastClickY;

    public bool IsRunning => _mouseHook != 0 || _keyboardHook != 0;

    public void Bind(TeachSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public void Start()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(WindowsTeachUserCapture));
        _dispatcher ??= Dispatcher.CurrentDispatcher;
        EnsureTimers();
        if (IsRunning) return;

        _mouseProc = MouseHook;
        _keyboardProc = KeyboardHook;
        var module = Native.GetModuleHandle(null);
        _mouseHook = Native.SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        _keyboardHook = Native.SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        if (_mouseHook == 0 || _keyboardHook == 0)
        {
            Stop();
            throw new InvalidOperationException("Could not install Teach Mode input hooks (SetWindowsHookEx failed).");
        }
        _drainTimer!.Start();
        _typeFlushTimer!.Start();
    }

    public void Stop()
    {
        FlushTyping(force: true);
        _drainTimer?.Stop();
        _typeFlushTimer?.Stop();
        if (_mouseHook != 0)
        {
            Native.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
        }
        if (_keyboardHook != 0)
        {
            Native.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = 0;
        }
        while (_queue.TryDequeue(out _)) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _drainTimer?.Stop();
        _typeFlushTimer?.Stop();
        _drainTimer = null;
        _typeFlushTimer = null;
    }

    private void EnsureTimers()
    {
        if (_dispatcher == null) return;
        if (_drainTimer == null)
        {
            _drainTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(50),
            };
            _drainTimer.Tick += (_, _) => DrainQueue();
        }
        if (_typeFlushTimer == null)
        {
            _typeFlushTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(700),
            };
            _typeFlushTimer.Tick += (_, _) => FlushTyping(force: false);
        }
    }

    private nint MouseHook(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _session?.IsRecording == true)
        {
            var msg = (int)wParam;
            if (msg is WmLButtonUp or WmRButtonUp)
            {
                var data = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                if ((data.Flags & LlkhfInjected) == 0)
                {
                    _queue.Enqueue(new QueuedEvent(
                        QueuedKind.Click,
                        data.Point.X,
                        data.Point.Y,
                        msg == WmRButtonUp ? "right" : "left",
                        null,
                        false));
                }
            }
        }
        return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private nint KeyboardHook(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _session?.IsRecording == true)
        {
            var msg = (int)wParam;
            if (msg is WmKeyDown or WmSysKeyDown)
            {
                var data = Marshal.PtrToStructure<KbdllHookStruct>(lParam);
                if ((data.Flags & LlkhfInjected) == 0)
                {
                    _queue.Enqueue(new QueuedEvent(
                        QueuedKind.Key,
                        0, 0, null,
                        data.VkCode,
                        (Native.GetKeyState(0x10) & 0x8000) != 0)); // VK_SHIFT
                }
            }
        }
        return Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private void DrainQueue()
    {
        var session = _session;
        if (session == null || !session.IsRecording) return;

        while (_queue.TryDequeue(out var ev))
        {
            if (ev.Kind == QueuedKind.Click)
                HandleClick(session, ev);
            else
                HandleKey(session, ev);
        }
    }

    private void HandleClick(TeachSession session, QueuedEvent ev)
    {
        FlushTyping(force: true);

        // Debounce identical rapid ups (rare double delivery).
        var now = DateTime.UtcNow;
        if ((now - _lastClickUtc).TotalMilliseconds < 40 && ev.X == _lastClickX && ev.Y == _lastClickY)
            return;
        _lastClickUtc = now;
        _lastClickX = ev.X;
        _lastClickY = ev.Y;

        if (!TryResolveTarget(ev.X, ev.Y, out var process, out var password, out var elementName, out var controlType))
            return;
        if (string.Equals(process, "DeskPilot", StringComparison.OrdinalIgnoreCase))
            return;
        if (!session.IsAuthorizedProcess(process))
            return;
        if (password)
            return;

        var button = ev.Button ?? "left";
        var desc = !string.IsNullOrWhiteSpace(elementName)
            ? $"click {button} '{elementName}' ({controlType})"
            : $"click {button} at {ev.X},{ev.Y}";
        var args = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["x"] = ev.X.ToString(),
            ["y"] = ev.Y.ToString(),
            ["button"] = button,
            ["clicks"] = "1",
        };
        if (!string.IsNullOrWhiteSpace(elementName))
            args["element"] = Truncate(elementName!, 80);

        session.TryRecordUserAction(
            op: "ui_click",
            description: desc,
            args: args,
            processName: process,
            untested: true,
            passwordContext: false,
            elementName: elementName);
    }

    private void HandleKey(TeachSession session, QueuedEvent ev)
    {
        if (!TryGetForegroundProcess(out var process, out var password))
            return;
        if (string.Equals(process, "DeskPilot", StringComparison.OrdinalIgnoreCase))
            return;
        if (!session.IsAuthorizedProcess(process))
            return;
        if (password)
        {
            lock (_typeGate) _typeBuffer.Clear();
            return;
        }

        var vk = ev.VkCode ?? 0;
        var shift = ev.Shift;

        // Modifiers alone are ignored; combos with Ctrl/Alt flush as keyboard.
        bool ctrl = (Native.GetKeyState(0x11) & 0x8000) != 0;
        bool alt = (Native.GetKeyState(0x12) & 0x8000) != 0;

        if (ctrl || alt)
        {
            FlushTyping(force: true);
            var combo = FormatCombo(ctrl, alt, shift, vk);
            if (combo == null) return;
            // Ctrl+Z / Ctrl+Y: undo last captured step instead of baking the mistake + undo into the skill.
            if (combo is "ctrl+z" or "ctrl+shift+z" or "ctrl+y")
            {
                session.TryUndoLastStep();
                return;
            }
            session.TryRecordUserAction(
                "keyboard",
                $"press {combo}",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["keys"] = combo },
                process,
                untested: false,
                passwordContext: false);
            return;
        }

        if (vk == 0x08) // Backspace
        {
            lock (_typeGate)
            {
                if (_typeBuffer.Length > 0)
                {
                    _typeBuffer.Length--;
                    return;
                }
            }
            session.TryRecordUserAction(
                "keyboard",
                "press Backspace",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["keys"] = "backspace" },
                process);
            return;
        }

        if (vk is 0x0D) // Enter
        {
            FlushTyping(force: true);
            session.TryRecordUserAction(
                "keyboard",
                "press Enter",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["keys"] = "enter" },
                process);
            return;
        }

        if (vk is 0x09) // Tab
        {
            FlushTyping(force: true);
            session.TryRecordUserAction(
                "keyboard",
                "press Tab",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["keys"] = "tab" },
                process);
            return;
        }

        if (vk is 0x1B) // Escape
        {
            FlushTyping(force: true);
            session.TryRecordUserAction(
                "keyboard",
                "press Escape",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["keys"] = "escape" },
                process);
            return;
        }

        var ch = VkToChar(vk, shift);
        if (ch != null)
        {
            lock (_typeGate) _typeBuffer.Append(ch);
        }
    }

    private void FlushTyping(bool force)
    {
        string text;
        lock (_typeGate)
        {
            if (_typeBuffer.Length == 0) return;
            if (!force && _typeBuffer.Length < 1) return;
            text = _typeBuffer.ToString();
            _typeBuffer.Clear();
        }

        var session = _session;
        if (session == null || !session.IsRecording) return;
        if (!TryGetForegroundProcess(out var process, out var password)) return;
        if (password || !session.IsAuthorizedProcess(process)) return;
        if (string.Equals(process, "DeskPilot", StringComparison.OrdinalIgnoreCase)) return;

        session.TryRecordUserAction(
            "ui_type",
            $"type '{Truncate(text, 40)}'",
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["text"] = Truncate(text, 200) },
            process,
            untested: false,
            passwordContext: false);
    }

    private static bool TryResolveTarget(
        int x, int y,
        out string processName,
        out bool password,
        out string? elementName,
        out string? controlType)
    {
        processName = "";
        password = false;
        elementName = null;
        controlType = null;
        try
        {
            var hwnd = Native.WindowFromPoint(new Point { X = x, Y = y });
            if (hwnd == 0) return false;
            var root = Native.GetAncestor(hwnd, Native.GaRoot);
            if (root == 0) root = hwnd;
            Native.GetWindowThreadProcessId(root, out var pid);
            if (pid == 0 || (int)pid == Environment.ProcessId) return false;
            processName = ProcessNameFromPid(pid);
            if (processName.Length == 0) return false;

            try
            {
                using var dpi = DpiScope.PerMonitorV2();
                var el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (el != null)
                {
                    password = (bool)el.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty);
                    var name = el.Current.Name;
                    if (!string.IsNullOrWhiteSpace(name)) elementName = name.Trim();
                    controlType = el.Current.ControlType?.ProgrammaticName?.Replace("ControlType.", "");
                    var namedPassword = (elementName ?? "").Contains("password", StringComparison.OrdinalIgnoreCase)
                        || (controlType ?? "").Equals("Edit", StringComparison.OrdinalIgnoreCase)
                           && (elementName ?? "").Contains("pwd", StringComparison.OrdinalIgnoreCase);
                    if (namedPassword) password = true;
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            catch (InvalidOperationException) { }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetForegroundProcess(out string processName, out bool password)
    {
        processName = "";
        password = false;
        try
        {
            var hwnd = Native.GetForegroundWindow();
            if (hwnd == 0) return false;
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || (int)pid == Environment.ProcessId) return false;
            processName = ProcessNameFromPid(pid);
            if (processName.Length == 0) return false;
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused != null)
                {
                    password = (bool)focused.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty);
                    var name = focused.Current.Name ?? "";
                    if (name.Contains("password", StringComparison.OrdinalIgnoreCase)) password = true;
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ProcessNameFromPid(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return StripExe(p.ProcessName);
        }
        catch
        {
            return "";
        }
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static string? FormatCombo(bool ctrl, bool alt, bool shift, int vk)
    {
        var key = VkName(vk);
        if (key == null) return null;
        var parts = new List<string>();
        if (ctrl) parts.Add("ctrl");
        if (alt) parts.Add("alt");
        if (shift) parts.Add("shift");
        parts.Add(key);
        return string.Join("+", parts);
    }

    private static string? VkName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString().ToLowerInvariant(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString().ToLowerInvariant(),
        0x09 => "tab",
        0x0D => "enter",
        0x1B => "escape",
        0x20 => "space",
        0x08 => "backspace",
        0x2E => "delete",
        0x25 => "left",
        0x26 => "up",
        0x27 => "right",
        0x28 => "down",
        0x70 => "f1",
        0x71 => "f2",
        0x72 => "f3",
        0x73 => "f4",
        0x74 => "f5",
        0x75 => "f6",
        0x76 => "f7",
        0x77 => "f8",
        0x78 => "f9",
        0x79 => "f10",
        0x7A => "f11",
        0x7B => "f12",
        _ => null,
    };

    private static string? VkToChar(int vk, bool shift)
    {
        if (vk is >= 0x30 and <= 0x39 && !shift) return ((char)vk).ToString();
        if (vk is >= 0x41 and <= 0x5A)
            return shift ? ((char)vk).ToString() : ((char)(vk + 32)).ToString();
        if (vk == 0x20) return " ";
        // Common shifted digits / punctuation omitted for brevity — MapVirtualKey for fuller map:
        var mapped = Native.MapVirtualKey((uint)vk, 2);
        if (mapped == 0) return null;
        var ch = (char)(mapped & 0xFFFF);
        if (char.IsControl(ch)) return null;
        return shift ? char.ToUpperInvariant(ch).ToString() : ch.ToString();
    }

    private enum QueuedKind { Click, Key }

    private readonly record struct QueuedEvent(
        QueuedKind Kind,
        int X,
        int Y,
        string? Button,
        int? VkCode,
        bool Shift);

    private delegate nint HookProc(int nCode, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public Point Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdllHookStruct
    {
        public int VkCode;
        public int ScanCode;
        public int Flags;
        public int Time;
        public nint DwExtraInfo;
    }

    private static class Native
    {
        public const uint GaRoot = 2;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern nint SetWindowsHookEx(int idHook, HookProc lpfn, nint hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(nint hhk);

        [DllImport("user32.dll")]
        public static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern nint GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        public static extern nint WindowFromPoint(Point point);

        [DllImport("user32.dll")]
        public static extern nint GetAncestor(nint hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern nint GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);
    }
}
