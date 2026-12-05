using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ColorSortHMI.Controls;
using ColorSortHMI.Models;
using DrawingColor = System.Drawing.Color;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace ColorSortHMI
{
    public partial class MainForm
    {
        private const double SERVO_WARN_MA = 900.0;
        private const double SERVO_JAM_MA = 1200.0;
        private const double SERVO_SCALE_MAX_MA = 2000.0;
        private const double CONVEYOR_MAX_RPM = 120.0;

        // Điều khiển nhanh & 3 thẻ trạng thái động cơ trên Tab 4
        private Label _btnT4Slow = null!;
        private Label _btnT4Medium = null!;
        private Label _btnT4Fast = null!;

        private MotorStatusCard _cardConveyor = null!;
        private MotorStatusCard _cardServo1 = null!;
        private MotorStatusCard _cardServo2 = null!;

        private readonly MotorTelemetryState _motorState = new();
        private readonly Stopwatch _conveyorUptime = new();
        private WinFormsTimer? _motorUiTimer;

        private bool _isEStopActive;
        private double _servo1PeakMa;
        private double _servo2PeakMa;
        private int _servo1PushCount;
        private int _servo2PushCount;
        private DateTime _servo1BusyUntil = DateTime.MinValue;
        private DateTime _servo2BusyUntil = DateTime.MinValue;

        // Dùng để tự tính RPM từ chuỗi góc AS5600 nếu ESP32 không gửi trường RPM riêng
        private double? _prevAs5600Deg;
        private DateTime _prevAs5600Time = DateTime.MinValue;

        // --------------------------------------------------------------------
        // TAB 4: GIÁM SÁT ĐỘNG CƠ + 4 BIỂU ĐỒ
        // --------------------------------------------------------------------
        private void BuildTelemetryTab(TabPage tab)
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(8),
                BackColor = DrawingColor.FromArgb(242, 245, 249)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));  // Thanh điều khiển & trạng thái nhận dữ liệu
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 178F)); // 3 Thẻ trạng thái các động cơ
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 4 Biểu đồ thời gian thực

            // 1. Thanh điều khiển động cơ + trạng thái Telemetry
            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = DrawingColor.White,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 5, 10, 5),
                Margin = new Padding(4, 2, 4, 4)
            };

            var headerGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 75F));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 1, 0, 0)
            };

            _btnT4Slow = CreateSpeedIndicator("CHẬM");
            _btnT4Medium = CreateSpeedIndicator("VỪA");
            _btnT4Fast = CreateSpeedIndicator("NHANH");
            flow.Controls.Add(new Label { Text = "Công tắc vật lý:", AutoSize = true, Padding = new Padding(0, 6, 8, 0) });
            flow.Controls.AddRange(new Control[] { _btnT4Slow, _btnT4Medium, _btnT4Fast });

            lblTelemetryStatus = new Label
            {
                Text = "Đang chờ dữ liệu ESP32...",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = DrawingColor.DarkOrange,
                Font = new Font("Segoe UI", 8.6f, FontStyle.Bold)
            };

            headerGrid.Controls.Add(flow, 0, 0);
            headerGrid.Controls.Add(lblTelemetryStatus, 1, 0);
            header.Controls.Add(headerGrid);

            // 2. Khu vực 3 thẻ thông tin trạng thái động cơ
            var motorRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4)
            };
            motorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            motorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            motorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));

            _cardConveyor = new MotorStatusCard(
                "ĐỘNG CƠ BĂNG TẢI (TMC2209 + AS5600)",
                new[] { "Góc trục AS5600", "Chế độ tốc độ", "Thời gian chạy", "Tình trạng trục" });
            _cardConveyor.Dock = DockStyle.Fill;
            _cardConveyor.ConfigureScale(CONVEYOR_MAX_RPM, CONVEYOR_MAX_RPM * 0.85, CONVEYOR_MAX_RPM * 0.98);

            _cardServo1 = new MotorStatusCard(
                "SERVO 1 — VÀNG (INA 0x40)",
                new[] { "Góc hiện tại", "Dòng đỉnh (Peak)", "Số lần đẩy", "Tình trạng cơ khí" });
            _cardServo1.Dock = DockStyle.Fill;
            _cardServo1.ConfigureScale(SERVO_SCALE_MAX_MA, SERVO_WARN_MA, SERVO_JAM_MA);

            _cardServo2 = new MotorStatusCard(
                "SERVO 2 — XANH (INA 0x41)",
                new[] { "Góc hiện tại", "Dòng đỉnh (Peak)", "Số lần đẩy", "Tình trạng cơ khí" });
            _cardServo2.Dock = DockStyle.Fill;
            _cardServo2.ConfigureScale(SERVO_SCALE_MAX_MA, SERVO_WARN_MA, SERVO_JAM_MA);

            motorRow.Controls.Add(_cardConveyor, 0, 0);
            motorRow.Controls.Add(_cardServo1, 1, 0);
            motorRow.Controls.Add(_cardServo2, 2, 0);

            // 3. Lưới 2x2 chứa 4 biểu đồ thời gian thực
            var chartGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0)
            };
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            chartGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            chartGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            chartAs5600 = new TelemetryChartPanel("AS5600 – Tốc độ trục thực tế", "RPM", DrawingColor.FromArgb(30, 120, 190), false)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            chartIr1 = new TelemetryChartPanel("CẢM BIẾN IR 1 – Trạng thái", "logic", DrawingColor.FromArgb(220, 75, 65), true)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            chartIr2 = new TelemetryChartPanel("CẢM BIẾN IR 2 – Trạng thái", "logic", DrawingColor.FromArgb(225, 160, 35), true)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            chartIr3 = new TelemetryChartPanel("CẢM BIẾN IR 3 – Đầu vào trước camera", "logic", DrawingColor.FromArgb(40, 150, 100), true)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };

            chartGrid.Controls.Add(chartAs5600, 0, 0);
            chartGrid.Controls.Add(chartIr1, 1, 0);
            chartGrid.Controls.Add(chartIr2, 0, 1);
            chartGrid.Controls.Add(chartIr3, 1, 1);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(motorRow, 0, 1);
            root.Controls.Add(chartGrid, 0, 2);
            tab.Controls.Add(root);

            UpdateMotorStatusCards();

            _motorUiTimer?.Dispose();
            _motorUiTimer = new WinFormsTimer { Interval = 400 };
            _motorUiTimer.Tick += (_, _) => { UpdateMotorStatusCards(); CheckQueueFreshness(); };
            _motorUiTimer.Start();
        }

        // --------------------------------------------------------------------
        // HÀNH ĐỘNG ĐIỀU KHIỂN ĐỘNG CƠ (DÙNG CHUNG CHO TAB 1 & TAB 4)
        // --------------------------------------------------------------------
        private void MarkServoTriggered(int servoIndex)
        {
            DateTime until = DateTime.Now.AddMilliseconds(750);
            if (servoIndex == 1)
            {
                _servo1PushCount++;
                _servo1BusyUntil = until;
            }
            else if (servoIndex == 2)
            {
                _servo2PushCount++;
                _servo2BusyUntil = until;
            }
            RunOnUi(UpdateMotorStatusCards);
        }

        private void SyncMotorEventsFromReply(string line)
        {
            if (line == "STATE:RUN")
            {
                _isEStopActive = false;
                _motorState.ConveyorRunning = true;
                _conveyorUptime.Start();
            }
            else if (line == "STATE:STOP")
            {
                _motorState.ConveyorRunning = false;
                _conveyorUptime.Stop();
            }
            else if (line is "ACK:RESET" or "ACK:CLEAR" or "ACK:STOP_RESET")
            {
                _isEStopActive = false; _motorState.JamCode = 0;
                _servo1PeakMa = _servo2PeakMa = 0;
                _servo1BusyUntil = _servo2BusyUntil = DateTime.MinValue;
                // Keep push counts, uptime, historical production and DONE totals.
            }
            else if (line.StartsWith("WARN:JAM_S1", StringComparison.OrdinalIgnoreCase))
                _motorState.JamCode = 1;
            else if (line.StartsWith("WARN:JAM_S2", StringComparison.OrdinalIgnoreCase))
                _motorState.JamCode = 2;
            else if (line.StartsWith("WARN:CONV_STALL", StringComparison.OrdinalIgnoreCase))
                _motorState.JamCode = 3;
            else if (line is "PUSH:1" or "ACK:TEST1") MarkServoTriggered(1);
            else if (line is "PUSH:2" or "ACK:TEST2") MarkServoTriggered(2);
            else if (line is "DONE:Y" or "DONE:TEST1")
                _servo1BusyUntil = DateTime.MinValue;
            else if (line is "DONE:B" or "DONE:TEST2")
                _servo2BusyUntil = DateTime.MinValue;

            RunOnUi(UpdateMotorStatusCards);
        }

        // --------------------------------------------------------------------
        // GIẢI MÃ TELEMETRY: HỖ TRỢ CẢ FRAME CŨ (AS5600/IR1-3) VÀ FRAME ĐỘNG CƠ MỞ RỘNG
        // --------------------------------------------------------------------
        private bool TryHandleTelemetry(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;

            string normalized = line.Trim();
            if (normalized.StartsWith("TELEM:", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring("TELEM:".Length).Trim();

            double? angle = null, ir1 = null, ir2 = null, ir3 = null;
            double? rpm = null, i1 = null, i2 = null, s1Angle = null, s2Angle = null;
            double? v1Bus = null, v2Bus = null, pk1 = null, pk2 = null;
            bool? ina1Ok = null, ina2Ok = null;
            int? jam = null;
            bool? runFlag = null, asOk = null, lockFlag = null;
            double? raw = null, angleDeg = null, hz = null, start = null, stop = null, meters = null;
            string? spdMode = null;

            string[] tokens = normalized.Split(new[] { ',', ';', '|', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 5 && tokens[0].Equals("SENSOR", StringComparison.OrdinalIgnoreCase))
            {
                if (TryNumber(tokens[1], out double a) &&
                    TryNumber(tokens[2], out double v1) &&
                    TryNumber(tokens[3], out double v2) &&
                    TryNumber(tokens[4], out double v3))
                {
                    angle = a; ir1 = NormalizeIr(v1); ir2 = NormalizeIr(v2); ir3 = NormalizeIr(v3);
                }
            }
            else
            {
                foreach (string token in tokens)
                {
                    int sep = token.IndexOfAny(new[] { ':', '=' });
                    if (sep <= 0 || sep == token.Length - 1) continue;
                    string key = token.Substring(0, sep).Trim().ToUpperInvariant();
                    string val = token.Substring(sep + 1).Trim();

                    if (key is "SPD" or "SPEED")
                    {
                        spdMode = val.ToUpperInvariant();
                        continue;
                    }
                    if (!TryNumber(val, out double num)) continue;

                    switch (key)
                    {
                        case "AS5600" or "ANGLE": angle = num; break;
                        case "RAW": raw = num; break;
                        case "ANGLE_DEG": angleDeg = num; break;
                        case "ASOK": asOk = num == 1; break;
                        case "HZ": hz = num; break;
                        case "START": start = num; break;
                        case "STOP": stop = num; break;
                        case "LOCK": lockFlag = num == 1; break;
                        case "M_MIN": meters = num; break;
                        case "IR1" or "IR_1" or "IR_SENSOR1": ir1 = NormalizeIr(num); break;
                        case "IR2" or "IR_2" or "IR_SENSOR2": ir2 = NormalizeIr(num); break;
                        case "IR3" or "IR_3" or "IR_SENSOR3": ir3 = NormalizeIr(num); break;
                        case "RPM" or "CONV_RPM": rpm = num; break;
                        case "I1" or "S1_MA" or "SERVO1_MA": i1 = num; break;
                        case "I2" or "S2_MA" or "SERVO2_MA": i2 = num; break;
                        case "S1" or "S1A" or "SERVO1": s1Angle = num; break;
                        case "S2" or "S2A" or "SERVO2": s2Angle = num; break;
                        case "INA1OK": ina1Ok = num == 1; break;
                        case "INA2OK": ina2Ok = num == 1; break;
                        case "V1": v1Bus = num; break;
                        case "V2": v2Bus = num; break;
                        case "PK1": pk1 = num; break;
                        case "PK2": pk2 = num; break;
                        case "JAM": jam = (int)Math.Round(num); break;
                        case "RUN" or "CONV" or "M1": runFlag = num >= 0.5; break;
                    }
                }
            }

            bool hasAny = angle.HasValue || ir1.HasValue || ir2.HasValue || ir3.HasValue ||
                          rpm.HasValue || i1.HasValue || i2.HasValue || s1Angle.HasValue || s2Angle.HasValue;
            if (!hasAny) return false;

            DateTime now = DateTime.Now;
            if (angle.HasValue)
            {
                _motorState.As5600Raw = angle.Value;
                double deg = angle.Value > 360.0 ? (angle.Value % 4096.0) * 360.0 / 4096.0 : angle.Value;
                _motorState.As5600Deg = deg;

                if (!rpm.HasValue && _prevAs5600Deg.HasValue)
                {
                    double dt = (now - _prevAs5600Time).TotalSeconds;
                    if (dt > 0.02 && dt < 2.0)
                    {
                        double delta = deg - _prevAs5600Deg.Value;
                        if (delta > 180) delta -= 360;
                        if (delta < -180) delta += 360;
                        double instRpm = Math.Abs(delta) / 360.0 * (60.0 / dt);
                        _motorState.ConveyorRpm = _motorState.ConveyorRpm * 0.65 + instRpm * 0.35;
                    }
                }
                _prevAs5600Deg = deg;
                _prevAs5600Time = now;
            }

            if (raw.HasValue) _motorState.As5600Raw = raw.Value;
            if (angleDeg.HasValue) _motorState.As5600Deg = angleDeg.Value;
            if (rpm.HasValue) _motorState.ConveyorRpm = rpm.Value;
            if (asOk.HasValue) _motorState.As5600Valid = asOk.Value && rpm.HasValue && raw.HasValue && angleDeg.HasValue;
            else if (angle.HasValue || rpm.HasValue) _motorState.As5600Valid = true;
            if (!_motorState.As5600Valid) _motorState.ConveyorRpm = 0;
            if (hz.HasValue) _motorState.StepHz = (int)hz.Value;
            if (start.HasValue) _motorState.StartPressed = start.Value == 1;
            if (stop.HasValue) _motorState.StopPressed = stop.Value == 1;
            if (asOk.HasValue) _motorState.BeltMetersPerMinute = meters;
            if (lockFlag.HasValue) _isEStopActive = lockFlag.Value;
            if (ir1.HasValue) _motorState.Ir1 = (int)ir1.Value;
            if (ir2.HasValue) _motorState.Ir2 = (int)ir2.Value;
            if (ir3.HasValue) _motorState.Ir3 = (int)ir3.Value;
            // Each full frame independently marks availability. Missing channels never show stale current.
            _motorState.Ina1Valid = ina1Ok != false && i1.HasValue && double.IsFinite(i1.Value);
            _motorState.Ina2Valid = ina2Ok != false && i2.HasValue && double.IsFinite(i2.Value);
            _motorState.Servo1BusV = _motorState.Ina1Valid && v1Bus.HasValue && double.IsFinite(v1Bus.Value) ? v1Bus : null;
            _motorState.Servo2BusV = _motorState.Ina2Valid && v2Bus.HasValue && double.IsFinite(v2Bus.Value) ? v2Bus : null;
            if (_motorState.Ina1Valid) {
                _motorState.Servo1CurrentMa = i1!.Value;
                _servo1PeakMa = Math.Max(_servo1PeakMa, Math.Max(Math.Abs(i1.Value), pk1.HasValue && double.IsFinite(pk1.Value) ? pk1.Value : 0));
            } else _motorState.Servo1CurrentMa = 0;
            if (_motorState.Ina2Valid) {
                _motorState.Servo2CurrentMa = i2!.Value;
                _servo2PeakMa = Math.Max(_servo2PeakMa, Math.Max(Math.Abs(i2.Value), pk2.HasValue && double.IsFinite(pk2.Value) ? pk2.Value : 0));
            } else _motorState.Servo2CurrentMa = 0;
            if (s1Angle.HasValue) _motorState.Servo1AngleDeg = s1Angle.Value;
            if (s2Angle.HasValue) _motorState.Servo2AngleDeg = s2Angle.Value;
            if (jam.HasValue) _motorState.JamCode = jam.Value;
            if (!string.IsNullOrEmpty(spdMode)) _motorState.SpeedMode = spdMode;
            if (runFlag.HasValue)
            {
                _motorState.ConveyorRunning = runFlag.Value;
                _isConveyorRunning = runFlag.Value;
                if (runFlag.Value) _conveyorUptime.Start(); else _conveyorUptime.Stop();
            }

            _motorState.LastUpdated = now;

            RunOnUi(() =>
            {
                if (_motorState.As5600Valid && rpm.HasValue) chartAs5600.AddSample(rpm.Value);
                if (ir1.HasValue) chartIr1.AddSample(ir1.Value);
                if (ir2.HasValue) chartIr2.AddSample(ir2.Value);
                if (ir3.HasValue) chartIr3.AddSample(ir3.Value);

                if (!string.IsNullOrEmpty(spdMode)) UpdateSpeedButtons(spdMode);
                UpdateConveyorBadge();
                if (_lblHardware is not null && _serial.IsConnected)
                    _lblHardware.Text = $"IR3={_motorState.Ir3} | {SpeedText(_motorState.SpeedMode)} {_motorState.StepHz}Hz | " +
                        (_motorState.As5600Valid ? $"{_motorState.ConveyorRpm:F1} RPM" : "AS5600: mất tín hiệu") +
                        $" | START={(_motorState.StartPressed?1:0)} STOP={(_motorState.StopPressed?1:0)}";
                lblTelemetryStatus.Text = $"ĐANG NHẬN DỮ LIỆU  |  {now:HH:mm:ss}";
                lblTelemetryStatus.ForeColor = DrawingColor.FromArgb(34, 139, 80);
                UpdateMotorStatusCards();
            });
            return true;
        }

        // --------------------------------------------------------------------
        // CẬP NHẬT 3 THẺ TRẠNG THÁI ĐỘNG CƠ
        // --------------------------------------------------------------------
        private void UpdateMotorStatusCards()
        {
            if (_cardConveyor == null || IsDisposed) return;

            bool hasData = _motorState.LastUpdated != DateTime.MinValue;
            bool isFresh = _serial.IsConnected && hasData && (DateTime.Now - _motorState.LastUpdated).TotalSeconds <= 3.0;
            bool asFresh = isFresh && _motorState.As5600Valid;
            bool isRunning = _isConveyorRunning || _motorState.ConveyorRunning;

            // 1. Thẻ Động cơ Băng tải
            MotorRunState cState;
            string cBadge, cShaft;
            DrawingColor cShaftColor = DrawingColor.FromArgb(21, 128, 61);

            if (!_serial.IsConnected || !isFresh)
            {
                cState = MotorRunState.Offline; cBadge = "CHỜ TELEMETRY"; cShaft = "Không có dữ liệu mới";
                cShaftColor = DrawingColor.FromArgb(100, 116, 139);
                UpdateSpeedButtons("UNKNOWN");
            }
            else if (_isEStopActive)
            {
                cState = MotorRunState.Fault; cBadge = "KHÓA / LỖI"; cShaft = "Dừng, cần reset";
                cShaftColor = DrawingColor.FromArgb(185, 28, 28);
            }
            else if (_motorState.JamCode == 3)
            {
                cState = MotorRunState.Fault; cBadge = "KẸT TRỤC"; cShaft = "Trượt / Kẹt AS5600";
                cShaftColor = DrawingColor.FromArgb(185, 28, 28);
            }
            else if (!asFresh)
            {
                cState = MotorRunState.Warning; cBadge = "AS5600 CHƯA ĐO"; cShaft = "Kiểm tra I2C / nam châm";
                cShaftColor = DrawingColor.DarkOrange;
            }
            else if (isRunning && asFresh && _motorState.ConveyorRpm < 0.3)
            {
                cState = MotorRunState.Warning; cBadge = "CHƯA THẤY TRỤC QUAY"; cShaft = "Kiểm tra chuyển động / encoder"; cShaftColor = DrawingColor.DarkOrange;
            }
            else if (isRunning)
            {
                cState = MotorRunState.Running; cBadge = "ĐANG CHẠY"; cShaft = "Quay ổn định";
            }
            else
            {
                cState = MotorRunState.Stopped; cBadge = "ĐANG DỪNG"; cShaft = "Trục đứng yên";
                cShaftColor = DrawingColor.FromArgb(71, 85, 105);
            }

            _cardConveyor.UpdateStatus(
                cState, cBadge,
                asFresh ? $"{_motorState.ConveyorRpm:F1} RPM" : "— RPM",
                asFresh && _motorState.BeltMetersPerMinute.HasValue ? $"{_motorState.BeltMetersPerMinute.Value:F2} m/phút" : "Tốc độ trục đo AS5600",
                asFresh ? _motorState.ConveyorRpm : 0,
                asFresh ? $"{_motorState.As5600Deg:F1}° ({_motorState.As5600Raw:F0})" : "—",
                isFresh ? $"{SpeedText(_motorState.SpeedMode)} · {_motorState.StepHz} Hz" : "—",
                _conveyorUptime.Elapsed.ToString(@"hh\:mm\:ss"),
                cShaft, cShaftColor);

            // 2. Thẻ Servo Đẩy 1 (Máng Vàng)
            RenderServoStatus(_cardServo1, isFresh, _motorState.Ina1Valid, _motorState.Servo1BusV,
                _motorState.Servo1CurrentMa, _servo1PeakMa, _motorState.Servo1AngleDeg, _servo1PushCount,
                isJam: _motorState.JamCode == 1,
                isBusy: _queueSnapshot is not null && _queueSnapshot.A1 != '-');

            // 3. Thẻ Servo Đẩy 2 (Máng Xanh)
            RenderServoStatus(_cardServo2, isFresh, _motorState.Ina2Valid, _motorState.Servo2BusV,
                _motorState.Servo2CurrentMa, _servo2PeakMa, _motorState.Servo2AngleDeg, _servo2PushCount,
                isJam: _motorState.JamCode == 2,
                isBusy: _queueSnapshot is not null && _queueSnapshot.A2 != '-');

            if (hasData && !isFresh)
            {
                lblTelemetryStatus.Text = "MẤT TÍN HIỆU TELEMETRY (>3s)";
                lblTelemetryStatus.ForeColor = DrawingColor.DarkOrange;
            }
        }

        private void RenderServoStatus(
            MotorStatusCard card, bool isFresh, bool inaValid, double? busV,
            double currentMa, double peakMa, double angleDeg, int pushCount,
            bool isJam, bool isBusy)
        {
            MotorRunState st;
            string badge, mech;
            DrawingColor mechColor = DrawingColor.FromArgb(21, 128, 61);

            bool currentFresh = isFresh && inaValid;
            if (!isFresh)
            {
                st = MotorRunState.Offline; badge = "CHỜ DỮ LIỆU"; mech = "Chưa có dữ liệu WiFi mới";
                mechColor = DrawingColor.FromArgb(100, 116, 139);
            }
            else if (_isEStopActive)
            {
                st = MotorRunState.Fault; badge = "DỪNG / LỖI"; mech = "Đã ngắt lệnh đẩy";
                mechColor = DrawingColor.FromArgb(185, 28, 28);
            }
            else if (isJam)
            {
                st = MotorRunState.Fault; badge = "CẢNH BÁO KẸT"; mech = "ESP32 báo kẹt";
                mechColor = DrawingColor.FromArgb(185, 28, 28);
            }
            else if (currentFresh && Math.Abs(currentMa) >= SERVO_WARN_MA)
            {
                st = MotorRunState.Warning; badge = "DÒNG CAO";
                mech = Math.Abs(currentMa) >= SERVO_JAM_MA ? "≥ 1200 mA (tham khảo)" : "≥ 900 mA (tham khảo)";
                mechColor = DrawingColor.FromArgb(180, 83, 9);
            }
            else if (isBusy)
            {
                st = MotorRunState.Actuating; badge = "ĐANG XỬ LÝ"; mech = "Chờ delay / đẩy / trở về";
                mechColor = DrawingColor.FromArgb(29, 78, 216);
            }
            else
            {
                st = MotorRunState.Running; badge = "SẴN SÀNG";
                mech = isFresh ? "Bình thường" : "Sẵn sàng (chờ gói tin)";
            }

            double shownAngle = angleDeg;
            string primary = currentFresh ? $"{currentMa:F1} mA" : "— mA";
            string subInfo = !isFresh ? "Chờ WiFi" : !inaValid ? "INA219: mất / lỗi" : busV.HasValue
                ? $"{busV.Value:F2} V · {busV.Value * currentMa / 1000.0:F2} W" : "INA219: OK";
            double barVal = currentFresh ? Math.Abs(currentMa) : 0;

            card.UpdateStatus(
                st, badge, primary, subInfo, barVal,
                isFresh ? $"{shownAngle:F0}° (lệnh)" : "—",
                currentFresh ? $"{peakMa:F0} mA" : "-- mA",
                $"{pushCount} lần",
                mech, mechColor);
        }

        private static string SpeedText(string mode) => mode switch
        {
            "SLOW" => "CHẬM", "MEDIUM" => "VỪA", "FAST" => "NHANH", "INVALID" => "LỖI CÔNG TẮC", _ => "—"
        };
        private void UpdateSpeedButtons(string mode)
        {
            void Set(Label b, bool selected)
            {
                b.BackColor = selected ? DrawingColor.FromArgb(37, 99, 235) : DrawingColor.FromArgb(226, 232, 240);
                b.ForeColor = selected ? DrawingColor.White : DrawingColor.FromArgb(30, 41, 59);
            }
            Set(_btnT4Slow, mode == "SLOW"); Set(_btnT4Medium, mode == "MEDIUM"); Set(_btnT4Fast, mode == "FAST");
        }

        private static Label CreateSpeedIndicator(string text) => new Label
        {
            Text = text, Width = 70, Height = 29, TextAlign = ContentAlignment.MiddleCenter,
            BackColor = DrawingColor.FromArgb(226, 232, 240), ForeColor = DrawingColor.FromArgb(30, 41, 59),
            Font = new Font("Segoe UI", 8.2F, FontStyle.Bold), Margin = new Padding(0, 0, 5, 0)
        };
    }
}
