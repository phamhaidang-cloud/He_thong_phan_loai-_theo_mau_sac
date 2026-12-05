using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ColorSortHMI.Controls
{
    public class StatsChartPanel : Panel
    {
        private int _red;
        private int _yellow;
        private int _blue;
        private List<double> _latencies = new();

        public StatsChartPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            BorderStyle = BorderStyle.FixedSingle;
        }

        public void UpdateData(int red, int yellow, int blue, List<double> recentLatencies)
        {
            _red = red;
            _yellow = yellow;
            _blue = blue;
            _latencies = recentLatencies;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 300 || h < 140) return;

            int sectionW = w / 3;

            DrawBarChart(g, new Rectangle(12, 10, sectionW - 24, h - 20));
            DrawDonutChart(g, new Rectangle(sectionW + 12, 10, sectionW - 24, h - 20));
            DrawLatencyChart(g, new Rectangle(sectionW * 2 + 12, 10, sectionW - 24, h - 20));

            using var divPen = new Pen(Color.FromArgb(230, 234, 240), 1);
            g.DrawLine(divPen, sectionW, 12, sectionW, h - 12);
            g.DrawLine(divPen, sectionW * 2, 12, sectionW * 2, h - 12);
        }

        private void DrawBarChart(Graphics g, Rectangle rect)
        {
            using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            using var labelFont = new Font("Segoe UI", 8.5f);
            using var valFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            using var textBrush = new SolidBrush(Color.FromArgb(40, 48, 60));

            g.DrawString("Biểu đồ cột: Sản lượng theo màu", titleFont, textBrush, rect.Left, rect.Top);

            int chartTop = rect.Top + 30;
            int chartBottom = rect.Bottom - 26;
            int chartHeight = Math.Max(20, chartBottom - chartTop);
            int maxVal = Math.Max(5, Math.Max(_red, Math.Max(_yellow, _blue)));

            using var axisPen = new Pen(Color.FromArgb(180, 190, 200), 1);
            g.DrawLine(axisPen, rect.Left + 10, chartBottom, rect.Right - 10, chartBottom);

            var items = new (string Name, int Val, Color Color)[]
            {
                ("Đỏ (Thẳng)", _red, Color.FromArgb(220, 53, 69)),
                ("Vàng (M1)", _yellow, Color.FromArgb(235, 175, 15)),
                ("Xanh (M2)", _blue, Color.FromArgb(37, 99, 235))
            };

            int slotW = (rect.Width - 20) / 3;
            int barW = Math.Min(56, Math.Max(24, slotW - 24));

            for (int i = 0; i < items.Length; i++)
            {
                int cx = rect.Left + 10 + slotW * i + slotW / 2;
                int barH = (int)((double)items[i].Val / maxVal * (chartHeight - 18));
                var barRect = new Rectangle(cx - barW / 2, chartBottom - barH, barW, Math.Max(2, barH));

                using var barBrush = new SolidBrush(items[i].Color);
                g.FillRectangle(barBrush, barRect);

                string valText = items[i].Val.ToString();
                SizeF valSz = g.MeasureString(valText, valFont);
                g.DrawString(valText, valFont, textBrush, cx - valSz.Width / 2, barRect.Top - valSz.Height - 2);

                SizeF lblSz = g.MeasureString(items[i].Name, labelFont);
                g.DrawString(items[i].Name, labelFont, textBrush, cx - lblSz.Width / 2, chartBottom + 5);
            }
        }

        private void DrawDonutChart(Graphics g, Rectangle rect)
        {
            using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            using var labelFont = new Font("Segoe UI", 8.5f);
            using var centerFont = new Font("Segoe UI", 11f, FontStyle.Bold);
            using var textBrush = new SolidBrush(Color.FromArgb(40, 48, 60));

            g.DrawString("Tỷ lệ phân bố 3 nhánh (%)", titleFont, textBrush, rect.Left, rect.Top);

            int total = _red + _yellow + _blue;
            int diameter = Math.Min(rect.Height - 44, rect.Width - 130);
            diameter = Math.Max(70, diameter);

            var pieRect = new Rectangle(rect.Left + 8, rect.Top + 32, diameter, diameter);

            if (total == 0)
            {
                using var emptyBrush = new SolidBrush(Color.FromArgb(230, 235, 242));
                g.FillEllipse(emptyBrush, pieRect);
            }
            else
            {
                float start = -90f;
                float sweepR = 360f * _red / total;
                float sweepY = 360f * _yellow / total;
                float sweepB = 360f - sweepR - sweepY;

                using var bR = new SolidBrush(Color.FromArgb(220, 53, 69));
                using var bY = new SolidBrush(Color.FromArgb(235, 175, 15));
                using var bB = new SolidBrush(Color.FromArgb(37, 99, 235));

                if (sweepR > 0) g.FillPie(bR, pieRect, start, sweepR);
                start += sweepR;
                if (sweepY > 0) g.FillPie(bY, pieRect, start, sweepY);
                start += sweepY;
                if (sweepB > 0) g.FillPie(bB, pieRect, start, sweepB);
            }

            // Vẽ lỗ giữa (Donut)
            int hole = (int)(diameter * 0.56);
            var holeRect = new Rectangle(
                pieRect.Left + (diameter - hole) / 2,
                pieRect.Top + (diameter - hole) / 2,
                hole, hole);
            g.FillEllipse(Brushes.White, holeRect);

            string centerText = total.ToString();
            SizeF cSz = g.MeasureString(centerText, centerFont);
            g.DrawString(centerText, centerFont, textBrush,
                holeRect.Left + (hole - cSz.Width) / 2,
                holeRect.Top + (hole - cSz.Height) / 2);

            // Chú thích bên phải
            int lx = pieRect.Right + 14;
            int ly = pieRect.Top + 14;
            DrawLegendItem(g, lx, ly, Color.FromArgb(220, 53, 69),
                $"Đỏ: {(total > 0 ? _red * 100.0 / total : 0):F1}%", labelFont, textBrush);
            DrawLegendItem(g, lx, ly + 26, Color.FromArgb(235, 175, 15),
                $"Vàng: {(total > 0 ? _yellow * 100.0 / total : 0):F1}%", labelFont, textBrush);
            DrawLegendItem(g, lx, ly + 52, Color.FromArgb(37, 99, 235),
                $"Xanh: {(total > 0 ? _blue * 100.0 / total : 0):F1}%", labelFont, textBrush);
        }

        private static void DrawLegendItem(Graphics g, int x, int y, Color color, string text, Font font, Brush textBrush)
        {
            using var b = new SolidBrush(color);
            g.FillRectangle(b, x, y + 3, 12, 12);
            g.DrawString(text, font, textBrush, x + 17, y);
        }

        private void DrawLatencyChart(Graphics g, Rectangle rect)
        {
            using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            using var labelFont = new Font("Segoe UI", 8f);
            using var textBrush = new SolidBrush(Color.FromArgb(40, 48, 60));

            g.DrawString("Thời gian xử lý 30 mẫu gần nhất (ms)", titleFont, textBrush, rect.Left, rect.Top);

            var plot = new Rectangle(rect.Left + 34, rect.Top + 30, Math.Max(40, rect.Width - 46), Math.Max(40, rect.Height - 52));
            using var borderPen = new Pen(Color.FromArgb(215, 222, 230), 1);
            g.DrawRectangle(borderPen, plot);

            if (_latencies.Count == 0)
            {
                g.DrawString("Chưa có dữ liệu phân loại", labelFont, Brushes.Gray, plot.Left + 12, plot.Top + plot.Height / 2 - 8);
                return;
            }

            double maxMs = Math.Max(10.0, _latencies.Max() * 1.15);
            g.DrawString($"{maxMs:F0}", labelFont, Brushes.Gray, rect.Left, plot.Top - 4);
            g.DrawString("0", labelFont, Brushes.Gray, rect.Left + 16, plot.Bottom - 10);

            var points = new PointF[_latencies.Count];
            for (int i = 0; i < _latencies.Count; i++)
            {
                float x = _latencies.Count == 1
                    ? plot.Left + plot.Width / 2f
                    : plot.Left + (float)i / (_latencies.Count - 1) * plot.Width;
                float y = plot.Bottom - (float)(_latencies[i] / maxMs) * plot.Height;
                points[i] = new PointF(x, y);
            }

            using var linePen = new Pen(Color.FromArgb(16, 130, 140), 2f);
            if (points.Length >= 2)
                g.DrawLines(linePen, points);

            using var dotBrush = new SolidBrush(Color.FromArgb(16, 130, 140));
            foreach (var pt in points)
                g.FillEllipse(dotBrush, pt.X - 2.5f, pt.Y - 2.5f, 5f, 5f);

            double avg = _latencies.Average();
            g.DrawString($"TB: {avg:F1} ms | Cuối: {_latencies.Last():F1} ms", labelFont, textBrush, plot.Left, plot.Bottom + 4);
        }
    }
}
