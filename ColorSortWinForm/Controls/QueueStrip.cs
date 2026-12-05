using System;
using System.Drawing;
using System.Windows.Forms;
using ColorSortHMI.Models;

namespace ColorSortHMI.Controls
{
    // Draw all 32 positions. The leftmost filled cell is the FIFO head.
    public sealed class QueueStrip : Control
    {
        private string? _items;
        public QueueStrip()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 8f, FontStyle.Bold);
        }

        public void SetItems(string? items)
        {
            if (_items == items) return;
            _items = items;
            AccessibleDescription = items is null ? "Chưa có dữ liệu" : items.Length == 0 ? "Hàng đợi trống" : items;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_items is null)
            {
                TextRenderer.DrawText(e.Graphics, "—  Chưa có dữ liệu FIFO", Font, ClientRectangle, Color.DimGray,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }
            int cell = Math.Max(1, Width / QueueTelemetrySnapshot.Capacity);
            for (int i = 0; i < QueueTelemetrySnapshot.Capacity; i++)
            {
                char c = i < _items.Length ? _items[i] : ' ';
                var rect = new Rectangle(i * cell, 1, Math.Max(1, cell - 3), Math.Max(1, Height - 3));
                Color bg = c switch
                {
                    'Y' => Color.FromArgb(255, 218, 80),
                    'B' => Color.FromArgb(37, 99, 235),
                    'R' => Color.FromArgb(220, 53, 69),
                    _ => Color.FromArgb(232, 237, 243)
                };
                using var brush = new SolidBrush(bg);
                e.Graphics.FillRectangle(brush, rect);
                e.Graphics.DrawRectangle(Pens.LightGray, rect);
                if (c != ' ')
                    TextRenderer.DrawText(e.Graphics, c.ToString(), Font, rect,
                        c == 'Y' ? Color.FromArgb(65, 48, 0) : Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
    }
}
