using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ColorSortHMI.Models;
using DrawingColor = System.Drawing.Color;
using DrawingSize = System.Drawing.Size;

namespace ColorSortHMI.Controls
{
    /// <summary>Thẻ hiển thị trạng thái chi tiết của từng động cơ (đèn LED, badge, thanh tải ngưỡng, 4 thông số).</summary>
    public sealed class MotorStatusCard : UserControl
    {
        private readonly Panel _ledPanel;
        private readonly Label _lblTitle;
        private readonly Label _lblBadge;
        private readonly Label _lblPrimary;
        private readonly Label _lblSubInfo;
        private readonly Panel _loadBar;
        private readonly Label[] _lblKeys = new Label[4];
        private readonly Label[] _lblVals = new Label[4];

        private MotorRunState _state = MotorRunState.Offline;
        private double _barVal;
        private double _barMax = 100.0;
        private double _warnAt = 75.0;
        private double _faultAt = 90.0;

        public MotorStatusCard(string title, string[] metricNames)
        {
            DoubleBuffered = true;
            BackColor = DrawingColor.White;
            BorderStyle = BorderStyle.FixedSingle;
            Padding = new Padding(10, 7, 10, 7);
            Margin = new Padding(4);
            MinimumSize = new DrawingSize(260, 165);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = DrawingColor.Transparent
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 18F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Header: LED + Title + Badge
            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _ledPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            _ledPanel.Paint += LedPanel_Paint;

            _lblTitle = new Label
            {
                Text = title,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.9F, FontStyle.Bold),
                ForeColor = DrawingColor.FromArgb(30, 41, 59),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblBadge = new Label
            {
                Text = "CHỜ KẾT NỐI",
                AutoSize = true,
                Dock = DockStyle.Fill,
                Padding = new Padding(7, 2, 7, 2),
                Margin = new Padding(4, 1, 0, 1),
                Font = new Font("Segoe UI", 7.8F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = DrawingColor.FromArgb(226, 232, 240),
                ForeColor = DrawingColor.FromArgb(71, 85, 105)
            };

            header.Controls.Add(_ledPanel, 0, 0);
            header.Controls.Add(_lblTitle, 1, 0);
            header.Controls.Add(_lblBadge, 2, 0);

            // KPI row
            var kpi = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            kpi.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
            kpi.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));

            _lblPrimary = new Label
            {
                Text = "--",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13.5F, FontStyle.Bold),
                ForeColor = DrawingColor.FromArgb(15, 23, 42),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblSubInfo = new Label
            {
                Text = "",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = DrawingColor.FromArgb(100, 116, 139),
                TextAlign = ContentAlignment.MiddleRight
            };

            kpi.Controls.Add(_lblPrimary, 0, 0);
            kpi.Controls.Add(_lblSubInfo, 1, 0);

            // Load bar
            _loadBar = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 4) };
            _loadBar.Paint += LoadBar_Paint;

            // 2x2 metrics grid
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

            for (int i = 0; i < 4; i++)
            {
                var cell = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 1, 4, 1) };
                _lblKeys[i] = new Label
                {
                    Text = i < metricNames.Length ? metricNames[i] : $"Thông số {i + 1}",
                    Dock = DockStyle.Top,
                    Height = 14,
                    Font = new Font("Segoe UI", 7.6F, FontStyle.Regular),
                    ForeColor = DrawingColor.FromArgb(100, 116, 139)
                };
                _lblVals[i] = new Label
                {
                    Text = "--",
                    Dock = DockStyle.Fill,
                    Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                    ForeColor = DrawingColor.FromArgb(30, 41, 59)
                };
                cell.Controls.Add(_lblVals[i]);
                cell.Controls.Add(_lblKeys[i]);
                grid.Controls.Add(cell, i % 2, i / 2);
            }

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(kpi, 0, 1);
            root.Controls.Add(_loadBar, 0, 2);
            root.Controls.Add(grid, 0, 3);
            Controls.Add(root);
        }

        public void ConfigureScale(double max, double warnAt, double faultAt)
        {
            _barMax = Math.Max(1.0, max);
            _warnAt = warnAt;
            _faultAt = faultAt;
            _loadBar.Invalidate();
        }

        public void UpdateStatus(
            MotorRunState state,
            string badgeText,
            string primaryText,
            string subInfoText,
            double barValue,
            string v0,
            string v1,
            string v2,
            string v3,
            DrawingColor? v3Color = null)
        {
            _state = state;
            _barVal = Math.Max(0, barValue);

            _lblBadge.Text = badgeText;
            var (bg, fg) = state switch
            {
                MotorRunState.Running => (DrawingColor.FromArgb(220, 252, 231), DrawingColor.FromArgb(21, 128, 61)),
                MotorRunState.Actuating => (DrawingColor.FromArgb(219, 234, 254), DrawingColor.FromArgb(29, 78, 216)),
                MotorRunState.Warning => (DrawingColor.FromArgb(254, 243, 199), DrawingColor.FromArgb(180, 83, 9)),
                MotorRunState.Fault => (DrawingColor.FromArgb(254, 226, 226), DrawingColor.FromArgb(185, 28, 28)),
                MotorRunState.Stopped => (DrawingColor.FromArgb(241, 245, 249), DrawingColor.FromArgb(71, 85, 105)),
                _ => (DrawingColor.FromArgb(226, 232, 240), DrawingColor.FromArgb(100, 116, 139))
            };
            _lblBadge.BackColor = bg;
            _lblBadge.ForeColor = fg;

            _lblPrimary.Text = primaryText;
            _lblPrimary.ForeColor = state == MotorRunState.Fault
                ? DrawingColor.FromArgb(185, 28, 28)
                : DrawingColor.FromArgb(15, 23, 42);
            _lblSubInfo.Text = subInfoText;

            _lblVals[0].Text = v0;
            _lblVals[1].Text = v1;
            _lblVals[2].Text = v2;
            _lblVals[3].Text = v3;
            _lblVals[3].ForeColor = v3Color ?? DrawingColor.FromArgb(30, 41, 59);

            BackColor = state == MotorRunState.Fault
                ? DrawingColor.FromArgb(255, 245, 245)
                : DrawingColor.White;

            _ledPanel.Invalidate();
            _loadBar.Invalidate();
        }

        private void LedPanel_Paint(object? sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int d = 11;
            int x = (_ledPanel.Width - d) / 2;
            int y = (_ledPanel.Height - d) / 2;

            DrawingColor c = _state switch
            {
                MotorRunState.Running => DrawingColor.FromArgb(22, 163, 74),
                MotorRunState.Actuating => DrawingColor.FromArgb(37, 99, 235),
                MotorRunState.Warning => DrawingColor.FromArgb(217, 119, 6),
                MotorRunState.Fault => DrawingColor.FromArgb(220, 38, 38),
                MotorRunState.Stopped => DrawingColor.FromArgb(100, 116, 139),
                _ => DrawingColor.FromArgb(148, 163, 184)
            };

            using var halo = new SolidBrush(DrawingColor.FromArgb(55, c));
            using var core = new SolidBrush(c);
            e.Graphics.FillEllipse(halo, x - 2, y - 2, d + 4, d + 4);
            e.Graphics.FillEllipse(core, x, y, d, d);
        }

        private void LoadBar_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 1, Math.Max(1, _loadBar.Width - 1), Math.Max(6, _loadBar.Height - 2));

            using var bg = new SolidBrush(DrawingColor.FromArgb(226, 232, 240));
            g.FillRectangle(bg, rect);

            double ratio = Math.Min(1.0, _barVal / _barMax);
            int w = (int)Math.Round(rect.Width * ratio);
            DrawingColor fill = (_state == MotorRunState.Fault || _barVal >= _faultAt)
                ? DrawingColor.FromArgb(220, 38, 38)
                : (_state == MotorRunState.Warning || _barVal >= _warnAt)
                    ? DrawingColor.FromArgb(245, 158, 11)
                    : _state == MotorRunState.Actuating
                        ? DrawingColor.FromArgb(37, 99, 235)
                        : DrawingColor.FromArgb(22, 163, 74);

            if (w > 0)
            {
                using var br = new SolidBrush(fill);
                g.FillRectangle(br, rect.X, rect.Y, w, rect.Height);
            }

            if (_faultAt > 0 && _faultAt < _barMax)
            {
                int mx = rect.X + (int)Math.Round(rect.Width * (_faultAt / _barMax));
                using var pen = new Pen(DrawingColor.FromArgb(185, 28, 28), 1.8F);
                g.DrawLine(pen, mx, rect.Y - 1, mx, rect.Bottom + 1);
            }

            using var border = new Pen(DrawingColor.FromArgb(203, 213, 225), 1F);
            g.DrawRectangle(border, rect);
        }
    }
}
