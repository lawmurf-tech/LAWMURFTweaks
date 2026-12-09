using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("LAWMURF Tweaks Setup")]
[assembly: AssemblyProduct("LAWMURF Tweaks")]
[assembly: AssemblyCompany("LAWMURF")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]

namespace Lawmurf.Setup
{
    internal static class SetupProgram
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool quiet = args.Contains("--verify") || args.Contains("--extract-payload") || args.Contains("--render-preview");
            try
            {
                if (!quiet) WindowsIntegration.CheckSystem();
                var payload = ReadPayload();
                if (args.Contains("--verify"))
                {
                    string report = Argument(args, "--report");
                    if (report != null) File.WriteAllText(report, "Verified " + payload.Manifest.ProductId + " " + payload.Manifest.Version + ": " + String.Join(", ", payload.Files.Keys) + ". No installation changes performed.", Encoding.UTF8);
                    return 0;
                }
                if (args.Contains("--extract-payload")) { payload.Extract(Required(args, "--extract-payload")); return 0; }
                if (args.Contains("--render-preview"))
                {
                    var preview = new SetupWindow(payload, false); preview.Render(Required(args, "--render-preview")); return 0;
                }
                if (args.Any(a => a != "--uninstall" && a != "--uninstall-worker" && a != "--wait-pid" && a != "--wait-startticks" && !IsInteger(a))) throw new ArgumentException("Unsupported setup arguments.");
                if ((args.Contains("--uninstall") || (args.Length == 0 && Path.GetFileName(Assembly.GetExecutingAssembly().Location) == InstallIdentity.UninstallerFile)) && !args.Contains("--uninstall-worker")) return StartUninstallWorker();
                if (args.Contains("--uninstall-worker"))
                {
                    int pid = Int32.Parse(Required(args, "--wait-pid")); long ticks = Int64.Parse(Required(args, "--wait-startticks"));
                    try { using (var owner = Process.GetProcessById(pid)) if (owner.StartTime.ToUniversalTime().Ticks == ticks && !owner.WaitForExit(10000)) throw new IOException("The original uninstaller is still running. Close it and retry."); }
                    catch (ArgumentException) { }
                    UninstallWorkerCleanup.Start(Assembly.GetExecutingAssembly().Location);
                }
                // Earlier uninstalls can leave their helper folder behind if it was locked; remove those that are safe to remove.
                try { UninstallWorkerCleanup.SweepStale(Path.GetTempPath(), TimeSpan.FromHours(1)); } catch (Exception) { }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.Run(new SetupWindow(payload, args.Contains("--uninstall-worker"))); return 0;
            }
            catch (Exception error)
            {
                if (!quiet) MessageBox.Show(error.Message, "LAWMURF Tweaks Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
                string report = Argument(args, "--report"); if (report != null) try { File.WriteAllText(report, "FAILED: " + error.Message, Encoding.UTF8); } catch { }
                return 1;
            }
        }
        private static bool IsInteger(string value) { long result; return Int64.TryParse(value, out result); }
        private static string Argument(string[] args, string key) { int index = Array.IndexOf(args, key); return index >= 0 && index + 1 < args.Length ? args[index + 1] : null; }
        private static string Required(string[] args, string key) { string value = Argument(args, key); if (value == null) throw new ArgumentException("Missing value for " + key); return value; }
        private static VerifiedPayload ReadPayload()
        {
            var assembly = Assembly.GetExecutingAssembly(); byte[] bytes; string manifest;
            using (var stream = assembly.GetManifestResourceStream("Payload.zip")) { if (stream == null) throw new InvalidDataException("Payload is missing."); using (var output = new MemoryStream()) { stream.CopyTo(output); bytes = output.ToArray(); } }
            using (var stream = assembly.GetManifestResourceStream("PayloadManifest.json")) { if (stream == null) throw new InvalidDataException("Payload manifest is missing."); using (var reader = new StreamReader(stream, Encoding.UTF8)) manifest = reader.ReadToEnd(); }
            return new VerifiedPayload(bytes, manifest);
        }
        private static int StartUninstallWorker()
        {
            string source = Assembly.GetExecutingAssembly().Location;
            string expected = Path.Combine(InstallIdentity.InstalledDirectory, InstallIdentity.UninstallerFile);
            if (!String.Equals(Path.GetFullPath(source), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase)) throw new IOException("Use the uninstall entry in Windows Settings > Apps for the installed application.");
            var engine = new InstallEngine(InstallIdentity.InstalledDirectory, Path.GetDirectoryName(InstallIdentity.InstalledDirectory), new WindowsIntegration());
            if (engine.ReadReceipt() == null) throw new IOException("No recognised installation was found.");
            string temp = Path.Combine(Path.GetTempPath(), "LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"));
            InstallSafety.NoReparse(temp); Directory.CreateDirectory(temp);
            string helper = Path.Combine(temp, InstallIdentity.UninstallerFile);
            try
            {
                byte[] original = File.ReadAllBytes(source); InstallSafety.Write(helper, original);
                if (InstallSafety.Hash(File.ReadAllBytes(helper)) != InstallSafety.Hash(original)) throw new IOException("Uninstall helper verification failed.");
                using (var current = Process.GetCurrentProcess())
                {
                    var info = new ProcessStartInfo(helper, "--uninstall-worker --wait-pid " + current.Id + " --wait-startticks " + current.StartTime.ToUniversalTime().Ticks) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp };
                    using (var worker = Process.Start(info)) if (worker == null) throw new IOException("The uninstall helper could not start.");
                }
            }
            catch { UninstallWorkerCleanup.RemoveUnlaunched(temp); throw; }
            return 0;
        }
    }
    internal sealed class SetupWindow : Window
    {
        private readonly VerifiedPayload payload;
        private readonly bool uninstall;
        private readonly bool upgrading;
        private readonly TextBlock heading, detail, status, location;
        private readonly CheckBox startMenu, desktop, launch;
        private readonly Button primary, cancel;
        private bool working, complete;
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        public SetupWindow(VerifiedPayload source, bool removing)
            : this(source, removing, ReadExisting()) { }

        private static Tuple<InstallReceipt, string> ReadExisting()
        {
            try
            {
                var engine = new InstallEngine(InstallIdentity.InstalledDirectory, Path.GetDirectoryName(InstallIdentity.InstalledDirectory), new WindowsIntegration());
                return Tuple.Create(engine.ReadReceipt(), (string)null);
            }
            catch (Exception error) { return Tuple.Create((InstallReceipt)null, error.Message); }
        }

        internal SetupWindow(VerifiedPayload source, bool removing, Tuple<InstallReceipt, string> installState)
        {
            payload = source; uninstall = removing;
            InstallReceipt existing = installState.Item1;
            string receiptError = installState.Item2;
            bool updating = existing != null; upgrading = updating;
            Title = uninstall ? "Remove LAWMURF Tweaks" : "LAWMURF Tweaks Setup"; Width = MinWidth = 760; Height = MinHeight = 600; ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Black; Foreground = Brushes.White; FontFamily = new FontFamily("Segoe UI"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
            using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lawmurf.ico"))
                if (icon != null) Icon = BitmapFrame.Create(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            SourceInitialized += (s, e) => { try { int value = 1; var handle = new WindowInteropHelper(this).Handle; DwmSetWindowAttribute(handle, 20, ref value, 4); DwmSetWindowAttribute(handle, 33, ref value, 4); } catch { } };
            var grid = new Grid { Margin = new Thickness(30) }; grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Content = grid;
            var brand = new StackPanel(); brand.Children.Add(Text("LAWMURF  /  SETUP", 10, "#AAAAAA")); brand.Children.Add(new Border { Height = 1, Background = Brush("#333333"), Margin = new Thickness(0, 18, 0, 20) });
            heading = Text(uninstall ? "Ready to remove?" : updating ? "Keep your setup. Get the update." : "Ready to play.", 29, "#FFFFFF", true); brand.Children.Add(heading); detail = Text(uninstall ? "Remove the application and its shortcuts. Your settings and recovery data stay on this PC." : updating ? "Update or repair LAWMURF Tweaks " + existing.Version + ". Your settings, first-time setup choices and tracked games are preserved." : "Install the game booster for your Windows account. First-time setup will help you choose how it runs.", 12, "#BBBBBB"); detail.Margin = new Thickness(0, 9, 0, 22); brand.Children.Add(detail); grid.Children.Add(brand);
            var body = new StackPanel(); Grid.SetRow(body, 1); grid.Children.Add(body);
            var pathPanel = new StackPanel(); pathPanel.Children.Add(Text("INSTALL LOCATION", 9, "#AAAAAA", true)); location = Text(InstallIdentity.InstalledDirectory, 12, "#FFFFFF"); location.Margin = new Thickness(0, 7, 0, 0); pathPanel.Children.Add(location);
            pathPanel.Children.Add(Text("For this user · Windows 10 / 11 x64 · .NET Framework 4.8 · FPS recorder included", 10, "#999999"));
            body.Children.Add(new Border { Background = Brush("#111111"), BorderBrush = Brush("#333333"), BorderThickness = new Thickness(1), Padding = new Thickness(17), Child = pathPanel });
            startMenu = Check("Create a Start menu shortcut", existing == null || existing.StartMenu); desktop = Check("Create a desktop shortcut", existing != null && existing.Desktop); launch = Check("Open LAWMURF Tweaks when I finish", true);
            startMenu.Margin = new Thickness(0, 21, 0, 9); desktop.Margin = new Thickness(0, 0, 0, 9); launch.Margin = new Thickness(0, 0, 0, 9);
            if (!uninstall) { body.Children.Add(startMenu); body.Children.Add(desktop); body.Children.Add(launch); }
            else { var kept = Text("KEPT ON THIS PC\n" + InstallIdentity.UserDataDirectory + "\nSettings, tracked games and recovery records are preserved.", 11, "#AAAAAA"); kept.Margin = new Thickness(0, 21, 0, 9); body.Children.Add(kept); }
            status = Text(receiptError ?? "No changes have been made. If the app is running, setup will ask it to restore and close first.", 11, "#AAAAAA"); status.Margin = new Thickness(0, 16, 0, 0); body.Children.Add(status);
            var footer = new Grid(); footer.ColumnDefinitions.Add(new ColumnDefinition()); footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetRow(footer, 2); grid.Children.Add(footer);
            var version = Text("VERSION " + InstallIdentity.Version + "  ·  PER-USER INSTALL", 9, "#777777"); version.VerticalAlignment = VerticalAlignment.Center; footer.Children.Add(version);
            cancel = Button("Cancel", false); cancel.Click += (s, e) => Close(); Grid.SetColumn(cancel, 1); footer.Children.Add(cancel);
            primary = Button(uninstall ? "Remove app" : updating ? "Update / repair" : "Install", true); primary.Margin = new Thickness(9, 0, 0, 0); primary.Click += PrimaryClick; primary.IsEnabled = receiptError == null; Grid.SetColumn(primary, 2); footer.Children.Add(primary);
            Closing += (s, e) => { if (working) { e.Cancel = true; status.Text = "Wait for the current operation to finish. Setup is keeping restoration and file changes together."; } };
        }
        private async void PrimaryClick(object sender, RoutedEventArgs args)
        {
            if (working) return;
            if (complete)
            {
                if (!uninstall && launch.IsChecked == true)
                {
                    try { using (var app = Process.Start(OpenInstalledApp(InstallIdentity.InstalledDirectory))) { } }
                    catch (Exception error) { status.Text = "Installation succeeded. The app could not open: " + error.Message; launch.IsChecked = false; return; }
                }
                Close(); return;
            }
            working = true; primary.IsEnabled = cancel.IsEnabled = startMenu.IsEnabled = desktop.IsEnabled = launch.IsEnabled = false;
            var choices = new InstallChoices { StartMenu = startMenu.IsChecked == true, Desktop = desktop.IsChecked == true };
            var progress = new Progress<string>(message => status.Text = message);
            try
            {
                await RunSta(() => {
                    using (var mutex = new Mutex(false, InstallIdentity.MaintenanceMutex))
                    {
                        bool entered; try { entered = mutex.WaitOne(0); } catch (AbandonedMutexException) { entered = true; }
                        if (!entered) throw new IOException("Another setup operation is running. Finish it before retrying.");
                        try
                        {
                            WindowsIntegration.CheckSystem();
                            var engine = new InstallEngine(InstallIdentity.InstalledDirectory, Path.GetDirectoryName(InstallIdentity.InstalledDirectory), new WindowsIntegration());
                            Action<string> report = message => ((IProgress<string>)progress).Report(message);
                            if (uninstall) engine.Uninstall(report);
                            else
                            {
                                var drive = new DriveInfo(Path.GetPathRoot(InstallIdentity.InstalledDirectory));
                                if (drive.AvailableFreeSpace < payload.Bytes * 4 + 16 * 1024 * 1024) throw new IOException("At least 16 MB of free disk space is needed for installation and rollback.");
                                engine.Install(payload, File.ReadAllBytes(Assembly.GetExecutingAssembly().Location), choices, report);
                            }
                        }
                        finally { mutex.ReleaseMutex(); }
                    }
                });
                CompleteOperation();
            }
            catch (Exception error) { status.Text = error.Message; primary.Content = "Retry"; startMenu.IsEnabled = desktop.IsEnabled = launch.IsEnabled = !uninstall; }
            finally
            {
                working = false; primary.IsEnabled = true; cancel.IsEnabled = !complete;
                if (complete) primary.Focus();
            }
        }
        internal static ProcessStartInfo OpenInstalledApp(string directory)
        {
            return new ProcessStartInfo(Path.Combine(directory, InstallIdentity.AppFile), "--installed --open-window")
                { UseShellExecute = true, WorkingDirectory = directory };
        }
        internal void CompleteOperation()
        {
            complete = true;
            heading.Text = uninstall ? "App removed." : "You’re ready.";
            detail.Text = uninstall ? "Your settings and recovery data were kept. You can reinstall later." : (upgrading ? "LAWMURF Tweaks is updated. Your settings and tracked games were kept." : "LAWMURF Tweaks is installed. Open it to complete first-time setup.");
            primary.Content = "Finish"; primary.IsDefault = true;
            cancel.IsEnabled = false; cancel.Visibility = Visibility.Collapsed;
            launch.IsEnabled = !uninstall;
        }
        private static Task RunSta(Action action)
        {
            var result = new TaskCompletionSource<bool>(); var thread = new Thread(() => { try { action(); result.SetResult(true); } catch (Exception e) { result.SetException(e); } }); thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA); thread.Start(); return result.Task;
        }
        public void Render(string path)
        {
            var content = (FrameworkElement)Content; content.Measure(new Size(760, 569)); content.Arrange(new Rect(0, 0, 760, 569)); content.UpdateLayout();
            var image = new RenderTargetBitmap(760, 569, 96, 96, PixelFormats.Pbgra32); image.Render(content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image)); using (var output = File.Create(path)) png.Save(output);
        }
        private static SolidColorBrush Brush(string value) { return (SolidColorBrush)new BrushConverter().ConvertFromString(value); }
        private static TextBlock Text(string text, double size, string color, bool bold = false) { return new TextBlock { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap }; }
        private static Button Button(string text, bool primary)
        {
            var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.BackgroundProperty, primary ? Brushes.White : Brush("#111111")); border.SetValue(Border.BorderBrushProperty, primary ? Brushes.White : Brush("#444444")); border.SetValue(Border.BorderThicknessProperty, new Thickness(1)); border.SetValue(Border.PaddingProperty, new Thickness(20, 11, 20, 11));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center); border.AppendChild(presenter);
            return new Button { Content = text, Foreground = primary ? Brushes.Black : Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand, Template = new ControlTemplate(typeof(Button)) { VisualTree = border } };
        }
        private static CheckBox Check(string title, bool value)
        {
            var check = new CheckBox { Content = title, IsChecked = value, Foreground = Brushes.White, FontSize = 12 };
            var grid = new FrameworkElementFactory(typeof(Grid));
            var box = new FrameworkElementFactory(typeof(Border), "Box"); box.SetValue(Border.WidthProperty, 15.0); box.SetValue(Border.HeightProperty, 15.0); box.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left); box.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center); box.SetValue(Border.BackgroundProperty, Brushes.Black); box.SetValue(Border.BorderBrushProperty, Brush("#AAAAAA")); box.SetValue(Border.BorderThicknessProperty, new Thickness(1)); grid.AppendChild(box);
            var tick = new FrameworkElementFactory(typeof(TextBlock), "Tick"); tick.SetValue(TextBlock.TextProperty, "✓"); tick.SetValue(TextBlock.ForegroundProperty, Brushes.White); tick.SetValue(TextBlock.FontSizeProperty, 14.0); tick.SetValue(FrameworkElement.MarginProperty, new Thickness(1, -3, 0, 0)); tick.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed); grid.AppendChild(tick);
            var text = new FrameworkElementFactory(typeof(ContentPresenter)); text.SetValue(FrameworkElement.MarginProperty, new Thickness(24, 0, 0, 0)); grid.AppendChild(text);
            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = grid }; var trigger = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true }; trigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Tick")); template.Triggers.Add(trigger); check.Template = template; return check;
        }
    }
}
