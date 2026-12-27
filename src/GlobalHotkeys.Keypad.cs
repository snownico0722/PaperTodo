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
        var listener = _keypad;
        if ((CurrentModifiers(listener?.SimulatedShiftUp == true) & gesture.Modifiers) != gesture.Modifiers) return false;
        if (listener != null && gesture.Key is >= Key.NumPad0 and <= Key.NumPad9 &&
            (listener.HeldDigits & (1 << (gesture.Key - Key.NumPad0))) != 0) return true;
        return WindowNative.IsVirtualKeyDown(KeyInterop.VirtualKeyFromKey(gesture.Key));
    }

    private sealed class KeypadListener(IntPtr hwnd)
    {
        public volatile Dictionary<ShortcutGesture, int> Routes = new();
        public volatile int HeldDigits;
        public volatile bool SimulatedShiftUp;
        private Dispatcher? _dispatcher;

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
                try { Dispatcher.Run(); }
                finally
                {
                    UnhookWindowsHookEx(hook);
                    GC.KeepAlive(callback);
                }
            }) { IsBackground = true, Name = "PaperTodo.Keypad" };
            thread.Start();
            _dispatcher = ready.Task.GetAwaiter().GetResult();
            return _dispatcher != null;
        }

        public void Stop() => _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);

        private IntPtr OnKeypadNavigation(int code, IntPtr message, IntPtr data)
        {
            if (code == 0)
            {
                int vk = Marshal.ReadInt32(data), scan = Marshal.ReadInt32(data, 4), flags = Marshal.ReadInt32(data, 8);
                var released = (flags & 0x80) != 0;
                if (vk is 0xA0 or 0xA1)
                {
                    // Windows temporarily releases Shift around the navigation event.
                    SimulatedShiftUp = released && (scan & 0x200) != 0;
                }
                var digit = KeypadDigit(scan, (flags & 1) != 0);
                if (digit >= 0)
                {
                    var mask = 1 << digit;
                    if ((HeldDigits & mask) != 0)
                    {
                        if (released) HeldDigits &= ~mask;
                        return 1; // Consume repeats and matching key up only for a handled press.
                    }
                    if (!released && vk is 0x0C or (>= 0x21 and <= 0x28) or 0x2D)
                    {
                        var gesture = new ShortcutGesture(Key.NumPad0 + digit, CurrentModifiers(SimulatedShiftUp));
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
