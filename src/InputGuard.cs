using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace LawmurfTweaks
{
    public sealed class InputGuard : IDisposable
    {
        private delegate IntPtr KeyboardProc(int code, IntPtr message, IntPtr data);
        private delegate void ForegroundProc(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, ForegroundProc callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, KeyboardProc callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] private static extern IntPtr GetModuleHandle(string module);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
        private readonly HwndSource source;
        private readonly KeyboardProc callback;
        private readonly ForegroundProc foregroundCallback;
        private IntPtr hook;
        private IntPtr foregroundHook;
        private readonly WindowsKeyFilter keyFilter = new WindowsKeyFilter();
        public bool BlockWindowsKey { get; set; }
        public HashSet<int> GamePids { get; private set; }
        public bool RestoreShortcutAvailable { get; private set; }
        public event Action BoostRequested;
        public event Action RestoreRequested;
        public event Action ForegroundChanged;
        public InputGuard(IntPtr hwnd)
        {
            GamePids = new HashSet<int>(); source = HwndSource.FromHwnd(hwnd); source.AddHook(WndProc);
            RegisterHotKey(hwnd, 701, 0x4003, 0x7A); RestoreShortcutAvailable = RegisterHotKey(hwnd, 702, 0x4003, 0x7B);
            callback = KeyboardCallback;
            foregroundCallback = (eventHook, eventType, window, objectId, childId, thread, time) => { if (ForegroundChanged != null) ForegroundChanged(); };
            foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, foregroundCallback, 0, 0, 0);
        }
        public bool EnableKeyGuard()
        { if (hook == IntPtr.Zero) hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0); return hook != IntPtr.Zero; }
        private IntPtr KeyboardCallback(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int key = Marshal.ReadInt32(data);
                bool blockNow = false;
                if ((key == 0x5B || key == 0x5C) && BlockWindowsKey && (message.ToInt32() == 0x100 || message.ToInt32() == 0x104))
                { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); blockNow = GamePids.Contains((int)pid); }
                if (keyFilter.ShouldBlock(key, message.ToInt32(), blockNow)) return new IntPtr(1);
            }
            return CallNextHookEx(hook, code, message, data);
        }
        private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (message == 0x312)
            {
                if (wparam.ToInt32() == 701 && BoostRequested != null) { BoostRequested(); handled = true; }
                if (wparam.ToInt32() == 702 && RestoreRequested != null) { RestoreRequested(); handled = true; }
            }
            return IntPtr.Zero;
        }
        public void Dispose()
        {
            BlockWindowsKey = false; if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            if (foregroundHook != IntPtr.Zero) { UnhookWinEvent(foregroundHook); foregroundHook = IntPtr.Zero; }
            UnregisterHotKey(source.Handle, 701); UnregisterHotKey(source.Handle, 702); source.RemoveHook(WndProc);
        }
    }
}
