using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace LawmurfTweaks
{
    public sealed class TelemetryChart : FrameworkElement
    {
        public IList<Sample> Samples { get; set; }
        public bool ShowMemory { get; set; }
        public TelemetryChart() { Height = 155; MinWidth = 100; ClipToBounds = true; ShowMemory = true; }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc); double w = ActualWidth, h = ActualHeight - 15;
            var grid = new Pen(new SolidColorBrush(Color.FromRgb(43, 43, 43)), 1);
            for (int i = 0; i < 5; i++) dc.DrawLine(grid, new Point(0, i * h / 4), new Point(w, i * h / 4));
            if (Samples == null || Samples.Count < 2) return;
            var recent = Samples.Skip(Math.Max(0, Samples.Count - 90)).ToList();
            DrawSeries(dc, recent.Select(s => s.Cpu).ToList(), Color.FromRgb(255, 255, 255), w, h, true);
            if (ShowMemory) DrawSeries(dc, recent.Select(s => s.MemoryPercent).ToList(), Color.FromRgb(187, 187, 187), w, h, false);
        }
        private void DrawSeries(DrawingContext dc, List<double> values, Color color, double w, double h, bool fill)
        {
            double start = w - (values.Count - 1) * w / 89.0;
            var line = new StreamGeometry();
            using (var c = line.Open())
            {
                c.BeginFigure(new Point(start, h * (1 - values[0] / 100)), false, false);
                for (int i = 1; i < values.Count; i++) c.LineTo(new Point(start + i * w / 89.0, h * (1 - values[i] / 100)), true, false);
            }
            if (fill)
            {
                var area = new StreamGeometry();
                using (var c = area.Open())
                {
                    c.BeginFigure(new Point(start, h), true, true);
                    for (int i = 0; i < values.Count; i++) c.LineTo(new Point(start + i * w / 89.0, h * (1 - values[i] / 100)), true, false);
                    c.LineTo(new Point(w, h), true, false);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(24, color.R, color.G, color.B)), null, area);
            }
            var pen = new Pen(new SolidColorBrush(color), 2);
            if (!fill) pen.DashStyle = DashStyles.Dash;
            dc.DrawGeometry(null, pen, line);
        }
    }
}
