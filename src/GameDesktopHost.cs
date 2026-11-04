using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LawmurfTweaks
{
    public sealed class DesktopSession
    {
        public int HostPid { get; set; }
        public long HostStartTicks { get; set; }
        public string GamePath { get; set; }
    }
    public static class GameDesktopHost
    {
        private delegate IntPtr KeyboardProc(int code, IntPtr message, IntPtr data);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct Startup
        {
            public int Size; public string Reserved, Desktop, Title;
            public uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
            public ushort Show, ReservedSize; public IntPtr ReservedPointer, Input, Output, Error;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint Id; public UIntPtr Param; public IntPtr Data; public uint Time; public int X, Y; public uint Private; }
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SwitchDesktop(IntPtr desktop);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out Message message, IntPtr hwnd, uint first, uint last, uint remove);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory, ref Startup startup, out ProcessInfo process);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, KeyboardProc callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint milliseconds, uint mask);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        public static bool IsLive(Storage store)
        {
            if (!store.Exists("desktop-session.json")) return false;
            try
            {
                var session = store.Read<DesktopSession>("desktop-session.json", () => null);
                if (session != null) using (var p = Process.GetProcessById(session.HostPid)) if (!p.HasExited && p.StartTime.ToUniversalTime().Ticks == session.HostStartTicks) return true;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            store.Delete("desktop-session.json"); return false;
        }
        public static int Run(string gamePath, Storage store)
        {
            if (IsLive(store)) throw new InvalidOperationException("A Game Desktop session is already running.");
            gamePath = Path.GetFullPath(gamePath);
            if (!File.Exists(gamePath) || !String.Equals(Path.GetExtension(gamePath), ".exe", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("Game Desktop requires an existing .exe.");
            IntPtr home = OpenInputDesktop(0, false, 0x100);
            if (home == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            IntPtr desktop = IntPtr.Zero; bool done = false, live = false; string failure = null;
            var label = new TextBlock { Text = "Starting " + Path.GetFileNameWithoutExtension(gamePath) + "…", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 15) };
            var back = new Button { Content = "Back to Windows + restore boost", Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10) };
            var game = new Button { Content = "Return to Game Desktop", Padding = new Thickness(12) };
            back.Style = game.Style = SolidButtonStyle();
            var panel = new StackPanel { Margin = new Thickness(24) }; panel.Children.Add(label); panel.Children.Add(back); panel.Children.Add(game);
            panel.Children.Add(new TextBlock { Text = "Ctrl+Alt+F12 returns to Windows. Close the game before closing this control window. It stays available even if the main app closes.", Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 17, 0, 0) });
            var control = new Window { Title = "LAWMURF — Game Desktop control", Width = 450, Height = 310, Background = new SolidColorBrush(Color.FromRgb(0, 0, 0)), Content = panel, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            control.SourceInitialized += (s, e) => {
                try { var handle = new System.Windows.Interop.WindowInteropHelper(control).Handle; int square = 1, dark = 1; DwmSetWindowAttribute(handle, 33, ref square, 4); DwmSetWindowAttribute(handle, 20, ref dark, 4); } catch { }
            };
            back.Click += (s, e) => { SwitchDesktop(home); store.Write("desktop-restore.request", true); };
            game.Click += (s, e) => { if (live && desktop != IntPtr.Zero) SwitchDesktop(desktop); };
            control.Closing += (s, e) => { if (!done) { e.Cancel = true; MessageBox.Show(control, "Close the game first. You can use Back to Windows while it remains running.", "Game Desktop is active"); } };
            using (var self = Process.GetCurrentProcess()) store.Write("desktop-session.json", new DesktopSession { HostPid = self.Id, HostStartTicks = self.StartTime.ToUniversalTime().Ticks, GamePath = gamePath });
            var thread = new Thread(() => {
                ProcessInfo process = new ProcessInfo(); IntPtr hook = IntPtr.Zero; var keyFilter = new WindowsKeyFilter();
                KeyboardProc callback = (code, message, pointer) => {
                    if (code >= 0)
                    {
                        int key = Marshal.ReadInt32(pointer); bool down = message.ToInt32() == 0x100 || message.ToInt32() == 0x104;
                        bool blockNow = (key == 0x5B || key == 0x5C) && down && store.Exists("boost-journal.json") && !store.Exists("desktop-key-guard.off");
                        if (keyFilter.ShouldBlock(key, message.ToInt32(), blockNow)) return new IntPtr(1);
                    }
                    return CallNextHookEx(hook, code, message, pointer);
                };
                try
                {
                    string name = "Lawmurf-" + Guid.NewGuid().ToString("N");
                    desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
                    if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    if (!RegisterHotKey(IntPtr.Zero, 703, 0x4003, 0x7B)) throw new Win32Exception("The Game Desktop return shortcut is unavailable. No desktop switch was made.");
                    RegisterHotKey(IntPtr.Zero, 704, 0x4003, 0x7A);
                    hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0); if (hook == IntPtr.Zero) store.Log("Game Desktop Windows-key guard unavailable.");
                    var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = "winsta0\\" + name };
                    if (!CreateProcess(gamePath, new StringBuilder("\"" + gamePath + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, Path.GetDirectoryName(gamePath), ref startup, out process)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    live = true;
                    control.Dispatcher.BeginInvoke(new Action(() => label.Text = Path.GetFileNameWithoutExtension(gamePath) + " is running on a separate desktop."));
                    if (!SwitchDesktop(desktop)) control.Dispatcher.BeginInvoke(new Action(() => label.Text = "Windows refused the desktop switch. Use Return to Game Desktop to retry, or close the game with Task Manager. This control stays available."));
                    store.Log("Game Desktop started: " + gamePath);
                    while (WaitForSingleObject(process.Process, 0) == 258)
                    {
                        Message message;
                        while (PeekMessage(out message, IntPtr.Zero, 0, 0, 1))
                        {
                            if (message.Id == 0x312 && message.Param.ToUInt64() == 703) { SwitchDesktop(home); store.Write("desktop-restore.request", true); }
                            if (message.Id == 0x312 && message.Param.ToUInt64() == 704) store.Write("desktop-boost.request", true);
                        }
                        MsgWaitForMultipleObjects(1, new[] { process.Process }, false, 100, 0x4FF);
                    }
                }
                catch (Exception error) { failure = error.Message; store.Log("Game Desktop: " + error.Message); }
                finally
                {
                    live = false; SwitchDesktop(home); UnregisterHotKey(IntPtr.Zero, 703); UnregisterHotKey(IntPtr.Zero, 704);
                    if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); GC.KeepAlive(callback);
                    if (process.Thread != IntPtr.Zero) CloseHandle(process.Thread); if (process.Process != IntPtr.Zero) CloseHandle(process.Process);
                    done = true;
                    control.Dispatcher.BeginInvoke(new Action(() => { if (failure != null) MessageBox.Show(control, failure, "Game Desktop unavailable", MessageBoxButton.OK, MessageBoxImage.Warning); control.Close(); }));
                }
            });
            thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA);
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            control.Loaded += (s, e) => thread.Start();
            try { app.Run(control); thread.Join(3000); }
            finally { SwitchDesktop(home); if (desktop != IntPtr.Zero) CloseDesktop(desktop); CloseDesktop(home); store.Delete("desktop-session.json"); store.Write("desktop-restore.request", true); }
            return failure == null ? 0 : 1;
        }
        private static Style SolidButtonStyle()
        {
            return (Style)System.Windows.Markup.XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type Button}'>
                <Setter Property='Background' Value='#111111'/><Setter Property='Foreground' Value='#FFFFFF'/><Setter Property='BorderBrush' Value='#666666'/><Setter Property='Cursor' Value='Hand'/>
                <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Button}'>
                    <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='0' Padding='{TemplateBinding Padding}'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='Background' Value='#3A3A3A'/></Trigger>
                        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#FFFFFF'/><Setter TargetName='Frame' Property='BorderThickness' Value='2'/></Trigger>
                        <Trigger Property='IsPressed' Value='True'><Setter TargetName='Frame' Property='Background' Value='#1D1D1D'/></Trigger>
                        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Opacity' Value='0.45'/></Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate></Setter.Value></Setter>
            </Style>");
        }
    }
}
