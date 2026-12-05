using System;
using System.Drawing;
using System.Windows.Forms;
using ColorSortHMI.Controls;
using ColorSortHMI.Models;

namespace ColorSortHMI
{
    public partial class MainForm
    {
        private QueueTelemetrySnapshot? _queueSnapshot;
        // Camera worker and TCP receive loop share these fields only under _sortDispatchGate.
        private int _inputCredits;
        private DateTime _inputFrameUtc = DateTime.MinValue;
        private bool _awaitColorSnapshot, _colorReplyReceived, _stopResetRequested;
        private uint? _lastResetEpoch;
        private Label _lblEntry = null!, _lblHardware = null!;

        private void AcceptInputFrame(QueueTelemetrySnapshot snapshot)
        {
            bool recoveredReset = false;
            lock (_sortDispatchGate)
            {
                // A physical STOP may occur during a WiFi disconnect. The next snapshot
                // reconciles cancelled work without touching historical counters.
                if (_lastResetEpoch.HasValue && _lastResetEpoch.Value != snapshot.ResetEpoch)
                {
                    _stats.ClearInFlight();
                    _awaitColorSnapshot = _colorReplyReceived = _stopResetRequested = false;
                    recoveredReset = true;
                }
                _lastResetEpoch = snapshot.ResetEpoch;
                _inputCredits = snapshot.Q0;
                _inputFrameUtc = DateTime.UtcNow;
                if (_awaitColorSnapshot && _colorReplyReceived)
                { _awaitColorSnapshot = false; _colorReplyReceived = false; }
                _isConveyorRunning = snapshot.Running;
            }
            if (recoveredReset)
            {
                _motorState.JamCode = 0;
                _servo1PeakMa = _servo2PeakMa = 0;
                _servo1BusyUntil = _servo2BusyUntil = DateTime.MinValue;
                UpdateStatsUi();
            }
        }
        private void ResetInputFrame()
        {
            lock (_sortDispatchGate)
            {
                _inputCredits = 0; _inputFrameUtc = DateTime.MinValue;
                _awaitColorSnapshot = _colorReplyReceived = _stopResetRequested = false;
            }
        }
        private DateTime _lastQueueUtc = DateTime.MinValue;
        private Label _lblQueueStatus = null!, _lblQ1 = null!, _lblQ2 = null!, _lblQueueActive = null!, _lblSensorGates = null!;
        private QueueStrip _stripQ1 = null!, _stripQ2 = null!;

        private GroupBox BuildQueueMonitor()
        {
            var group = new GroupBox
            {
                Text = "Hàng đợi FIFO thực tế trên ESP32 (WiFi)",
                Location = new Point(12, 396), Size = new Size(660, 205), BackColor = Color.White
            };
            Label Line(string text, int y, bool bold = false) => new Label
            {
                Text = text, Location = new Point(10, y), Size = new Size(640, 18),
                Font = new Font("Segoe UI", 8.5f, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = Color.FromArgb(45, 55, 70), AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            QueueStrip Strip(int y, string name) => new QueueStrip
            {
                Location = new Point(10, y), Size = new Size(640, 22), AccessibleName = name,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lblQueueStatus = Line("Chưa kết nối ESP32 | Y: Vàng, B: Xanh, R: Đỏ", 19);
            _lblEntry = Line("IR3 đầu vào: —  |  Đã vào: —  |  Chờ camera (Q0): —", 40, true);
            _lblQ1 = Line("Q1 · Chờ Sensor 1: — / 32  |  Ô bên trái ra trước", 65, true);
            _stripQ1 = Strip(84, "FIFO Q1, vật đến Sensor 1");
            _lblQ2 = Line("Q2 · Chờ Sensor 2: — / 32  |  Ô bên trái ra trước", 110, true);
            _stripQ2 = Strip(129, "FIFO Q2, vật đến Sensor 2");
            _lblQueueActive = Line("Servo 1: —  |  Servo 2: —", 158);
            _lblSensorGates = Line("IR1: —  |  IR2: —", 178);
            group.Controls.AddRange(new Control[] { _lblQueueStatus, _lblEntry, _lblQ1, _stripQ1, _lblQ2, _stripQ2, _lblQueueActive, _lblSensorGates });
            return group;
        }

        // All queue UI mutations are on the WinForms UI thread.
        private void AcceptQueueSnapshot(QueueTelemetrySnapshot snapshot)
        {
            _queueSnapshot = snapshot;
            _lastQueueUtc = DateTime.UtcNow;
            _lblQueueStatus.Text = $"Đồng bộ {DateTime.Now:HH:mm:ss}  |  Y: Vàng, B: Xanh, R: Đỏ";
            _lblQueueStatus.ForeColor = Color.SeaGreen;
            _lblEntry.Text = $"Đã vào: {snapshot.Entered}  |  Q0: {snapshot.Q0}/32  |  Đã gán màu: {snapshot.Classified}  |  Hủy Q0: {snapshot.DroppedUnclassified}";
            _lblQ1.Text = $"Q1 · Chờ Sensor 1: {snapshot.Q1.Length} / 32  |  Ô bên trái ra trước";
            _lblQ2.Text = $"Q2 · Chờ Sensor 2: {snapshot.Q2.Length} / 32  |  Ô bên trái ra trước";
            _stripQ1.SetItems(snapshot.Q1);
            _stripQ2.SetItems(snapshot.Q2);
            _lblQueueActive.Text = $"Servo 1: {ActiveText(snapshot.A1, snapshot.Phase1)}  |  Servo 2: {ActiveText(snapshot.A2, snapshot.Phase2)}";
            _lblSensorGates.Text = $"IR1: {GateText(snapshot.Gate1)}  |  IR2: {GateText(snapshot.Gate2)}";
            UpdateQueueKpi();
        }

        private static string GateText(bool? blocked) => blocked == true ? "Đang khóa" : blocked == false ? "Nhận tín hiệu" : "—";
        private static string ActiveText(char code, int? phase) => phase switch
        {
            3 => "Chờ Delay",
            1 => "Đang đẩy",
            2 => "Đang về",
            _ => ActiveText(code)
        };
        private static string ActiveText(char code) => code switch
        {
            'Y' => "Đang xử lý vàng",
            'B' => "Đang xử lý xanh",
            'T' => "Đang test",
            _ => "Rảnh"
        };

        private void UpdateQueueKpi()
        {
            string pending = _queueSnapshot is null ? "—" : _queueSnapshot.Pending.ToString();
            lblKpiQueue.Text = $"CHỜ / DONE\n{pending} / {_stats.ConfirmedDoneCount}";
        }

        private void ResetQueueMonitor(bool stale = false)
        {
            _queueSnapshot = null;
            _lastQueueUtc = DateTime.MinValue;
            _lblQueueStatus.Text = !_serial.IsConnected ? "Mất / chưa kết nối WiFi — chưa có dữ liệu FIFO"
                : stale ? "Mất dữ liệu FIFO (>3 giây) — kiểm tra WiFi / firmware"
                : "Đã kết nối — chờ bản tin FIFO (cần firmware mới)";
            _lblQueueStatus.ForeColor = Color.DarkOrange;
            _lblEntry.Text = "Đã vào: —  |  Chờ camera Q0: —  |  Đã gán màu: —";
            _lblQ1.Text = "Q1 · Chờ Sensor 1: — / 32  |  Ô bên trái ra trước";
            _lblQ2.Text = "Q2 · Chờ Sensor 2: — / 32  |  Ô bên trái ra trước";
            _stripQ1.SetItems(null);
            _stripQ2.SetItems(null);
            _lblQueueActive.Text = "Servo 1: —  |  Servo 2: —";
            _lblSensorGates.Text = "IR1: —  |  IR2: —";
            if (_lblHardware is not null) _lblHardware.Text = "IR3: —  |  Công tắc: —  |  RPM: —  |  START/STOP: —";
            UpdateQueueKpi();
        }

        private void CheckQueueFreshness()
        {
            if (_queueSnapshot is not null && (!_serial.IsConnected || (DateTime.UtcNow - _lastQueueUtc).TotalSeconds > 3))
                ResetQueueMonitor(stale: true);
        }
    }
}
