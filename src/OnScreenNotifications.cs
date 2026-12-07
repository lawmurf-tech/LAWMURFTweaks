using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LawmurfTweaks
{
    // A single reusable desktop popup: no focus changes and no work while idle.
    public sealed class OnScreenNotifications : IDisposable
    {
        private readonly DispatcherTimer expiry = new DispatcherTimer();
        private Window popup;
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        public OnScreenNotifications() { expiry.Tick += (s, e) => Close(); }
        public static Window Create(string title, string detail)
        { return CreateContent(title, detail, null, null); }
        public static Window CreateRam(BoostRamNotification notice)
        {
            if (notice == null) throw new ArgumentNullException("notice");
            return CreateContent(notice.Title, notice.Detail, notice.Metric, notice.MetricCaption);
        }
        private static Window CreateContent(string title, string detail, string metric, string metricCaption)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = "LAWMURF TWEAKS", Foreground = Brushes.Gray, FontSize = 10, Margin = new Thickness(0, 0, 0, 8) });
            text.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 17, TextWrapping = TextWrapping.Wrap });
            if (!String.IsNullOrWhiteSpace(metric))
            {
                var result = new StackPanel();
                result.Children.Add(new TextBlock { Text = metric, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 32, TextWrapping = TextWrapping.Wrap, Tag = "ram-popup-metric" });
                result.Children.Add(new TextBlock { Text = metricCaption, Foreground = Brushes.White, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Tag = "ram-popup-caption" });
                text.Children.Add(new Border { Child = result, BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)), BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(0, 14, 0, 7), Padding = new Thickness(0, 12, 0, 12) });
            }
            text.Children.Add(new TextBlock { Text = detail, Foreground = new SolidColorBrush(Color.FromRgb(190, 190, 190)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            return new Window { Width = 420, SizeToContent = SizeToContent.Height, MaxHeight = 560, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                Background = Brushes.Black, FontFamily = new FontFamily("Segoe UI"),
                Content = new Border { Padding = new Thickness(20), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = text } };
        }
        public void Show(string title, string detail, bool summary = false, Action click = null)
        { ShowWindow(Create(title, detail), summary ? 20 : 6, click); }
        public void ShowRam(BoostRamNotification notice)
        { ShowWindow(CreateRam(notice), 10); }
        private void ShowWindow(Window window, int durationSeconds, Action click = null)
        {
            Close();
            var foreground = GetForegroundWindow();
            var screen = System.Windows.Forms.Screen.FromHandle(foreground).WorkingArea;
            popup = window;
            popup.SourceInitialized += (s, e) => {
                var handle = new WindowInteropHelper(popup).Handle;
                SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000080); // NOACTIVATE | TOOLWINDOW
            };
            popup.Loaded += (s, e) => {
                var source = PresentationSource.FromVisual(popup);
                var scale = source == null ? Matrix.Identity : source.CompositionTarget.TransformToDevice;
                SetWindowPos(new WindowInteropHelper(popup).Handle, new IntPtr(-1), screen.Right - (int)(popup.ActualWidth * scale.M11) - 20,
                    screen.Bottom - (int)(popup.ActualHeight * scale.M22) - 20, 0, 0, 0x0010 | 0x0001);
            };
                        if (click != null) popup.Cursor = System.Windows.Input.Cursors.Hand;
            popup.MouseLeftButtonUp += (s, e) => { Close(); if (click != null) click(); };
            popup.Show();
            expiry.Interval = TimeSpan.FromSeconds(durationSeconds); expiry.Start();
        }
        public void Close() { expiry.Stop(); if (popup != null) { var previous = popup; popup = null; previous.Close(); } }
        public void Dispose() { Close(); }
    }
}
