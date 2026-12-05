using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace ColorSortHMI.Controls
{
    /// <summary>Biểu đồ thời gian thực dùng GDI+, không cần thư viện chart ngoài.</summary>
    public sealed class TelemetryChartPanel : Panel
    {
        private readonly Queue<double> _values = new();
        private readonly bool _step;
        private readonly Color _lineColor;
        private readonly string _title;
        private readonly string _unit;
        private readonly int _capacity;
        private double _current;
        private bool _hasValue;

        public TelemetryChartPanel(string title, string unit, Color lineColor, bool step, int capacity = 180)
        {
            _title = title;
            _unit = unit;
            _lineColor = lineColor;
            _step = step;
            _capacity = capacity;
            DoubleBuffered = true;
            BackColor = Color.White;
            BorderStyle = BorderStyle.FixedSingle;
            MinimumSize = new Size(250, 145);
            Margin = new Padding(8);
        }

        public void AddSample(double value)
        {
            _current = value;
            _hasValue = true;
            _values.Enqueue(value);
            while (_values.Count > _capacity) _values.Dequeue();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            using var valueFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            using var smallFont = new Font("Segoe UI", 7.5f);
            using var titleBrush = new SolidBrush(Color.FromArgb(40, 52, 68));
            using var gridPen = new Pen(Color.FromArgb(230, 234, 239));
            using var axisPen = new Pen(Color.FromArgb(170, 180, 190));
            using var linePen = new Pen(_lineColor, _step ? 2.4f : 2f);
            g.DrawString(_title, titleFont, titleBrush, 12, 8);
            string valueText = _hasValue
                ? (_step ? (_current >= 0.5 ? "ON / 1" : "OFF / 0") : _current.ToString("F1", CultureInfo.InvariantCulture) + " " + _unit)
                : "--";
            using var valueBrush = new SolidBrush(_lineColor);
            SizeF valueSize = g.MeasureString(valueText, valueFont);
            g.DrawString(valueText, valueFont, valueBrush, Math.Max(12, Width - valueSize.Width - 14), 8);

            Rectangle plot = new Rectangle(48, 38, Math.Max(20, Width - 64), Math.Max(30, Height - 62));
            for (int i = 0; i <= 4; i++)
            {
                int y = plot.Top + i * plot.Height / 4;
                g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            }
            for (int i = 0; i <= 6; i++)
            {
                int x = plot.Left + i * plot.Width / 6;
                g.DrawLine(gridPen, x, plot.Top, x, plot.Bottom);
            }
            g.DrawLine(axisPen, plot.Left, plot.Top, plot.Left, plot.Bottom);
            g.DrawLine(axisPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);

            if (_step)
            {
                using var tickBrush = new SolidBrush(Color.DimGray);
                g.DrawString("1", smallFont, tickBrush, 22, plot.Top - 5);
                g.DrawString("0", smallFont, tickBrush, 22, plot.Bottom - 7);
            }
            else
            {
                using var tickBrush = new SolidBrush(Color.DimGray);
                g.DrawString("max", smallFont, tickBrush, 7, plot.Top - 5);
                g.DrawString("min", smallFont, tickBrush, 10, plot.Bottom - 7);
            }
            g.DrawString("Thời gian →", smallFont, Brushes.Gray, plot.Right - 65, plot.Bottom + 5);

            double[] data = _values.ToArray();
            if (data.Length < 1) return;
            double min = _step ? 0 : data.Min();
            double max = _step ? 1 : data.Max();
            if (!_step)
            {
                if (Math.Abs(max - min) < 0.001) { min -= 1; max += 1; }
                double padding = (max - min) * 0.12;
                min -= padding; max += padding;
            }
            else { min = -0.15; max = 1.15; }

            PointF Map(int index, double val)
            {
                float x = plot.Left + (data.Length <= 1 ? 0 : index * plot.Width / (float)(data.Length - 1));
                float y = plot.Bottom - (float)((val - min) / (max - min) * plot.Height);
                return new PointF(x, y);
            }

            if (_step)
            {
                for (int i = 1; i < data.Length; i++)
                {
                    PointF prev = Map(i - 1, data[i - 1]);
                    PointF next = Map(i, data[i]);
                    g.DrawLine(linePen, prev.X, prev.Y, next.X, prev.Y);
                    g.DrawLine(linePen, next.X, prev.Y, next.X, next.Y);
                }
            }
            else if (data.Length == 1)
            {
                PointF p = Map(0, data[0]);
                g.FillEllipse(valueBrush, p.X - 3, p.Y - 3, 6, 6);
            }
            else
            {
                PointF[] points = data.Select((v, i) => Map(i, v)).ToArray();
                g.DrawLines(linePen, points);
            }
        }
    }
}
