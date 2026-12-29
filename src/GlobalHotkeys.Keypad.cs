using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace PaperTodo;

internal static partial class GlobalHotkeyBroker
{
    // With NumLock off, or Shift overriding NumLock, the keypad produces navigation VKs.
    // RegisterHotKey cannot distinguish those from dedicated Home/End/arrows. Route only
    // the non-extended keypad scans, and only while an edge sequence needs them.
    private static volatile KeypadListener? _keypad;

    private static bool NeedsKeypadNavigation(ShortcutGesture gesture, string id) =>
        gesture.Key is >= Key.NumPad0 and <= Key.NumPad9 &&
        GlobalShortcutCatalog.Find(id)?.IsEdgeCapsule == true;

    private static bool EnsureKeypadListener()
    {
        if (_keypad != null) return true;
        var listener = new KeypadListener(Source.Handle);
        if (!listener.Start()) return false;
        _keypad = listener;
        return true;
    }

    private static void RefreshKeypadRoutes()
    {
        if (_keypad is not { } listener) return;
        // Publish a complete snapshot. The callback never touches UI-owned maps or windows.
        var routes = new Dictionary<ShortcutGesture, int>();
        foreach (var binding in NativeByGesture.Values)
            if (binding.Committed && Owners.ContainsKey(binding.OwnerId) &&
                NeedsKeypadNavigation(binding.Gesture, binding.CommandId))
                routes.Add(binding.Gesture, binding.NativeId);

        listener.Routes = routes;
        if (routes.Count != 0) return;
        _keypad = null;
        listener.Stop();
    }

    internal static int KeypadDigit(int scan, bool extended) => extended ? -1 : scan switch
    {
        0x52 => 0,
        >= 0x4F and <= 0x51 => scan - 0x4F + 1,
        >= 0x4B and <= 0x4D => scan - 0x4B + 4,
        >= 0x47 and <= 0x49 => scan - 0x47 + 7,
        _ => -1
    };

    private static ModifierKeys CurrentModifiers(bool simulatedShiftUp)
    {
        var modifiers = ModifierKeys.None;
        if (WindowNative.IsControlKeyDown) modifiers |= ModifierKeys.Control;
        if (WindowNative.IsVirtualKeyDown(0x12)) modifiers |= ModifierKeys.Alt;
        if (WindowNative.IsVirtualKeyDown(0x10) || simulatedShiftUp) modifiers |= ModifierKeys.Shift;
        if (WindowNative.IsVirtualKeyDown(0x5B) || WindowNative.IsVirtualKeyDown(0x5C)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    internal static bool IsChordDown(ShortcutGesture gesture)
    {
        var (held, simulatedShiftUp) = _keypad?.HeldState(gesture.Key) ?? default;
        if ((CurrentModifiers(simulatedShiftUp) & gesture.Modifiers) != gesture.Modifiers) return false;
        return held || WindowNative.IsVirtualKeyDown(KeyInterop.VirtualKeyFromKey(gesture.Key));
    }

    internal sealed class KeypadListener(IntPtr hwnd)
    {
        public volatile Dictionary<ShortcutGesture, int> Routes = new();
        public volatile int HeldDigits;
        private volatile bool _simulatedShiftUp;
        private int _downDigits;
        private uint _lastKeypadDown;
        private Dispatcher? _dispatcher;

        // Only a navigation key consumed by this hook needs the temporary Shift correction.
        public (bool Held, bool SimulatedShiftUp) HeldState(Key key) =>
            key is >= Key.NumPad0 and <= Key.NumPad9 && (HeldDigits & (1 << (key - Key.NumPad0))) != 0
                ? (true, _simulatedShiftUp) : default;

        public bool Start()
        {
            // WH_KEYBOARD_LL is called on its installing thread. Keep its message pump
            // independent of layout, saving and preview creation on the UI thread.
            var ready = new TaskCompletionSource<Dispatcher?>();
            var thread = new Thread(() =>
            {
                const int WhKeyboardLl = 13;
                var dispatcher = Dispatcher.CurrentDispatcher;
                KeypadProc callback = OnKeypadNavigation;
                var hook = SetWindowsHookEx(WhKeyboardLl, callback, GetModuleHandle(null), 0);
                ready.SetResult(hook == IntPtr.Zero ? null : dispatcher);
                if (hook == IntPtr.Zero) return;
                // A secure desktop can receive the key-up instead. Out-of-context
                // desktop events run on this same message thread.
                const uint DesktopSwitch = 0x0020;
                DesktopProc switched = (_, _, _, _, _, _, _) => ResetKeys();
                var desktopHook = SetWinEventHook(DesktopSwitch, DesktopSwitch, IntPtr.Zero, switched, 0, 0, 0);
                try { Dispatcher.Run(); }
                finally
                {
                    if (desktopHook != IntPtr.Zero) UnhookWinEvent(desktopHook);
                    GC.KeepAlive(switched);
                    UnhookWindowsHookEx(hook);
                    GC.KeepAlive(callback);
                }
            }) { IsBackground = true, Name = "PaperTodo.Keypad" };
            thread.Start();
            _dispatcher = ready.Task.GetAwaiter().GetResult();
            return _dispatcher != null;
        }

        public void Stop() => _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);

        internal void ResetKeys()
        {
            HeldDigits = _downDigits = 0;
            _simulatedShiftUp = false;
        }

        // Track physical digits even when another app receives the navigation event.
        internal (int Digit, bool FirstDown) TrackKey(int vk, int scan, bool extended, bool released, uint time = 0)
        {
            var digit = KeypadDigit(scan, extended);
            var shift = vk is 0xA0 or 0xA1;
            var simulatedUp = shift && released && (scan & 0x200) != 0;
            if (simulatedUp || (digit >= 0 && !released))
            {
                // A hook can miss a release. No modifiers alone isn't proof: the digit
                // can still repeat. Allow the longest standard repeat delay (~1 s) plus
                // slack, and reset before applying a fresh synthetic Shift-up.
                if (unchecked(time - _lastKeypadDown) > 1500) ResetKeys();
                _lastKeypadDown = time;
            }
            if (shift) _simulatedShiftUp = simulatedUp;
            if (digit < 0) return (digit, false);
            var mask = 1 << digit;
            var firstDown = !released && (_downDigits & mask) == 0;
            if (released)
            {
                _downDigits &= ~mask;
                if (_downDigits == 0) _simulatedShiftUp = false;
            }
            else
                _downDigits |= mask;
            return (digit, firstDown);
        }

        private IntPtr OnKeypadNavigation(int code, IntPtr message, IntPtr data)
        {
            if (code == 0)
            {
                int vk = Marshal.ReadInt32(data), scan = Marshal.ReadInt32(data, 4), flags = Marshal.ReadInt32(data, 8);
                var released = (flags & 0x80) != 0;
                var (digit, firstDown) = TrackKey(vk, scan, (flags & 1) != 0, released, (uint)Marshal.ReadInt32(data, 12));
                if (digit >= 0)
                {
                    var mask = 1 << digit;
                    if ((HeldDigits & mask) != 0)
                    {
                        if (released) HeldDigits &= ~mask;
                        return 1; // Consume repeats and matching key up only for a handled press.
                    }
                    // If the first down went to the foreground app, so must its repeats and key-up.
                    if (firstDown && vk is 0x0C or (>= 0x21 and <= 0x28) or 0x2D)
                    {
                        var gesture = new ShortcutGesture(Key.NumPad0 + digit, CurrentModifiers(_simulatedShiftUp));
                        if (Routes.TryGetValue(gesture, out var id))
                        {
                            HeldDigits |= mask;
                            if (PostMessage(hwnd, WmHotkey, id, IntPtr.Zero)) return 1;
                            HeldDigits &= ~mask;
                        }
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }
    }

    private delegate void DesktopProc(IntPtr hook, uint type, IntPtr window, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, DesktopProc callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    private delegate IntPtr KeypadProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SetWindowsHookEx(int id, KeypadProc callback, IntPtr module, uint threadId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
