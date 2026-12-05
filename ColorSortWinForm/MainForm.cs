using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ColorSortHMI.Controls;
using ColorSortHMI.Models;
using ColorSortHMI.Services;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using DrawingColor = System.Drawing.Color;
using DrawingPoint = System.Drawing.Point;
using DrawingSize = System.Drawing.Size;

namespace ColorSortHMI
{
    public partial class MainForm : Form
    {
        // ====================================================================
        // CORE SERVICES
        // ====================================================================
        private readonly ImageProcessingService _visionService = new();
        private readonly SerialController _serial = new();
        private readonly StatisticsManager _stats = new();
        private VisionConfig _visionConfig = VisionConfig.CreateDefault();
        private ColorClassifier? _classifier;
        private VideoCapture? _capture;
        private CancellationTokenSource? _cameraCts;
        private Mat? _staticTestImage;
        private readonly object _frameLock = new();
        private Mat? _latestRawRoi;

        // Trạng thái vận hành & chống gửi lặp (đồng bộ không khóa giữa UI và Camera thread)
        private volatile bool _isConveyorRunning;
        private readonly object _sortDispatchGate = new();
        private DateTime _lastAutoSendTime = DateTime.MinValue;
        private bool _objectWasPresentLastFrame;
        private int _fpsCounter;
        private DateTime _fpsWindowStart = DateTime.Now;
        private double _currentFps;

        private volatile DetectionMode _activeDetectMode = DetectionMode.HsvClassic;
        private volatile MaskViewMode _activeMaskView = MaskViewMode.AutoBest;
        private const bool _autoSortEnabled = true;
        private float _minConfidence = 0.80f;
        private volatile int _cooldownMs = 300;

        // ====================================================================
        // TOP HEADER STATUS CONTROLS
        // ====================================================================
        private Label lblBadgeCom = null!;
        private Label lblBadgeCam = null!;
        private Label lblBadgeConveyor = null!;
        private Label lblBadgeMode = null!;
        private Label lblBadgeFps = null!;

        // ====================================================================
        // TAB 1: GIÁM SÁT & ĐIỀU KHIỂN
        // ====================================================================
        private PictureBox picCamera = null!;
        private ComboBox cboComPort = null!;
        private Button btnRefreshCom = null!;
        private Button btnConnectCom = null!;
        private ComboBox cboCameraIndex = null!;
        private Button btnToggleCamera = null!;
        private Button btnOpenTestImage = null!;
        private ComboBox cboDetectMode = null!;
        private Button btnLoadOnnx = null!;
        private Label lblModelName = null!;

        private Label lblPredColor = null!;
        private Label lblPredMeta = null!;
        private ProgressBar prgRed = null!;
        private ProgressBar prgYellow = null!;
        private ProgressBar prgBlue = null!;
        private Label lblPctRed = null!;
        private Label lblPctYellow = null!;
        private Label lblPctBlue = null!;

        private NumericUpDown numConfidence = null!;
        private NumericUpDown numCooldownMs = null!;

        private Label lblKpiRed = null!;
        private Label lblKpiYellow = null!;
        private Label lblKpiBlue = null!;
        private Label lblKpiTotal = null!;
        private Label lblKpiQueue = null!;

        private RichTextBox rtbLog = null!;

        // ====================================================================
        // TAB 2: XỬ LÝ ẢNH & HIỆU CHỈNH HSV
        // ====================================================================
        private PictureBox picRoiPreview = null!;
        private PictureBox picMaskPreview = null!;
        private ComboBox cboMaskView = null!;
        private TrackBar trkBrightness = null!;
        private TrackBar trkContrast = null!;
        private Label lblBrightnessVal = null!;
        private Label lblContrastVal = null!;
        private ComboBox cboBlurKernel = null!;
        private ComboBox cboMorphKernel = null!;
        private CheckBox chkWhiteBalance = null!;

        private CheckBox chkCenterRoi = null!;
        private bool _loadingVisionConfig;
        private NumericUpDown numRoiX = null!;
        private NumericUpDown numRoiY = null!;
        private NumericUpDown numRoiW = null!;
        private NumericUpDown numRoiH = null!;
        private NumericUpDown numMinArea = null!;

        private ComboBox cboHsvTarget = null!;
        private NumericUpDown numHMin = null!;
        private NumericUpDown numHMax = null!;
        private NumericUpDown numSMin = null!;
        private NumericUpDown numSMax = null!;
        private NumericUpDown numVMin = null!;
        private NumericUpDown numVMax = null!;
        private bool _isLoadingHsvUi;

        // ====================================================================
        // TAB 3: THỐNG KÊ & LỊCH SỬ
        // ====================================================================
        private StatsChartPanel chartPanel = null!;
        private DataGridView dgvHistory = null!;
        private ComboBox cboHistoryFilter = null!;
        private Label lblStatSummary = null!;

        // TAB 4: GIÁM SÁT ĐỘNG CƠ & CẢM BIẾN
        private TelemetryChartPanel chartAs5600 = null!;
        private TelemetryChartPanel chartIr1 = null!;
        private TelemetryChartPanel chartIr2 = null!;
        private TelemetryChartPanel chartIr3 = null!;
        private Label lblTelemetryStatus = null!;

        public MainForm()
        {
            Text = "ColorSortHMI - Hệ thống Giám sát, Xử lý ảnh & Phân loại màu sắc (ResNet18 + HSV + ESP32)";
            Size = new DrawingSize(1360, 840);
            MinimumSize = new DrawingSize(1000, 680);
            WindowState = FormWindowState.Maximized;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = DrawingColor.FromArgb(242, 245, 249);

            BuildLayout();
            WireSerialEvents();
            RefreshComPorts();
            LoadConfigToUi();
            UpdateStatsUi();

            FormClosing += MainForm_FormClosing;
        }

        // ====================================================================
        // 1. XÂY DỰNG GIAO DIỆN CHÍNH
        // ====================================================================
        private void BuildLayout()
        {
            // Header thanh trạng thái công nghiệp
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 82,
                BackColor = DrawingColor.FromArgb(24, 34, 48),
                Padding = new Padding(14, 10, 14, 10)
            };

            var lblTitle = new Label
            {
                Text = "COLORSORT HMI  |  PHÂN LOẠI 3 MÀU (ĐỎ - VÀNG - XANH)",
                ForeColor = DrawingColor.White,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                AutoSize = true,
                Location = new DrawingPoint(16, 15)
            };
            header.Controls.Add(lblTitle);

            lblBadgeCom = CreateStatusBadge("WiFi: NGẮT", DrawingColor.FromArgb(180, 50, 50), 620);
            lblBadgeCam = CreateStatusBadge("CAM: TẮT", DrawingColor.FromArgb(100, 110, 125), 755);
            lblBadgeConveyor = CreateStatusBadge("BĂNG TẢI: STOP", DrawingColor.FromArgb(185, 110, 20), 880);
            lblBadgeMode = CreateStatusBadge("MODE: HSV", DrawingColor.FromArgb(30, 120, 155), 1030);
            lblBadgeFps = CreateStatusBadge("FPS: 0.0", DrawingColor.FromArgb(55, 70, 90), 1165);

            var badges = new FlowLayoutPanel { Location = new DrawingPoint(12, 43), Height = 34, Width = 960, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, WrapContents = false };
            foreach (var badge in new[] { lblBadgeCom, lblBadgeCam, lblBadgeConveyor, lblBadgeMode, lblBadgeFps })
            {
                badge.Width = 155;
                badge.Margin = new Padding(4, 0, 4, 0);
                badges.Controls.Add(badge);
            }
            header.Controls.Add(badges);

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Padding = new DrawingPoint(16, 6)
            };

            var tabMonitor = new TabPage("1. Giám sát & nhận dạng") { BackColor = DrawingColor.FromArgb(242, 245, 249), Font = new Font("Segoe UI", 9.5f) };
            var tabVision = new TabPage("2. Xử lý ảnh & Hiệu chỉnh HSV") { BackColor = DrawingColor.FromArgb(242, 245, 249), Font = new Font("Segoe UI", 9.5f) };
            var tabStats = new TabPage("3. Thống kê, Biểu đồ & Lịch sử") { BackColor = DrawingColor.FromArgb(242, 245, 249), Font = new Font("Segoe UI", 9.5f) };
            var tabTelemetry = new TabPage("4. Giám sát động cơ") { BackColor = DrawingColor.FromArgb(242, 245, 249), Font = new Font("Segoe UI", 9.5f) };

            foreach (var page in new[] { tabMonitor, tabVision, tabStats })
            {
                page.AutoScroll = true;
                page.AutoScrollMinSize = new DrawingSize(1336, 790);
            }
            BuildMonitorTab(tabMonitor);
            BuildVisionTab(tabVision);
            BuildStatsTab(tabStats);
            BuildTelemetryTab(tabTelemetry);

            var tabTiming = new TabPage("5. Cài đặt Delay");
            BuildTimingTab(tabTiming);
            tabs.TabPages.AddRange(new[] { tabMonitor, tabVision, tabStats, tabTelemetry, tabTiming });

            Controls.Add(tabs);
            Controls.Add(header);
        }

        private static Label CreateStatusBadge(string text, DrawingColor bgColor, int x)
        {
            return new Label
            {
                Text = text,
                BackColor = bgColor,
                ForeColor = DrawingColor.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new DrawingSize(128, 28),
                Location = new DrawingPoint(x, 13)
            };
        }

        // --------------------------------------------------------------------
        // TAB 1: GIÁM SÁT & ĐIỀU KHIỂN
        // --------------------------------------------------------------------
        private void BuildMonitorTab(TabPage tab)
        {
            // Khung Camera bên trái
            var grpCam = new GroupBox
            {
                Text = "Luồng Camera & Nhận dạng trực tiếp - ROI xanh",
                Location = new DrawingPoint(12, 10),
                Size = new DrawingSize(660, 380),
                BackColor = DrawingColor.White
            };

            picCamera = new PictureBox
            {
                Location = new DrawingPoint(10, 24),
                Size = new DrawingSize(640, 300),
                BackColor = DrawingColor.FromArgb(18, 22, 28),
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            grpCam.Controls.Add(picCamera);

            // Thanh chụp nhanh thu thập Dataset cho ResNet18
            var lblCap = new Label { Text = "Lưu ảnh mẫu Dataset:", Location = new DrawingPoint(12, 338), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            var btnCapRed = new Button { Text = "+ Lưu Đỏ", Location = new DrawingPoint(155, 333), Size = new DrawingSize(95, 32), BackColor = DrawingColor.MistyRose };
            var btnCapYellow = new Button { Text = "+ Lưu Vàng", Location = new DrawingPoint(256, 333), Size = new DrawingSize(100, 32), BackColor = DrawingColor.LightGoldenrodYellow };
            var btnCapBlue = new Button { Text = "+ Lưu Xanh", Location = new DrawingPoint(362, 333), Size = new DrawingSize(100, 32), BackColor = DrawingColor.AliceBlue };
            btnOpenTestImage = new Button { Text = "Mở ảnh kiểm thử...", Location = new DrawingPoint(475, 333), Size = new DrawingSize(175, 32) };

            btnCapRed.Click += (_, _) => SaveDatasetSample("red");
            btnCapYellow.Click += (_, _) => SaveDatasetSample("yellow");
            btnCapBlue.Click += (_, _) => SaveDatasetSample("blue");
            btnOpenTestImage.Click += BtnOpenTestImage_Click;

            grpCam.Controls.AddRange(new Control[] { lblCap, btnCapRed, btnCapYellow, btnCapBlue, btnOpenTestImage });
            tab.Controls.Add(grpCam);
            var grpFifo = BuildQueueMonitor();
            tab.Controls.Add(grpFifo);

            // Cột phải: Kết nối + Nhận dạng + Điều khiển + KPI
            int rx = 684;
            int rw = 640;

            // 1. Nhóm Kết nối phần cứng & AI
            var grpConn = new GroupBox
            {
                Text = "1. Kết nối ESP32, Camera & Chế độ AI",
                Location = new DrawingPoint(rx, 10),
                Size = new DrawingSize(rw, 132),
                BackColor = DrawingColor.White
            };

            grpConn.Controls.Add(new Label { Text = "IP ESP32:", Location = new DrawingPoint(12, 28), AutoSize = true });
            cboComPort = new ComboBox { Location = new DrawingPoint(92, 24), Width = 105, DropDownStyle = ComboBoxStyle.DropDown };
            btnRefreshCom = new Button { Text = "IP", Location = new DrawingPoint(203, 23), Size = new DrawingSize(62, 27) };
            btnConnectCom = new Button { Text = "Kết nối WiFi", Location = new DrawingPoint(270, 23), Size = new DrawingSize(110, 27), BackColor = DrawingColor.FromArgb(225, 242, 255) };

            grpConn.Controls.Add(new Label { Text = "Cam ID:", Location = new DrawingPoint(396, 28), AutoSize = true });
            cboCameraIndex = new ComboBox { Location = new DrawingPoint(454, 24), Width = 54, DropDownStyle = ComboBoxStyle.DropDownList };
            cboCameraIndex.Items.AddRange(new object[] { "0", "1", "2", "3" });
            cboCameraIndex.SelectedIndex = 0;
            btnToggleCamera = new Button { Text = "Mở Camera", Location = new DrawingPoint(515, 23), Size = new DrawingSize(112, 27), BackColor = DrawingColor.FromArgb(220, 248, 225) };

            grpConn.Controls.Add(new Label { Text = "Thuật toán:", Location = new DrawingPoint(12, 66), AutoSize = true });
            cboDetectMode = new ComboBox { Location = new DrawingPoint(92, 62), Width = 205, DropDownStyle = ComboBoxStyle.DropDownList };
            cboDetectMode.Items.AddRange(new object[] { "Xử lý ảnh HSV (Cổ điển)", "Mạng ResNet18 (.onnx)" });
            cboDetectMode.SelectedIndex = 0;
            cboDetectMode.SelectedIndexChanged += (_, _) =>
            {
                _activeDetectMode = cboDetectMode.SelectedIndex == 1 ? DetectionMode.ResNet18Onnx : DetectionMode.HsvClassic;
                lblBadgeMode.Text = _activeDetectMode == DetectionMode.ResNet18Onnx ? "MODE: RESNET18" : "MODE: HSV";
                ReprocessStaticImageIfLoaded();
            };

            btnLoadOnnx = new Button { Text = "Nạp Model ResNet18 (.onnx)", Location = new DrawingPoint(308, 61), Size = new DrawingSize(200, 28) };
            lblModelName = new Label { Text = "Chưa nạp .onnx", Location = new DrawingPoint(12, 100), Size = new DrawingSize(610, 22), ForeColor = DrawingColor.DimGray };

            btnRefreshCom.Click += (_, _) => RefreshComPorts();
            btnConnectCom.Click += BtnConnectCom_Click;
            btnToggleCamera.Click += BtnToggleCamera_Click;
            btnLoadOnnx.Click += BtnLoadOnnx_Click;

            grpConn.Controls.AddRange(new Control[]
            {
                cboComPort, btnRefreshCom, btnConnectCom, cboCameraIndex, btnToggleCamera,
                cboDetectMode, btnLoadOnnx, lblModelName
            });
            tab.Controls.Add(grpConn);

            // 2. Nhóm Kết quả nhận dạng trực tiếp
            var grpResult = new GroupBox
            {
                Text = "2. Kết quả phân tích màu sắc thời gian thực",
                Location = new DrawingPoint(rx, 148),
                Size = new DrawingSize(rw, 136),
                BackColor = DrawingColor.White
            };

            lblPredColor = new Label
            {
                Text = "CHỜ VẬT",
                Font = new Font("Segoe UI", 20f, FontStyle.Bold),
                ForeColor = DrawingColor.DimGray,
                Location = new DrawingPoint(14, 26),
                Size = new DrawingSize(220, 44)
            };
            lblPredMeta = new Label
            {
                Text = "Độ tin cậy: 0.0%  |  0.0 ms  |  Diện tích ROI: 0.0%",
                Location = new DrawingPoint(14, 78),
                Size = new DrawingSize(240, 44),
                ForeColor = DrawingColor.FromArgb(70, 80, 95)
            };

            grpResult.Controls.Add(new Label { Text = "Đỏ:", Location = new DrawingPoint(270, 28), AutoSize = true, ForeColor = DrawingColor.Crimson, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
            prgRed = new ProgressBar { Location = new DrawingPoint(325, 28), Size = new DrawingSize(230, 20), Maximum = 100 };
            lblPctRed = new Label { Text = "0%", Location = new DrawingPoint(565, 29), Size = new DrawingSize(60, 20) };

            grpResult.Controls.Add(new Label { Text = "Vàng:", Location = new DrawingPoint(270, 62), AutoSize = true, ForeColor = DrawingColor.DarkGoldenrod, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
            prgYellow = new ProgressBar { Location = new DrawingPoint(325, 62), Size = new DrawingSize(230, 20), Maximum = 100 };
            lblPctYellow = new Label { Text = "0%", Location = new DrawingPoint(565, 63), Size = new DrawingSize(60, 20) };

            grpResult.Controls.Add(new Label { Text = "Xanh:", Location = new DrawingPoint(270, 96), AutoSize = true, ForeColor = DrawingColor.RoyalBlue, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
            prgBlue = new ProgressBar { Location = new DrawingPoint(325, 96), Size = new DrawingSize(230, 20), Maximum = 100 };
            lblPctBlue = new Label { Text = "0%", Location = new DrawingPoint(565, 97), Size = new DrawingSize(60, 20) };

            grpResult.Controls.AddRange(new Control[]
            {
                lblPredColor, lblPredMeta, prgRed, lblPctRed, prgYellow, lblPctYellow, prgBlue, lblPctBlue
            });
            tab.Controls.Add(grpResult);

            // 3. Nhóm Điều khiển băng tải & cơ cấu đẩy ESP32
            var grpCtrl = new GroupBox
            {
                Text = "3. Nhận dạng tự động & thông số ảnh",
                Location = new DrawingPoint(rx, 290),
                Size = new DrawingSize(rw, 165),
                BackColor = DrawingColor.White
            };

            grpCtrl.Controls.Add(new Label { Text = "AUTO luôn bật khi camera đang mở và băng tải RUN.", Location = new DrawingPoint(14, 26), AutoSize = true });
            grpCtrl.Controls.Add(new Label { Text = "Ngưỡng tin cậy (%):", Location = new DrawingPoint(14, 58), AutoSize = true });
            numConfidence = new NumericUpDown { Location = new DrawingPoint(148, 55), Width = 65, Minimum = 30, Maximum = 99, Value = 80 };

            grpCtrl.Controls.Add(new Label { Text = "Chống lặp (ms):", Location = new DrawingPoint(235, 58), AutoSize = true });
            numCooldownMs = new NumericUpDown { Location = new DrawingPoint(345, 55), Width = 80, Minimum = 200, Maximum = 10000, Increment = 100, Value = 300 };

            numConfidence.ValueChanged += (_, _) => _minConfidence = (float)numConfidence.Value / 100f;
            numCooldownMs.ValueChanged += (_, _) => _cooldownMs = (int)numCooldownMs.Value;
            grpCtrl.Controls.AddRange(new Control[] { numConfidence, numCooldownMs,
                new Label { Text = "START / STOP / tốc độ: sử dụng nút và công tắc vật lý.", Location = new DrawingPoint(14, 94), AutoSize = true },
                new Label { Text = "Hiệu chỉnh thời gian phân loại tại Tab 5 – Cài đặt Delay.", Location = new DrawingPoint(14, 125), AutoSize = true }
            });
            tab.Controls.Add(grpCtrl);

            // 4. Thẻ KPI nhanh
            var grpKpi = new GroupBox
            {
                Text = "4. Bộ đếm nhanh phiên hiện tại",
                Location = new DrawingPoint(rx, 461),
                Size = new DrawingSize(rw, 89),
                BackColor = DrawingColor.White
            };

            lblKpiRed = CreateKpiBox("ĐỎ (THẲNG)\n0", DrawingColor.FromArgb(255, 236, 238), DrawingColor.Crimson, 12);
            lblKpiYellow = CreateKpiBox("VÀNG (M1)\n0", DrawingColor.FromArgb(255, 249, 224), DrawingColor.DarkGoldenrod, 138);
            lblKpiBlue = CreateKpiBox("XANH (M2)\n0", DrawingColor.FromArgb(232, 242, 255), DrawingColor.RoyalBlue, 264);
            lblKpiTotal = CreateKpiBox("TỔNG CỘNG\n0", DrawingColor.FromArgb(236, 240, 245), DrawingColor.FromArgb(30, 40, 55), 390);
            lblKpiQueue = CreateKpiBox("CHỜ / DONE\n— / 0", DrawingColor.FromArgb(232, 248, 240), DrawingColor.SeaGreen, 516);

            grpKpi.Controls.AddRange(new Control[] { lblKpiRed, lblKpiYellow, lblKpiBlue, lblKpiTotal, lblKpiQueue });
            tab.Controls.Add(grpKpi);

            // Trạng thái phần cứng theo phản hồi ESP32, không dự đoán từ nút WinForms.
            var grpHardware = new GroupBox { Text = "Phần cứng: IR3 / AS5600 / START-STOP / công tắc 3 nấc",
                Location = new DrawingPoint(rx, 556), Size = new DrawingSize(rw, 45), BackColor = DrawingColor.White };
            _lblHardware = new Label { Text = "IR3: —  |  Công tắc: —  |  RPM: —  |  START/STOP: —",
                Location = new DrawingPoint(10, 18), Size = new DrawingSize(620, 22), AutoEllipsis = true,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            grpHardware.Controls.Add(_lblHardware); tab.Controls.Add(grpHardware);

            // 5. Nhật ký hệ thống & Serial Log phía dưới
            var grpLog = new GroupBox
            {
                Text = "Nhật ký truyền thông WiFi & Sự kiện hệ thống",
                Location = new DrawingPoint(12, 608),
                Size = new DrawingSize(1312, 165),
                BackColor = DrawingColor.White
            };

            rtbLog = new RichTextBox
            {
                Location = new DrawingPoint(10, 22),
                Size = new DrawingSize(1190, 132),
                ReadOnly = true,
                BackColor = DrawingColor.FromArgb(18, 24, 32),
                ForeColor = DrawingColor.Gainsboro,
                Font = new Font("Consolas", 9f),
                BorderStyle = BorderStyle.FixedSingle
            };

            var btnClearLog = new Button { Text = "Xóa Log", Location = new DrawingPoint(1210, 24), Size = new DrawingSize(92, 32) };
            var btnSaveLog = new Button { Text = "Lưu Log...", Location = new DrawingPoint(1210, 64), Size = new DrawingSize(92, 32) };
            btnClearLog.Click += (_, _) => rtbLog.Clear();
            btnSaveLog.Click += BtnSaveLog_Click;

            grpLog.Controls.AddRange(new Control[] { rtbLog, btnClearLog, btnSaveLog });
            tab.Controls.Add(grpLog);

            // Expand the camera column and log when extra space is available.
            // Keep the original minimum layout and scroll on smaller screens.
            void FitMonitor()
            {
                int extra = Math.Max(0, tab.ClientSize.Width - 1336);
                int vertical = Math.Max(0, tab.ClientSize.Height - 790);
                grpCam.Width = 660 + extra;
                grpCam.Height = 380 + vertical;
                picCamera.Size = new DrawingSize(640 + extra, 300 + vertical);
                grpFifo.Width = 660 + extra;
                grpFifo.Top = 396 + vertical + tab.AutoScrollPosition.Y;
                foreach (Control c in new Control[] { lblCap, btnCapRed, btnCapYellow, btnCapBlue, btnOpenTestImage })
                    c.Top = (c == lblCap ? 338 : 333) + vertical;
                btnOpenTestImage.Left = 475 + extra;
                foreach (Control c in new Control[] { grpConn, grpResult, grpCtrl, grpKpi, grpHardware })
                    c.Left = 684 + extra + tab.AutoScrollPosition.X;
                grpLog.Top = 608 + vertical + tab.AutoScrollPosition.Y;
                grpLog.Width = 1312 + extra;
                rtbLog.Width = 1190 + extra;
                btnClearLog.Left = btnSaveLog.Left = 1210 + extra;
            }
            tab.Resize += (_, _) => FitMonitor();
            FitMonitor();
        }

        private static Label CreateKpiBox(string text, DrawingColor bg, DrawingColor fg, int x)
        {
            return new Label
            {
                Text = text,
                BackColor = bg,
                ForeColor = fg,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                BorderStyle = BorderStyle.FixedSingle,
                Size = new DrawingSize(116, 56),
                Location = new DrawingPoint(x, 22)
            };
        }

        // --------------------------------------------------------------------
        // TAB 2: XỬ LÝ ẢNH & HIỆU CHỈNH HSV
        // --------------------------------------------------------------------
        private void BuildVisionTab(TabPage tab)
        {
            // Xem trước ảnh ROI sau tiền xử lý
            var grpRoiPrev = new GroupBox
            {
                Text = "Ảnh vùng ROI sau tiền xử lý (White Balance + Sáng/Tương phản + Gaussian Blur)",
                Location = new DrawingPoint(12, 12),
                Size = new DrawingSize(400, 355),
                BackColor = DrawingColor.White
            };
            picRoiPreview = new PictureBox
            {
                Location = new DrawingPoint(14, 26),
                Size = new DrawingSize(372, 315),
                BackColor = DrawingColor.Black,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            grpRoiPrev.Controls.Add(picRoiPreview);

            // Xem trước mặt nạ phân đoạn HSV + Morphology
            var grpMaskPrev = new GroupBox
            {
                Text = "Mặt nạ phân đoạn màu HSV + Morphology",
                Location = new DrawingPoint(12, 375),
                Size = new DrawingSize(400, 345),
                BackColor = DrawingColor.White
            };
            cboMaskView = new ComboBox
            {
                Location = new DrawingPoint(14, 24),
                Width = 372,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cboMaskView.Items.AddRange(new object[]
            {
                "Tự động theo màu phát hiện",
                "Chỉ xem Mask Đỏ",
                "Chỉ xem Mask Vàng",
                "Chỉ xem Mask Xanh dương",
                "Kết hợp cả 3 màu"
            });
            cboMaskView.SelectedIndex = 0;
            cboMaskView.SelectedIndexChanged += (_, _) =>
            {
                _activeMaskView = (MaskViewMode)Math.Max(0, cboMaskView.SelectedIndex);
                ReprocessStaticImageIfLoaded();
            };

            picMaskPreview = new PictureBox
            {
                Location = new DrawingPoint(14, 58),
                Size = new DrawingSize(372, 274),
                BackColor = DrawingColor.Black,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            grpMaskPrev.Controls.AddRange(new Control[] { cboMaskView, picMaskPreview });

            tab.Controls.AddRange(new Control[] { grpRoiPrev, grpMaskPrev });

            // Panel cài đặt xử lý ảnh bên phải
            int px = 426;
            int pw = 898;

            // 1. Tiền xử lý ảnh
            var grpPre = new GroupBox
            {
                Text = "1. Bộ lọc tiền xử lý ảnh (Preprocessing)",
                Location = new DrawingPoint(px, 12),
                Size = new DrawingSize(pw, 195),
                BackColor = DrawingColor.White
            };

            grpPre.Controls.Add(new Label { Text = "Độ sáng (Brightness):", Location = new DrawingPoint(16, 34), AutoSize = true });
            trkBrightness = new TrackBar { Location = new DrawingPoint(170, 26), Size = new DrawingSize(360, 42), Minimum = -100, Maximum = 100, TickFrequency = 20 };
            lblBrightnessVal = new Label { Text = "0", Location = new DrawingPoint(540, 34), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };

            grpPre.Controls.Add(new Label { Text = "Tương phản (Contrast):", Location = new DrawingPoint(16, 84), AutoSize = true });
            trkContrast = new TrackBar { Location = new DrawingPoint(170, 76), Size = new DrawingSize(360, 42), Minimum = 50, Maximum = 250, Value = 100, TickFrequency = 25 };
            lblContrastVal = new Label { Text = "1.00x", Location = new DrawingPoint(540, 84), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };

            grpPre.Controls.Add(new Label { Text = "Gaussian Blur Kernel:", Location = new DrawingPoint(16, 138), AutoSize = true });
            cboBlurKernel = new ComboBox { Location = new DrawingPoint(170, 134), Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            cboBlurKernel.Items.AddRange(new object[] { "1", "3", "5", "7", "9" });

            grpPre.Controls.Add(new Label { Text = "Morphology Kernel:", Location = new DrawingPoint(290, 138), AutoSize = true });
            cboMorphKernel = new ComboBox { Location = new DrawingPoint(425, 134), Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            cboMorphKernel.Items.AddRange(new object[] { "1", "3", "5", "7" });

            chkWhiteBalance = new CheckBox { Text = "Tự động cân bằng trắng (Gray World)", Location = new DrawingPoint(560, 136), AutoSize = true };

            trkBrightness.Scroll += (_, _) =>
            {
                _visionConfig.BrightnessBeta = trkBrightness.Value;
                lblBrightnessVal.Text = trkBrightness.Value.ToString();
                ReprocessStaticImageIfLoaded();
            };
            trkContrast.Scroll += (_, _) =>
            {
                _visionConfig.ContrastAlpha = trkContrast.Value / 100.0;
                lblContrastVal.Text = $"{_visionConfig.ContrastAlpha:F2}x";
                ReprocessStaticImageIfLoaded();
            };
            cboBlurKernel.SelectedIndexChanged += (_, _) =>
            {
                if (int.TryParse(cboBlurKernel.SelectedItem?.ToString(), out int k)) _visionConfig.BlurKernelSize = k;
                ReprocessStaticImageIfLoaded();
            };
            cboMorphKernel.SelectedIndexChanged += (_, _) =>
            {
                if (int.TryParse(cboMorphKernel.SelectedItem?.ToString(), out int k)) _visionConfig.MorphKernelSize = k;
                ReprocessStaticImageIfLoaded();
            };
            chkWhiteBalance.CheckedChanged += (_, _) =>
            {
                _visionConfig.EnableWhiteBalance = chkWhiteBalance.Checked;
                ReprocessStaticImageIfLoaded();
            };

            grpPre.Controls.AddRange(new Control[]
            {
                trkBrightness, lblBrightnessVal, trkContrast, lblContrastVal,
                cboBlurKernel, cboMorphKernel, chkWhiteBalance
            });
            tab.Controls.Add(grpPre);

            // 2. C cấu hình vùng quan tâm ROI
            var grpRoiCfg = new GroupBox
            {
                Text = "2. Vùng quan tâm ROI & Ngưỡng phát hiện có vật",
                Location = new DrawingPoint(px, 218),
                Size = new DrawingSize(pw, 118),
                BackColor = DrawingColor.White
            };

            grpRoiCfg.Controls.Add(new Label { Text = "ROI X:", Location = new DrawingPoint(16, 36), AutoSize = true });
            numRoiX = new NumericUpDown { Location = new DrawingPoint(70, 32), Width = 80, Maximum = 1920 };

            grpRoiCfg.Controls.Add(new Label { Text = "ROI Y:", Location = new DrawingPoint(170, 36), AutoSize = true });
            numRoiY = new NumericUpDown { Location = new DrawingPoint(224, 32), Width = 80, Maximum = 1080 };

            grpRoiCfg.Controls.Add(new Label { Text = "Rộng (W):", Location = new DrawingPoint(325, 36), AutoSize = true });
            numRoiW = new NumericUpDown { Location = new DrawingPoint(398, 32), Width = 80, Minimum = 32, Maximum = 1280 };

            grpRoiCfg.Controls.Add(new Label { Text = "Cao (H):", Location = new DrawingPoint(498, 36), AutoSize = true });
            numRoiH = new NumericUpDown { Location = new DrawingPoint(562, 32), Width = 80, Minimum = 32, Maximum = 1080 };

            grpRoiCfg.Controls.Add(new Label { Text = "Tỷ lệ diện tích vật tối thiểu trong ROI (%):", Location = new DrawingPoint(16, 76), AutoSize = true });
            numMinArea = new NumericUpDown { Location = new DrawingPoint(290, 73), Width = 85, Minimum = 1, Maximum = 90, DecimalPlaces = 1, Increment = 1 };

            chkCenterRoi = new CheckBox { Text = "Tự căn giữa ROI", Location = new DrawingPoint(660, 34), AutoSize = true, Checked = true };
            EventHandler onRoiChanged = (_, _) =>
            {
                if (_loadingVisionConfig) return;
                _visionConfig.CenterRoi = chkCenterRoi.Checked;
                numRoiX.Enabled = numRoiY.Enabled = !chkCenterRoi.Checked;
                _visionConfig.RoiX = (int)numRoiX.Value;
                _visionConfig.RoiY = (int)numRoiY.Value;
                _visionConfig.RoiWidth = (int)numRoiW.Value;
                _visionConfig.RoiHeight = (int)numRoiH.Value;
                _visionConfig.MinObjectAreaPercent = (double)numMinArea.Value;
                ReprocessStaticImageIfLoaded();
            };

            chkCenterRoi.CheckedChanged += onRoiChanged;
            numRoiX.ValueChanged += onRoiChanged;
            numRoiY.ValueChanged += onRoiChanged;
            numRoiW.ValueChanged += onRoiChanged;
            numRoiH.ValueChanged += onRoiChanged;
            numMinArea.ValueChanged += onRoiChanged;

            grpRoiCfg.Controls.AddRange(new Control[] { numRoiX, numRoiY, numRoiW, numRoiH, numMinArea, chkCenterRoi });
            tab.Controls.Add(grpRoiCfg);

            // 3. Hiệu chỉnh ngưỡng màu HSV
            var grpHsv = new GroupBox
            {
                Text = "3. Hiệu chỉnh dải ngưỡng màu không gian HSV (Hue: 0..179, Sat/Val: 0..255)",
                Location = new DrawingPoint(px, 348),
                Size = new DrawingSize(pw, 260),
                BackColor = DrawingColor.White
            };

            grpHsv.Controls.Add(new Label { Text = "Chọn dải màu hiệu chỉnh:", Location = new DrawingPoint(16, 32), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
            cboHsvTarget = new ComboBox { Location = new DrawingPoint(200, 28), Width = 260, DropDownStyle = ComboBoxStyle.DropDownList };
            cboHsvTarget.Items.AddRange(new object[]
            {
                "Màu Đỏ - Dải thấp (Red Low: 0..15)",
                "Màu Đỏ - Dải cao (Red High: 165..179)",
                "Màu Vàng (Yellow)",
                "Màu Xanh dương (Blue)"
            });
            cboHsvTarget.SelectedIndexChanged += (_, _) => LoadSelectedHsvRangeToUi();

            grpHsv.Controls.Add(new Label { Text = "H Min:", Location = new DrawingPoint(16, 84), AutoSize = true });
            numHMin = new NumericUpDown { Location = new DrawingPoint(80, 80), Width = 90, Maximum = 179 };
            grpHsv.Controls.Add(new Label { Text = "H Max:", Location = new DrawingPoint(210, 84), AutoSize = true });
            numHMax = new NumericUpDown { Location = new DrawingPoint(275, 80), Width = 90, Maximum = 179 };

            grpHsv.Controls.Add(new Label { Text = "S Min:", Location = new DrawingPoint(16, 130), AutoSize = true });
            numSMin = new NumericUpDown { Location = new DrawingPoint(80, 126), Width = 90, Maximum = 255 };
            grpHsv.Controls.Add(new Label { Text = "S Max:", Location = new DrawingPoint(210, 130), AutoSize = true });
            numSMax = new NumericUpDown { Location = new DrawingPoint(275, 126), Width = 90, Maximum = 255 };

            grpHsv.Controls.Add(new Label { Text = "V Min:", Location = new DrawingPoint(16, 176), AutoSize = true });
            numVMin = new NumericUpDown { Location = new DrawingPoint(80, 172), Width = 90, Maximum = 255 };
            grpHsv.Controls.Add(new Label { Text = "V Max:", Location = new DrawingPoint(210, 176), AutoSize = true });
            numVMax = new NumericUpDown { Location = new DrawingPoint(275, 172), Width = 90, Maximum = 255 };

            var lblHsvTip = new Label
            {
                Text = "Mẹo hiệu chỉnh ánh sáng thực tế:\n" +
           "• Nếu bị nhiễu nền xám/trắng: tăng S Min lên 90–120.\n" +
           "• Nếu khối màu xanh dương bị tối: giảm V Min xuống 35–50.\n" +
           "• Màu đỏ trong không gian HSV nằm ở 2 đầu vòng màu (0..10 và 168..179).\n" +
           "• Dùng nút 'Mở ảnh kiểm thử...' ở Tab 1 để chỉnh trực tiếp trên ảnh mẫu.",
                Location = new DrawingPoint(410, 78),
                Size = new DrawingSize(470, 135),
                ForeColor = DrawingColor.FromArgb(65, 78, 95)
            };

            EventHandler onHsvChanged = (_, _) => SaveUiToSelectedHsvRange();
            numHMin.ValueChanged += onHsvChanged;
            numHMax.ValueChanged += onHsvChanged;
            numSMin.ValueChanged += onHsvChanged;
            numSMax.ValueChanged += onHsvChanged;
            numVMin.ValueChanged += onHsvChanged;
            numVMax.ValueChanged += onHsvChanged;

            grpHsv.Controls.AddRange(new Control[]
            {
                cboHsvTarget, numHMin, numHMax, numSMin, numSMax, numVMin, numVMax, lblHsvTip
            });
            tab.Controls.Add(grpHsv);

            // 4. Lưu / Nạp / Khôi phục cấu hình JSON
            var grpPreset = new GroupBox
            {
                Text = "4. Lưu trữ hồ sơ cấu hình xử lý ảnh (JSON)",
                Location = new DrawingPoint(px, 618),
                Size = new DrawingSize(pw, 102),
                BackColor = DrawingColor.White
            };

            var btnSaveCfg = new Button { Text = "Lưu cấu hình (.json)", Location = new DrawingPoint(16, 36), Size = new DrawingSize(200, 38), BackColor = DrawingColor.FromArgb(225, 242, 255) };
            var btnLoadCfg = new Button { Text = "Nạp cấu hình (.json)", Location = new DrawingPoint(230, 36), Size = new DrawingSize(200, 38) };
            var btnResetCfg = new Button { Text = "Khôi phục mặc định", Location = new DrawingPoint(444, 36), Size = new DrawingSize(200, 38), BackColor = DrawingColor.MistyRose };

            btnSaveCfg.Click += BtnSaveVisionConfig_Click;
            btnLoadCfg.Click += BtnLoadVisionConfig_Click;
            btnResetCfg.Click += (_, _) =>
            {
                _visionConfig = VisionConfig.CreateDefault();
                LoadConfigToUi();
                ReprocessStaticImageIfLoaded();
                AppendLog("Đã khôi phục cấu hình xử lý ảnh mặc định.", DrawingColor.LightSkyBlue);
            };

            grpPreset.Controls.AddRange(new Control[] { btnSaveCfg, btnLoadCfg, btnResetCfg });
            tab.Controls.Add(grpPreset);
        }

        // --------------------------------------------------------------------
        // TAB 3: THỐNG KÊ, BIỂU ĐỒ & LỊCH SỬ
        // --------------------------------------------------------------------
        private void BuildStatsTab(TabPage tab)
        {
            var topBar = new Panel
            {
                Location = new DrawingPoint(12, 12),
                Size = new DrawingSize(1312, 54),
                BackColor = DrawingColor.White,
                BorderStyle = BorderStyle.FixedSingle
            };

            lblStatSummary = new Label
            {
                Text = "Tổng: 0  |  Đỏ: 0 (0%)  |  Vàng: 0 (0%)  |  Xanh: 0 (0%)  |  Năng suất: 0.0 SP/phút  |  Trễ TB: 0.0 ms",
                Location = new DrawingPoint(14, 16),
                Size = new DrawingSize(820, 24),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = DrawingColor.FromArgb(30, 42, 58)
            };

            topBar.Controls.Add(new Label { Text = "Lọc màu:", Location = new DrawingPoint(842, 17), AutoSize = true });
            cboHistoryFilter = new ComboBox { Location = new DrawingPoint(906, 13), Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
            cboHistoryFilter.Items.AddRange(new object[] { "Tất cả", "Đỏ", "Vàng", "Xanh" });
            cboHistoryFilter.SelectedIndex = 0;
            cboHistoryFilter.SelectedIndexChanged += (_, _) => RefreshHistoryGrid();

            var btnExportCsv = new Button { Text = "Xuất báo cáo CSV", Location = new DrawingPoint(1028, 11), Size = new DrawingSize(145, 32), BackColor = DrawingColor.FromArgb(220, 248, 225) };
            var btnResetStats = new Button { Text = "Đặt lại thống kê", Location = new DrawingPoint(1182, 11), Size = new DrawingSize(118, 32), BackColor = DrawingColor.MistyRose };

            btnExportCsv.Click += BtnExportCsv_Click;
            btnResetStats.Click += (_, _) =>
            {
                if (MessageBox.Show("Đặt lại toàn bộ số liệu thống kê và bảng lịch sử phiên này?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    _stats.Reset();
                    UpdateStatsUi();
                    AppendLog("Đã đặt lại toàn bộ thống kê phiên.", DrawingColor.Gold);
                }
            };

            topBar.Controls.AddRange(new Control[] { lblStatSummary, cboHistoryFilter, btnExportCsv, btnResetStats });
            tab.Controls.Add(topBar);

            // Biểu đồ trực quan (Cột + Donut + Đường độ trễ)
            chartPanel = new StatsChartPanel
            {
                Location = new DrawingPoint(12, 74),
                Size = new DrawingSize(1312, 260)
            };
            tab.Controls.Add(chartPanel);

            // Bảng lịch sử phân loại
            dgvHistory = new DataGridView
            {
                Location = new DrawingPoint(12, 344),
                Size = new DrawingSize(1312, 376),
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = DrawingColor.White,
                RowHeadersVisible = false,
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle { BackColor = DrawingColor.FromArgb(247, 250, 253) }
            };

            dgvHistory.Columns.Add("ColIndex", "STT");
            dgvHistory.Columns.Add("ColTime", "Thời gian");
            dgvHistory.Columns.Add("ColMode", "Chế độ");
            dgvHistory.Columns.Add("ColColor", "Màu phân loại");
            dgvHistory.Columns.Add("ColConf", "Độ tin cậy (%)");
            dgvHistory.Columns.Add("ColMs", "Xử lý (ms)");
            dgvHistory.Columns.Add("ColCmd", "Lệnh ESP32");
            dgvHistory.Columns.Add("ColStatus", "Trạng thái ESP32");

            dgvHistory.Columns["ColIndex"]!.FillWeight = 45;
            dgvHistory.Columns["ColTime"]!.FillWeight = 110;

            tab.Controls.Add(dgvHistory);
        }

        // TAB 4 (BuildTelemetryTab & TryHandleTelemetry) nằm trong tệp MainForm.MotorTelemetry.cs

        // ====================================================================
        // 2. XỬ LÝ SERIAL & ĐỒNG BỘ TRẠNG THÁI ESP32
        // ====================================================================
        private void WireSerialEvents()
        {
            _serial.ConnectionChanged += connected =>
            {
                ResetInputFrame();
                RunOnUi(() =>
                {
                    btnConnectCom.Text = connected ? "Ngắt WiFi" : "Kết nối WiFi";
                    lblBadgeCom.Text = connected ? $"WiFi: {_serial.PortName}" : "WiFi: NGẮT";
                    lblBadgeCom.BackColor = connected ? DrawingColor.FromArgb(34, 139, 80) : DrawingColor.FromArgb(180, 50, 50);
                    if (!connected)
                    {
                        _isConveyorRunning = false;
                        _motorState.ConveyorRunning = false;
                        _conveyorUptime.Stop();
                        UpdateConveyorBadge();
                    }
                    ResetQueueMonitor();
                    ResetTimingConnection(connected);
                    UpdateMotorStatusCards();
                });
            };

            _serial.LineSent += cmd => AppendLog($"[PC -> ESP32] {cmd}", DrawingColor.LightSkyBlue);
            _serial.ErrorOccurred += err => AppendLog($"[LỖI WIFI] {err}", DrawingColor.OrangeRed);
            _serial.LineReceived += HandleEsp32Reply;
        }

        private void HandleEsp32Reply(string line)
        {
            if (HandleTimingReply(line)) return;
            if (QueueTelemetrySnapshot.TryParse(line, out var fifo) && fifo is not null)
            {
                AcceptInputFrame(fifo);
                RunOnUi(() => { if (_serial.IsConnected) { AcceptQueueSnapshot(fifo); UpdateConveyorBadge(); } });
            }
            // Preserve the original IR / motor telemetry path (Tab 4).
            if (TryHandleTelemetry(line)) return;

            DrawingColor logColor = (line.StartsWith("ERR:") || line.StartsWith("REJECT:")) ? DrawingColor.Salmon
                : line.StartsWith("WARN:") ? DrawingColor.Gold
                : DrawingColor.LightGreen;

            AppendLog($"[ESP32 -> PC] {line}", logColor);

            if (line == "STATE:RUN")
            {
                _isConveyorRunning = true;
                UpdateConveyorBadge();
            }
            else if (line == "STATE:STOP")
            {
                _isConveyorRunning = false;
                UpdateConveyorBadge();
            }
            else if (line.StartsWith("ACK:"))
            {
                string cmd = line.Substring(4);
                lock (_sortDispatchGate)
                {
                    if (cmd is "CLEAR" or "RESET" or "STOP_RESET") _stats.ClearInFlight();
                    else _stats.MarkAck(cmd);
                    if (cmd is "R" or "Y" or "B") _colorReplyReceived = true;
                    if (cmd is "CLEAR" or "RESET" or "STOP_RESET")
                    {
                        _awaitColorSnapshot = _colorReplyReceived = _stopResetRequested = false;
                        _inputCredits = 0;
                        _inputFrameUtc = DateTime.MinValue;
                    }
                }
                UpdateStatsUi();
            }
            else if (line == "ERR:ESTOP_RESET_REQUIRED")
            {
                lock (_sortDispatchGate) _stopResetRequested = false;
            }
            else if (line.StartsWith("REJECT:"))
            {
                string[] fields = line.Split(':');
                lock (_sortDispatchGate)
                {
                    if (fields.Length >= 3) _stats.MarkRejected(fields[1], fields[2]);
                    _colorReplyReceived = true;
                }
                UpdateStatsUi();
            }
            else if (line.StartsWith("DONE:"))
            {
                string cmd = line.Substring(5);
                if (cmd is "R" or "Y" or "B")
                {
                    lock (_sortDispatchGate) _stats.MarkDone(cmd);
                    UpdateStatsUi();
                }
            }

            SyncMotorEventsFromReply(line);
        }


        private static bool TryNumber(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }

        private static double NormalizeIr(double value)
        {
            // Chấp nhận 0/1, LOW/HIGH được quy đổi ở phía ESP32.
            return value >= 0.5 ? 1.0 : 0.0;
        }

        private void UpdateConveyorBadge()
        {
            RunOnUi(() =>
            {
                lblBadgeConveyor.Text = _isConveyorRunning ? "BĂNG TẢI: RUN" : "BĂNG TẢI: STOP";
                lblBadgeConveyor.BackColor = _isConveyorRunning
                    ? DrawingColor.FromArgb(34, 139, 80)
                    : DrawingColor.FromArgb(185, 110, 20);
            });
        }

        private void RefreshComPorts()
        {
            cboComPort.Items.Clear();
            if (string.IsNullOrWhiteSpace(cboComPort.Text)) cboComPort.Text = "192.168.4.1";
            if (cboComPort.Items.Count > 0) cboComPort.SelectedIndex = 0;
        }

        private void BtnConnectCom_Click(object? sender, EventArgs e)
        {
            if (_serial.IsConnected)
            {
                _serial.Disconnect();
                AppendLog("Đã ngắt kết nối WiFi.", DrawingColor.Gold);
                return;
            }

            if (string.IsNullOrWhiteSpace(cboComPort.Text))
            {
                MessageBox.Show("Nhập IP ESP32 từ Serial Monitor.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string port = cboComPort.Text.Trim();
            if (_serial.Connect(port, 115200))
            {
                AppendLog($"Đã kết nối WiFi {port}:5000.", DrawingColor.LightGreen);
            }
        }

        // ====================================================================
        // 3. CAMERA, ẢNH TĨNH & VÒNG LẶP XỬ LÝ ẢNH
        // ====================================================================
        private void BtnLoadOnnx_Click(object? sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog
            {
                Filter = "ONNX Model (*.onnx)|*.onnx",
                Title = "Chọn file mô hình ResNet18 (.onnx)"
            };

            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                _classifier?.Dispose();
                _classifier = new ColorClassifier(dlg.FileName);
                lblModelName.Text = $"Đã nạp: {_classifier.ModelFileName}";
                lblModelName.ForeColor = DrawingColor.SeaGreen;
                cboDetectMode.SelectedIndex = 1;
                AppendLog($"Đã nạp mô hình ONNX: {_classifier.ModelFileName}", DrawingColor.LightGreen);
                ReprocessStaticImageIfLoaded();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi nạp model ONNX: {ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private Task? _cameraTask;

        private async void BtnToggleCamera_Click(object? sender, EventArgs e)
        {
            if (_cameraCts != null)
            {
                await StopCameraAsync();
                return;
            }

            _staticTestImage?.Dispose();
            _staticTestImage = null;

            int camIdx = int.Parse(cboCameraIndex.SelectedItem?.ToString() ?? "0");
            var capture = new VideoCapture(camIdx, VideoCaptureAPIs.DSHOW);

            if (!capture.IsOpened())
            {
                MessageBox.Show($"Không thể mở Camera #{camIdx}.", "Lỗi Camera", MessageBoxButtons.OK, MessageBoxIcon.Error);
                capture.Dispose();
                return;
            }

            capture.Set(VideoCaptureProperties.FrameWidth, 640);
            capture.Set(VideoCaptureProperties.FrameHeight, 480);

            var cts = new CancellationTokenSource();
            _cameraCts = cts;
            _capture = capture;
            btnToggleCamera.Text = "Tắt Camera";
            btnToggleCamera.BackColor = DrawingColor.MistyRose;
            lblBadgeCam.Text = $"CAM #{camIdx}: ON";
            lblBadgeCam.BackColor = DrawingColor.FromArgb(34, 139, 80);

            AppendLog($"Đã mở Camera #{camIdx} (640x480).", DrawingColor.LightGreen);
            _cameraTask = Task.Run(() => CameraLoop(capture, cts.Token));
        }

        private void CameraLoop(VideoCapture capture, CancellationToken token)
        {
            using var frame = new Mat();
            try
            {
                while (!token.IsCancellationRequested && capture.IsOpened())
                {
                    if (!capture.Read(frame) || frame.Empty())
                    {
                        Thread.Sleep(15);
                        continue;
                    }

                    _fpsCounter++;
                    double elapsedSec = (DateTime.Now - _fpsWindowStart).TotalSeconds;
                    if (elapsedSec >= 1.0)
                    {
                        _currentFps = _fpsCounter / elapsedSec;
                        _fpsCounter = 0;
                        _fpsWindowStart = DateTime.Now;
                    }

                    ProcessAndRenderFrame(frame, allowAutoSort: true);
                    Thread.Sleep(10);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
            }
        }

        private async Task StopCameraAsync()
        {
            CancellationTokenSource? cts = _cameraCts;
            Task? cameraTask = _cameraTask;
            if (cts == null)
                return;

            cts.Cancel();
            if (cameraTask != null)
            {
                try
                {
                    await cameraTask;
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
                {
                }
            }

            _cameraTask = null;
            _cameraCts = null;
            cts.Dispose();

            _capture?.Release();
            _capture?.Dispose();
            _capture = null;

            btnToggleCamera.Text = "Mở Camera";
            btnToggleCamera.BackColor = DrawingColor.FromArgb(220, 248, 225);
            lblBadgeCam.Text = "CAM: TẮT";
            lblBadgeCam.BackColor = DrawingColor.FromArgb(100, 110, 125);
            lblBadgeFps.Text = "FPS: 0.0";
            AppendLog("Đã tắt Camera.", DrawingColor.Gold);
        }

        private async void BtnOpenTestImage_Click(object? sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog
            {
                Filter = "Image Files (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp",
                Title = "Chọn ảnh mẫu để kiểm thử xử lý ảnh & nhận dạng"
            };

            if (dlg.ShowDialog() != DialogResult.OK) return;

                if (_cameraCts != null) await StopCameraAsync();

            _staticTestImage?.Dispose();
            _staticTestImage = Cv2.ImRead(dlg.FileName);
            if (_staticTestImage.Empty())
            {
                MessageBox.Show("Không thể đọc tệp ảnh này.", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            AppendLog($"Đang kiểm thử trên ảnh tĩnh: {Path.GetFileName(dlg.FileName)}", DrawingColor.LightSkyBlue);
            ProcessAndRenderFrame(_staticTestImage, allowAutoSort: false);
        }

        private void ReprocessStaticImageIfLoaded()
        {
            if (_staticTestImage != null && !_staticTestImage.Empty() && _cameraCts == null)
            {
                ProcessAndRenderFrame(_staticTestImage, allowAutoSort: false);
            }
        }

        private void ProcessAndRenderFrame(Mat bgrFrame, bool allowAutoSort)
        {
            DetectionMode mode = _activeDetectMode;
            MaskViewMode maskView = _activeMaskView;
            bool autoSortEnabled = _autoSortEnabled;
            
            float minConf = _minConfidence;
            int cooldownMs = _cooldownMs;

            using VisionFrameResult res = _visionService.ProcessFrame(bgrFrame, _visionConfig, mode, maskView, _classifier);

            // Lưu bản sao ROI gần nhất để phục vụ nút chụp Dataset
            lock (_frameLock)
            {
                _latestRawRoi?.Dispose();
                _latestRawRoi = res.PreprocessedRoi.Clone();
            }

            // One entry credit and one ROI passage per object.
            if (!res.ObjectDetected) _objectWasPresentLastFrame = false;
            if (allowAutoSort && autoSortEnabled && _serial.IsConnected && _isConveyorRunning)
            {
                if (res.ObjectDetected && res.Label != "none" && res.Confidence >= minConf)
                {
                    bool canTrigger = !_objectWasPresentLastFrame
                                      && (DateTime.Now - _lastAutoSendTime).TotalMilliseconds >= cooldownMs;

                    if (canTrigger && DispatchSortCommand(res.ModeName, res.Label, res.Confidence, res.ProcessingTimeMs))
                    {
                        _lastAutoSendTime = DateTime.Now;
                        _objectWasPresentLastFrame = true;
                    }
                }
                else if (!res.ObjectDetected)
                {
                    _objectWasPresentLastFrame = false;
                }
            }

            Bitmap bmpMain = BitmapConverter.ToBitmap(res.AnnotatedFrame);
            Bitmap bmpRoi = BitmapConverter.ToBitmap(res.PreprocessedRoi);
            Bitmap bmpMask = BitmapConverter.ToBitmap(res.MaskPreviewBgr);

            string label = res.Label;
            float conf = res.Confidence;
            float sR = res.RedScore;
            float sY = res.YellowScore;
            float sB = res.BlueScore;
            double areaPct = res.ObjectAreaPercent;
            double procMs = res.ProcessingTimeMs;
            bool detected = res.ObjectDetected;

            RunOnUi(() =>
            {
                ReplaceImage(picCamera, bmpMain);
                ReplaceImage(picRoiPreview, bmpRoi);
                ReplaceImage(picMaskPreview, bmpMask);

                lblBadgeFps.Text = $"FPS: {_currentFps:F1}";

                if (detected && label != "none")
                {
                    lblPredColor.Text = label switch
                    {
                        "red" => "MÀU ĐỎ",
                        "yellow" => "MÀU VÀNG",
                        "blue" => "XANH DƯƠNG",
                        _ => "CHỜ VẬT"
                    };
                    lblPredColor.ForeColor = label switch
                    {
                        "red" => DrawingColor.Crimson,
                        "yellow" => DrawingColor.DarkGoldenrod,
                        "blue" => DrawingColor.RoyalBlue,
                        _ => DrawingColor.DimGray
                    };
                }
                else
                {
                    lblPredColor.Text = "CHỜ VẬT";
                    lblPredColor.ForeColor = DrawingColor.DimGray;
                }

                lblPredMeta.Text = $"Độ tin cậy: {conf * 100:F1}%  |  {procMs:F1} ms\nDiện tích màu trong ROI: {areaPct:F1}%";

                int pR = Math.Clamp((int)Math.Round(sR * 100), 0, 100);
                int pY = Math.Clamp((int)Math.Round(sY * 100), 0, 100);
                int pB = Math.Clamp((int)Math.Round(sB * 100), 0, 100);

                prgRed.Value = pR; lblPctRed.Text = $"{pR}%";
                prgYellow.Value = pY; lblPctYellow.Text = $"{pY}%";
                prgBlue.Value = pB; lblPctBlue.Text = $"{pB}%";
            });
        }

        private bool DispatchSortCommand(string mode, string colorLabel, float confidence, double procMs)
        {
            string cmd = colorLabel switch
            {
                "red" => "R",
                "yellow" => "Y",
                "blue" => "B",
                _ => ""
            };

            if (string.IsNullOrEmpty(cmd)) return false;

            // Only send when the ESP32 confirms an unclassified physical entry.
            // Keep exactly one outstanding color command until ACK/REJECT and the following snapshot.
            lock (_sortDispatchGate)
            {
                if (!_serial.IsConnected || !_isConveyorRunning || _stopResetRequested || _inputCredits <= 0 || _awaitColorSnapshot ||
                    (DateTime.UtcNow - _inputFrameUtc).TotalSeconds > 3)
                {
                    return false;
                }
                if (!_serial.SendCommand(cmd)) return false;
                _awaitColorSnapshot = true; _colorReplyReceived = false;
                _stats.AddRecord(mode, colorLabel, confidence, procMs, cmd, true);
            }
            UpdateStatsUi();
            return true;
        }

        private static void ReplaceImage(PictureBox box, Bitmap nextImage)
        {
            var old = box.Image;
            box.Image = nextImage;
            old?.Dispose();
        }

        // ====================================================================
        // 4. THU THẬP DATASET, CẤU HÌNH JSON & XUẤT BÁO CÁO CSV
        // ====================================================================
        private void SaveDatasetSample(string className)
        {
            Mat? copy = null;
            lock (_frameLock)
            {
                if (_latestRawRoi != null && !_latestRawRoi.Empty())
                    copy = _latestRawRoi.Clone();
            }

            if (copy == null)
            {
                MessageBox.Show("Chưa có khung hình ROI nào. Hãy mở Camera hoặc ảnh kiểm thử trước.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DatasetCaptured", className);
                Directory.CreateDirectory(dir);
                string fileName = $"{className}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.jpg";
                string fullPath = Path.Combine(dir, fileName);

                using var resized = new Mat();
                Cv2.Resize(copy, resized, new OpenCvSharp.Size(224, 224));
                Cv2.ImWrite(fullPath, resized);

                AppendLog($"Đã lưu ảnh mẫu Dataset ({className}): {fileName}", DrawingColor.MediumSpringGreen);
            }
            catch (Exception ex)
            {
                AppendLog($"Lỗi lưu ảnh Dataset: {ex.Message}", DrawingColor.OrangeRed);
            }
            finally
            {
                copy.Dispose();
            }
        }

        private void LoadConfigToUi()
        {
            trkBrightness.Value = Math.Clamp(_visionConfig.BrightnessBeta, -100, 100);
            lblBrightnessVal.Text = trkBrightness.Value.ToString();

            trkContrast.Value = Math.Clamp((int)Math.Round(_visionConfig.ContrastAlpha * 100), 50, 250);
            lblContrastVal.Text = $"{_visionConfig.ContrastAlpha:F2}x";

            cboBlurKernel.SelectedItem = _visionConfig.BlurKernelSize.ToString();
            if (cboBlurKernel.SelectedIndex < 0) cboBlurKernel.SelectedIndex = 2;

            cboMorphKernel.SelectedItem = _visionConfig.MorphKernelSize.ToString();
            if (cboMorphKernel.SelectedIndex < 0) cboMorphKernel.SelectedIndex = 2;

            chkWhiteBalance.Checked = _visionConfig.EnableWhiteBalance;

            _loadingVisionConfig = true;
            chkCenterRoi.Checked = _visionConfig.CenterRoi;
            numRoiX.Enabled = numRoiY.Enabled = !chkCenterRoi.Checked;
            numRoiX.Value = Math.Clamp(_visionConfig.RoiX, (int)numRoiX.Minimum, (int)numRoiX.Maximum);
            numRoiY.Value = Math.Clamp(_visionConfig.RoiY, (int)numRoiY.Minimum, (int)numRoiY.Maximum);
            numRoiW.Value = Math.Clamp(_visionConfig.RoiWidth, (int)numRoiW.Minimum, (int)numRoiW.Maximum);
            numRoiH.Value = Math.Clamp(_visionConfig.RoiHeight, (int)numRoiH.Minimum, (int)numRoiH.Maximum);
            numMinArea.Value = Math.Clamp((decimal)_visionConfig.MinObjectAreaPercent, numMinArea.Minimum, numMinArea.Maximum);
            _loadingVisionConfig = false;

            cboHsvTarget.SelectedIndex = 0;
            LoadSelectedHsvRangeToUi();
        }

        private HsvRange GetSelectedHsvRange()
        {
            return cboHsvTarget.SelectedIndex switch
            {
                0 => _visionConfig.RedLow,
                1 => _visionConfig.RedHigh,
                2 => _visionConfig.Yellow,
                3 => _visionConfig.Blue,
                _ => _visionConfig.RedLow
            };
        }

        private void LoadSelectedHsvRangeToUi()
        {
            _isLoadingHsvUi = true;
            try
            {
                var r = GetSelectedHsvRange();
                numHMin.Value = Math.Clamp(r.HMin, 0, 179);
                numHMax.Value = Math.Clamp(r.HMax, 0, 179);
                numSMin.Value = Math.Clamp(r.SMin, 0, 255);
                numSMax.Value = Math.Clamp(r.SMax, 0, 255);
                numVMin.Value = Math.Clamp(r.VMin, 0, 255);
                numVMax.Value = Math.Clamp(r.VMax, 0, 255);
            }
            finally
            {
                _isLoadingHsvUi = false;
            }
        }

        private void SaveUiToSelectedHsvRange()
        {
            if (_isLoadingHsvUi) return;
            var r = GetSelectedHsvRange();
            r.HMin = (int)numHMin.Value;
            r.HMax = (int)numHMax.Value;
            r.SMin = (int)numSMin.Value;
            r.SMax = (int)numSMax.Value;
            r.VMin = (int)numVMin.Value;
            r.VMax = (int)numVMax.Value;
            ReprocessStaticImageIfLoaded();
        }

        private void BtnSaveVisionConfig_Click(object? sender, EventArgs e)
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "JSON Config (*.json)|*.json",
                FileName = "vision_config.json"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            _visionConfig.SaveToFile(dlg.FileName);
            AppendLog($"Đã lưu cấu hình xử lý ảnh: {Path.GetFileName(dlg.FileName)}", DrawingColor.LightGreen);
        }

        private void BtnLoadVisionConfig_Click(object? sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog
            {
                Filter = "JSON Config (*.json)|*.json"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                _visionConfig = VisionConfig.LoadFromFile(dlg.FileName);
                LoadConfigToUi();
                ReprocessStaticImageIfLoaded();
                AppendLog($"Đã nạp cấu hình xử lý ảnh: {Path.GetFileName(dlg.FileName)}", DrawingColor.LightGreen);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi đọc file cấu hình: {ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void BtnExportCsv_Click(object? sender, EventArgs e)
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "CSV Report (*.csv)|*.csv",
                FileName = $"ColorSort_Report_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                _stats.ExportCsv(dlg.FileName);
                AppendLog($"Đã xuất báo cáo thống kê CSV: {Path.GetFileName(dlg.FileName)}", DrawingColor.LightGreen);
                MessageBox.Show("Xuất báo cáo CSV thành công!", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi xuất CSV: {ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void BtnSaveLog_Click(object? sender, EventArgs e)
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "Log File (*.txt)|*.txt",
                FileName = $"ColorSort_Log_{DateTime.Now:yyyyMMdd_HHmm}.txt"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            File.WriteAllText(dlg.FileName, rtbLog.Text);
        }

        // ====================================================================
        // 5. CẬP NHẬT THỐNG KÊ, BIỂU ĐỒ & NHẬT KÝ
        // ====================================================================
        private void UpdateStatsUi()
        {
            RunOnUi(() =>
            {
                int r = _stats.RedCount;
                int y = _stats.YellowCount;
                int b = _stats.BlueCount;
                int t = _stats.TotalCount;

                lblKpiRed.Text = $"ĐỎ (THẲNG)\n{r}";
                lblKpiYellow.Text = $"VÀNG (M1)\n{y}";
                lblKpiBlue.Text = $"XANH (M2)\n{b}";
                lblKpiTotal.Text = $"TỔNG CỘNG\n{t}";
                UpdateQueueKpi();

                double pR = t > 0 ? r * 100.0 / t : 0;
                double pY = t > 0 ? y * 100.0 / t : 0;
                double pB = t > 0 ? b * 100.0 / t : 0;

                lblStatSummary.Text =
                    $"Tổng: {t}  |  Đỏ: {r} ({pR:F1}%)  |  Vàng: {y} ({pY:F1}%)  |  Xanh: {b} ({pB:F1}%)  |  " +
                    $"Năng suất: {_stats.ThroughputPerMinute:F1} SP/phút  |  Trễ TB: {_stats.AverageLatencyMs:F1} ms";

                chartPanel.UpdateData(r, y, b, _stats.GetRecentLatencies());
                RefreshHistoryGrid();
            });
        }

        private void RefreshHistoryGrid()
        {
            string filter = cboHistoryFilter.SelectedIndex switch
            {
                1 => "red",
                2 => "yellow",
                3 => "blue",
                _ => "all"
            };

            var records = _stats.GetRecordsSnapshot(filter);
            dgvHistory.Rows.Clear();

            for (int i = records.Count - 1; i >= 0; i--)
            {
                var rec = records[i];
                string colorVi = rec.ColorLabel switch
                {
                    "red" => "Đỏ (Đi thẳng)",
                    "yellow" => "Vàng (Máng 1)",
                    "blue" => "Xanh dương (Máng 2)",
                    _ => rec.ColorLabel
                };

                dgvHistory.Rows.Add(
                    rec.Index,
                    rec.Timestamp.ToString("HH:mm:ss"),
                    rec.Mode,
                    colorVi,
                    $"{rec.Confidence * 100:F1}%",
                    $"{rec.ProcessingTimeMs:F1}",
                    rec.CommandSent,
                    rec.EspStatus);
            }
        }

        private void AppendLog(string message, DrawingColor color)
        {
            RunOnUi(() =>
            {
                rtbLog.SelectionStart = rtbLog.TextLength;
                rtbLog.SelectionLength = 0;
                rtbLog.SelectionColor = DrawingColor.Gray;
                rtbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] ");
                rtbLog.SelectionColor = color;
                rtbLog.AppendText(message + Environment.NewLine);
                rtbLog.ScrollToCaret();
            });
        }

        private void RunOnUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }

        private async void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_cameraCts != null)
            {
                e.Cancel = true;
                await StopCameraAsync();
                Close();
                return;
            }

            _motorUiTimer?.Stop();
            _motorUiTimer?.Dispose();
            _serial.Dispose();
            _classifier?.Dispose();
            _staticTestImage?.Dispose();
            lock (_frameLock)
            {
                _latestRawRoi?.Dispose();
                _latestRawRoi = null;
            }
        }
    }
}
