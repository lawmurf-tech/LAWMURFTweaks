using System;
using System.Drawing;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LawmurfTweaks
{
    public sealed class TrayHost : IDisposable
    {
        private readonly Forms.NotifyIcon icon;
        private readonly Forms.ToolStripMenuItem boost, restore, record;
        private readonly Icon ownedIcon;
        private bool disposed;
        public TrayHost(Dispatcher dispatcher, Action show, Action beginBoost, Action restoreBoost, Action settings, Action exit, Action recording = null)
        {
            Action<Action> run = action => { if (!disposed && !dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(action); };
            ownedIcon = CreateIcon();
            var menu = new Forms.ContextMenuStrip { ShowImageMargin = false, BackColor = Color.Black, ForeColor = Color.White, Renderer = new MonochromeMenuRenderer() };
            menu.Items.Add("Open LAWMURF Tweaks", null, (sender, args) => run(show));
            menu.Items.Add(new Forms.ToolStripSeparator());
            boost = new Forms.ToolStripMenuItem("Boost detected game", null, (sender, args) => run(beginBoost)); menu.Items.Add(boost);
            restore = new Forms.ToolStripMenuItem("Restore session", null, (sender, args) => run(restoreBoost)); menu.Items.Add(restore);
            record = new Forms.ToolStripMenuItem("Start recording", null, (sender, args) => { if (recording != null) run(recording); }); menu.Items.Add(record);
            menu.Items.Add("Settings", null, (sender, args) => run(settings));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit and restore", null, (sender, args) => run(exit));
            icon = new Forms.NotifyIcon { Icon = ownedIcon, Text = "LAWMURF Tweaks — waiting for a game", ContextMenuStrip = menu, Visible = true };
            icon.DoubleClick += (sender, args) => run(show);
        }
        public void Update(bool active, bool busy, bool hasGame, bool automatic, bool pendingRecovery, bool recording = false, bool recorderReady = true)
        {
            if (disposed) return;
            boost.Enabled = !active && !busy && (!automatic || hasGame);
            restore.Enabled = active && !busy;
            record.Enabled = !busy && recorderReady && (recording || hasGame); record.Text = recording ? "Stop recording" : "Start recording";
            icon.Text = "LAWMURF Tweaks — " + (pendingRecovery ? "restore pending" : busy ? "working" : active ? "boost active" : hasGame ? "game detected" : "waiting for a game");
        }
        private static Icon CreateIcon()
        {
            try
            {
                using (var embedded = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Lawmurf.ico"))
                    if (embedded != null) using (var source = new Icon(embedded)) return (Icon)source.Clone();
            }
            catch (ArgumentException) { }
            using (var bitmap = new Bitmap(32, 32))
            {
                using (var drawing = Graphics.FromImage(bitmap))
                {
                    drawing.Clear(Color.Black);
                    drawing.FillPolygon(Brushes.White, new[] { new Point(19, 3), new Point(8, 18), new Point(15, 18), new Point(11, 29), new Point(25, 12), new Point(18, 12) });
                }
                IntPtr handle = bitmap.GetHicon();
                try { using (var source = Icon.FromHandle(handle)) return (Icon)source.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            icon.Visible = false; var menu = icon.ContextMenuStrip; icon.Dispose(); if (menu != null) menu.Dispose(); ownedIcon.Dispose();
        }
        private sealed class MonochromeMenuRenderer : Forms.ToolStripProfessionalRenderer
        {
            public MonochromeMenuRenderer() : base(new MenuColours()) { RoundedEdges = false; }
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            { e.TextColor = e.Item.Enabled ? Color.White : Color.Gray; base.OnRenderItemText(e); }
        }
        private sealed class MenuColours : Forms.ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Color.Black; } }
            public override Color MenuBorder { get { return Color.FromArgb(80, 80, 80); } }
            public override Color MenuItemSelected { get { return Color.FromArgb(45, 45, 45); } }
            public override Color MenuItemBorder { get { return Color.White; } }
            public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(45, 45, 45); } }
            public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(45, 45, 45); } }
            public override Color MenuStripGradientBegin { get { return Color.Black; } }
            public override Color MenuStripGradientEnd { get { return Color.Black; } }
            public override Color SeparatorDark { get { return Color.FromArgb(65, 65, 65); } }
            public override Color SeparatorLight { get { return Color.FromArgb(65, 65, 65); } }
        }
    }
}
