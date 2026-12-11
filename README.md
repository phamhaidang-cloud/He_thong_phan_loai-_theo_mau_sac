# 🎨 ColorSort: Hệ thống phân loại sản phẩm theo màu sắc

> Băng tải phân loại sản phẩm tự động theo màu **đỏ / vàng / xanh dương**, ứng dụng **xử lý ảnh HSV**, **mạng ResNet18 (ONNX)**, vi điều khiển **ESP32** và giao diện giám sát **C# WinForms** qua **WiFi TCP**.

**Học phần:** 2627I_EMA3148_1, Trường Đại học Công nghệ, ĐHQG Hà Nội (2026)

---

## 📑 Mục lục

- [Giới thiệu](#-giới-thiệu)
- [Tính năng](#-tính-năng)
- [Cấu trúc thư mục](#-cấu-trúc-thư-mục)
- [Kiến trúc hệ thống](#️-kiến-trúc-hệ-thống)
- [Phần cứng](#-phần-cứng)
- [Cài đặt và chạy](#-cài-đặt-và-chạy)
- [Hướng dẫn vận hành](#-hướng-dẫn-vận-hành)
- [Giao diện ColorSortHMI](#️-giao-diện-colorsorthmi)
- [Giao thức TCP](#-giao-thức-tcp)
- [Cấu hình và tham số](#️-cấu-hình-và-tham-số)
- [Kết quả thực nghiệm](#-kết-quả-thực-nghiệm)
- [Hạn chế và hướng phát triển](#️-hạn-chế-và-hướng-phát-triển)
- [Thành viên](#-thành-viên)

---

## 📌 Giới thiệu

Camera đặt trong buồng chụp thu ảnh sản phẩm 30×30 mm trên băng tải. Phần mềm **ColorSortHMI** trên máy tính nhận dạng màu trong vùng ROI và gửi mã màu cho **ESP32** qua WiFi TCP. ESP32 dùng một bộ đếm và hai hàng đợi **FIFO** để gắn đúng mã màu với từng sản phẩm, rồi điều khiển servo đẩy sản phẩm vào máng tương ứng.

| Màu | Mã | Xử lý |
|---|---|---|
| 🟡 Vàng | `Y` | Servo 1 đẩy tại trạm A (cảm biến IR1) |
| 🔵 Xanh dương | `B` | Servo 2 đẩy tại trạm B (cảm biến IR2) |
| 🔴 Đỏ | `R` | Đi thẳng đến cuối băng tải |

---

## ✨ Tính năng

- 🔍 **Hai phương pháp nhận dạng** chọn trên giao diện: phân ngưỡng HSV hoặc ResNet18 (`.onnx`)
- ⚙️ **Ba cấp tốc độ** băng tải 600 / 1200 / 1800 Hz, chọn bằng công tắc vật lý
- 📦 **Theo dõi sản phẩm bằng FIFO:** Q0 (chờ nhận màu), Q1 (chờ đến trạm A), Q2 (chờ đến trạm B), mỗi vùng tối đa 32 sản phẩm
- 📡 **WiFi riêng của ESP32:** ESP32 phát WiFi và làm TCP Server, không cần router
- 📊 **Giám sát:** RPM thực đo bằng AS5600, dòng và áp của từng servo bằng 2 INA219, trạng thái IR và FIFO, biểu đồ, lịch sử, xuất CSV
- 🛠️ **Hiệu chỉnh:** ROI, ngưỡng HSV, độ sáng, độ tương phản, cân bằng trắng, lưu cấu hình ra JSON; thời gian trễ servo lưu vào bộ nhớ NVS của ESP32
- 🛡️ **Tự dừng khi lỗi:** tràn FIFO, servo bận, công tắc tốc độ sai, lỗi phát xung, mất kết nối TCP. Nút STOP luôn được ưu tiên.

---

## 📁 Cấu trúc thư mục

```text
color-sorting-system/
├── README.md                              # Tài liệu tổng quan (file này)
├── ColorSortESP32_HW_StopReset/
│   └── ColorSortESP32_HW_StopReset.ino    # Firmware ESP32 (Arduino)
└── ColorSortHMI/                          # Phần mềm giám sát C# WinForms (.NET 8)
    ├── ColorSortHMI.csproj / .slnx
    ├── Program.cs                         # Điểm khởi chạy
    ├── MainForm.cs                        # Giao diện chính: camera, nhận dạng, thống kê
    ├── MainForm.MotorTelemetry.cs         # Tab 4: giám sát động cơ, AS5600, INA219
    ├── MainForm.QueueMonitor.cs           # Hiển thị Q0/Q1/Q2 và trạng thái servo
    ├── MainForm.Timing.cs                 # Tab 5: cài đặt Delay (GETCFG/SETCFG)
    ├── README.md                          # Ghi chú kỹ thuật chi tiết và lịch sử phiên bản
    ├── Controls/                          # Thành phần giao diện tự xây dựng
    │   ├── MotorStatusCard.cs
    │   ├── QueueStrip.cs
    │   ├── StatsChartPanel.cs
    │   └── TelemetryChartPanel.cs
    ├── Models/
    │   ├── MotorStatusModels.cs
    │   ├── QueueTelemetrySnapshot.cs      # Phân tích bản tin TELEM
    │   ├── SortRecord.cs
    │   └── VisionConfig.cs                # ROI, tiền xử lý, ngưỡng HSV (lưu JSON)
    └── Services/
        ├── ColorClassifier.cs             # Suy luận ResNet18 bằng ONNX Runtime
        ├── ImageProcessingService.cs      # Tiền xử lý ROI và nhận dạng HSV
        ├── SerialController.cs            # Kết nối TCP Client tới ESP32 (giữ tên lớp cũ)
        └── StatisticsManager.cs           # Thống kê và xuất CSV
```

> [!NOTE]
> Mô hình ResNet18 (`.onnx`) **không có trong mã nguồn**. Hãy dùng mô hình đã huấn luyện và nạp từ giao diện.

---

## 🏗️ Kiến trúc hệ thống

```mermaid
flowchart LR
    CAM["Camera USB 640x480"] --> PC
    subgraph PC["ColorSortHMI - C# WinForms"]
        ROI["Tiền xử lý ROI 224x224"] --> HSV["HSV"]
        ROI --> AI["ResNet18 ONNX"]
        HSV --> SEND["Gửi mã Y/B/R"]
        AI --> SEND
    end
    SEND <-->|"WiFi TCP 192.168.4.1:5000"| ESP["ESP32 DevKit V1"]
    IR["IR1, IR2, IR3"] --> ESP
    AS["AS5600 - đo RPM"] --> ESP
    INA["INA219 x2 - đo dòng servo"] --> ESP
    BTN["START / STOP / công tắc tốc độ"] --> ESP
    ESP --> TMC["TMC2209 + động cơ bước"]
    ESP --> SV1["Servo 1 - vàng"]
    ESP --> SV2["Servo 2 - xanh dương"]
```

### Luồng xử lý một sản phẩm

```mermaid
sequenceDiagram
    participant IR3 as IR3 (đầu vào)
    participant ESP as ESP32
    participant PC as ColorSortHMI
    participant A as IR1 + Servo 1
    participant B as IR2 + Servo 2
    IR3->>ESP: Phát hiện sản phẩm (Q0 tăng 1)
    ESP->>PC: ENTRY:n + TELEM
    PC->>PC: Nhận dạng màu trong ROI
    PC->>ESP: Y / B / R
    ESP->>PC: ACK:<màu> (Q0 giảm 1, thêm vào Q1)
    A->>ESP: Sản phẩm đến trạm A
    alt Màu vàng (Y)
        ESP->>A: Chờ Delay, đẩy (PUSH:1), thu về
        ESP->>PC: DONE:Y
    else B hoặc R
        ESP->>ESP: Chuyển từ Q1 sang Q2
    end
    B->>ESP: Sản phẩm đến trạm B
    alt Xanh dương (B)
        ESP->>B: Chờ Delay, đẩy (PUSH:2), thu về
        ESP->>PC: DONE:B
    else Đỏ (R)
        ESP->>PC: DONE:R (đi thẳng)
    end
```

---

## 🔧 Phần cứng

| Khối | Linh kiện |
|---|---|
| Điều khiển | ESP32 DevKit V1 |
| Truyền động | Động cơ bước + TMC2209 (STEP/DIR, MS1 = MS2 = HIGH), 2 servo MG996R (PWM 50 Hz, xung 500–2500 µs) |
| Cảm biến | 3 IR FC-51; AS5600 (I2C `0x36`); INA219 #1 `0x40`, #2 `0x41` (shunt 0,1 Ω) |
| Thu ảnh | Camera USB trong buồng chụp Fomex, cách mặt băng tải khoảng 25 cm |
| Nguồn | 24 VDC → LM2596 (5 V) và XL4016E1 (6 V cho servo); 3,3 V cho logic |
| Chuyển mức | TXS0108E (5 V ↔ 3,3 V cho tín hiệu IR) |
| Bảo vệ | Cầu chì F1, TVS P6KE30A, tụ lọc |
| Cơ khí | Khung nhôm EU2020, băng tải rộng 70 mm, chi tiết in 3D bằng PETG |

### Sơ đồ chân ESP32

| GPIO | Tín hiệu | Ghi chú |
|---|---|---|
| 35 | IR1 | Trạm A, tích cực mức **HIGH** |
| 34 | IR2 | Trạm B, tích cực mức **HIGH** |
| 39 | IR3 | Đầu vào, tích cực mức **LOW** (`ENTRY_ACTIVE`) |
| 36 | IR4 | Dự phòng, chưa dùng |
| 25 / 26 | Servo 1 / Servo 2 | Góc nghỉ (HOME) 175°, góc đẩy (PUSH) 5° |
| 18 / 17 / 19 | STEP / DIR / EN | DIR = LOW; EN = HIGH để tắt driver |
| 32 / 33 | MS1 / MS2 | Cấu hình vi bước |
| 27 / 14 | START / STOP | Nhấn nối GND, dùng pull-up |
| 13 / 23 | SLOW / FAST | Công tắc 3 nấc |
| 21 / 22 | SDA / SCL | I2C 100 kHz |

> [!WARNING]
> GPIO 34/35/36/39 chỉ là chân vào và không có điện trở kéo lên nội. **Không đưa tín hiệu 5 V trực tiếp vào ESP32**, phải đi qua mạch chuyển mức TXS0108E.

**Công tắc tốc độ** (giá trị đọc được: 0 = nối GND, 1 = hở):

| SLOW | FAST | Cấp | Tần số STEP |
|---|---|---|---|
| 0 | 1 | Chậm | 600 Hz |
| 1 | 1 | Vừa | 1200 Hz |
| 1 | 0 | Nhanh | 1800 Hz |
| 0 | 0 | ❌ Lỗi `SPEED_SWITCH_INVALID` | — |

---

## 🚀 Cài đặt và chạy

### 1. Firmware ESP32

**Yêu cầu:** Arduino IDE, gói **Arduino-ESP32 core 3.x** và thư viện **ESP32Servo** bản tương thích core 3.x. `WiFi`, `Wire`, `Preferences` có sẵn trong core. Không cần cài thư viện INA219 riêng.

1. Mở `ColorSortESP32_HW_StopReset/ColorSortESP32_HW_StopReset.ino`.
2. Chọn board **ESP32 Dev Module** (DevKit V1).
3. Nạp chương trình và mở Serial Monitor ở **9600 baud**. Nếu chạy đúng sẽ thấy:
   ```text
   WiFi: ESP32_ColorSort
   ESP32 IP: 192.168.4.1
   TCP Port: 5000
   ```

### 2. Phần mềm ColorSortHMI

**Yêu cầu:** Windows, **Visual Studio 2022** có workload *.NET desktop development*, **.NET 8 SDK**.

Các gói NuGet sẽ tự tải về khi restore:

| Gói | Phiên bản |
|---|---|
| Microsoft.ML.OnnxRuntime | 1.19.2 |
| OpenCvSharp4 / .Extensions / .runtime.win | 4.10.0.20241108 |
| System.IO.Ports | 8.0.0 |

```powershell
cd ColorSortHMI
dotnet restore
dotnet run
```

Hoặc mở `ColorSortHMI.csproj` (hay `.slnx`) trong Visual Studio rồi nhấn **F5**.

---

## 🕹️ Hướng dẫn vận hành

1. Cấp nguồn hệ thống và bật đèn buồng chụp.
2. Kết nối máy tính vào WiFi **`ESP32_ColorSort`** (mật khẩu `12345678`).
3. Mở ColorSortHMI, nhập địa chỉ `192.168.4.1` và nhấn kết nối.
4. Mở camera, chọn **HSV** hoặc **ResNet18**. Với ResNet18, bấm nạp file `.onnx`.
5. Chọn cấp tốc độ bằng công tắc vật lý.
6. Dọn sạch băng tải, rồi nhấn nút **START** vật lý.
7. Đặt **từng sản phẩm** lên đầu băng tải (trước IR3), cách nhau đủ xa.
8. Theo dõi trên Tab 1 (giám sát), Tab 3 (thống kê) và Tab 4 (động cơ).
9. Nhấn **STOP** để dừng.

> [!IMPORTANT]
> - Chỉ điều khiển START/STOP/tốc độ **bằng nút vật lý**. Nếu gửi lệnh này từ phần mềm, ESP32 sẽ trả `ERR:PHYSICAL_CONTROL_ONLY`.
> - START chỉ có hiệu lực khi phần mềm đã kết nối TCP.
> - Không đặt sản phẩm vào giữa IR3 và camera, hoặc sau camera. Mỗi lần IR hay camera bỏ sót một sản phẩm đều có thể làm lệch thứ tự FIFO.
> - **Sau khi dừng hoặc gặp lỗi:** nhấn STOP. ESP32 xóa FIFO, chờ servo về HOME rồi gửi `ACK:STOP_RESET`. Dọn sạch băng tải trước khi START lại.
> - Nút STOP trong firmware **không thay thế mạch dừng khẩn cấp phần cứng**.

---

## 🖥️ Giao diện ColorSortHMI

| Tab | Chức năng |
|---|---|
| **1. Giám sát & nhận dạng** | Hình camera kèm khung ROI, kết quả và độ tin cậy, chọn HSV/ResNet18, nạp ONNX, chỉ báo Q0/Q1/Q2, servo, IR, tốc độ, nút vật lý |
| **2. Xử lý ảnh & Hiệu chỉnh HSV** | Chỉnh ROI, độ sáng, độ tương phản, Gaussian, phép hình thái, cân bằng trắng, ngưỡng HSV; xem mặt nạ màu; lưu/nạp `vision_config.json` |
| **3. Thống kê, Biểu đồ & Lịch sử** | Đếm theo màu và phương pháp, lịch sử SENT/ACK/REJECT/DONE/CLEARED, xuất `ColorSort_Report_*.csv` |
| **4. Giám sát động cơ** | RPM và góc trục (AS5600), biểu đồ RPM và IR; dòng, áp, công suất, dòng đỉnh của 2 servo (INA219) |
| **5. Cài đặt Delay** | Đọc (`GETCFG`) và ghi (`SETCFG`) thời gian trễ, thời gian đẩy/thu, thời gian khóa IR vào NVS |

### Nhận dạng màu

- **HSV:** chuyển BGR → HSV, tạo mặt nạ màu (màu đỏ ghép từ 2 dải Hue), lọc bằng phép mở/đóng hình thái, chọn màu có vùng lớn nhất. Sản phẩm được coi là có mặt khi vùng màu chiếm **≥ 12%** ROI.
- **ResNet18:** đổi ảnh về 224×224, chuyển RGB, chuẩn hóa theo ImageNet, tạo tensor `1×3×224×224` rồi chọn lớp có Softmax cao nhất.
  - Thứ tự nhãn mặc định: `blue, red, yellow` (theo thứ tự chữ cái của PyTorch `ImageFolder`). Phải khớp với `class_to_idx` lúc huấn luyện.
  - Nếu chưa nạp mô hình, phần mềm tự dùng HSV.
- **Điều kiện gửi mã màu:** độ tin cậy ≥ **80%** (chỉnh được 30–99%), chống lặp **300 ms** (chỉnh được 200–10000 ms). Mỗi lượt vật qua ROI chỉ gửi 1 mã và phải chờ `ACK`/`REJECT` mới gửi mã tiếp theo.

---

## 📡 Giao thức TCP

ESP32 là **TCP Server** tại `192.168.4.1:5000`. Mỗi bản tin là một dòng văn bản, kết thúc bằng `\n`.

### Máy tính → ESP32

| Lệnh | Ý nghĩa |
|---|---|
| `Y` / `B` / `R` | Kết quả nhận dạng: vàng / xanh / đỏ |
| `GETCFG` | Đọc cấu hình thời gian |
| `SETCFG:a,b,c,d,e,f,g,h,i,j` | Ghi cấu hình gồm 10 giá trị (xem [phần cấu hình](#️-cấu-hình-và-tham-số)) |

### ESP32 → Máy tính

| Bản tin | Ý nghĩa |
|---|---|
| `ENTRY:n` | IR3 phát hiện sản phẩm thứ n |
| `ACK:Y\|B\|R` | Đã nhận mã màu và thêm vào Q1 |
| `REJECT:<màu>:<lý do>` | Từ chối mã màu: `NOT_RUNNING`, `NO_ENTRY`, `QUEUE_FULL` |
| `PUSH:1\|2` | Servo 1 hoặc 2 bắt đầu đẩy |
| `DONE:Y\|B\|R` | Xong một sản phẩm theo logic điều khiển (không xác nhận sản phẩm đã rơi vào máng) |
| `STATE:RUN\|STOP` | Trạng thái băng tải |
| `ACK:STOP_RESET` | Đã xóa FIFO sau STOP |
| `ACK:CFG` + `CFG:...` | Đã lưu cấu hình / gửi lại cấu hình hiện tại |
| `ERR:<mã>` | Lỗi, hệ thống bị khóa: `QUEUE_FULL`, `SERVO1_BUSY`, `SERVO2_BUSY`, `SPEED_SWITCH_INVALID`, `PWM_FAILED`, `CFG_STOP_FIRST`, ... |
| `WARN:<mã>` | Cảnh báo: `CLIENT_LOST`, `NO_HMI`, `IR1_IGNORED_GATE`, `UNEXPECTED_SENSOR1`, `ENTRY_WHILE_STOPPED`, ... |
| `TELEM:...` | Thông số giám sát, gửi mỗi **250 ms** và ngay sau `ENTRY`/`ACK` |

### Ví dụ bản tin TELEM

```text
TELEM:IR1=0,IR2=0,IR3=1,Q0=1,IN=4,CLASSIFIED=3,DROP0=0,RST=0,Q1=2,Q2=1,Q1C=YB,Q2C=R,
A1=-,A2=-,RUN=1,LOCK=0,G1=0,G2=0,P1=0,P2=0,SPD=MEDIUM,HZ=1200,START=0,STOP=0,ASOK=1,
S1=175,S2=175,RAW=1024,ANGLE_DEG=90.00,RPM=30.00,INA1OK=1,INA2OK=1,I1=350.00,V1=5.980,
PK1=500.00,I2=120.00,V2=5.990,PK2=180.00
```

*(Bản tin thật nằm trên một dòng. Đây là dữ liệu minh họa, không phải kết quả đo.)*

| Trường | Ý nghĩa |
|---|---|
| `IN`, `CLASSIFIED`, `DROP0` | Tổng sản phẩm vào, số đã gán màu, số bị hủy khi chưa có màu (`IN = CLASSIFIED + Q0 + DROP0`) |
| `Q1C`, `Q2C` | Các mã màu đang chờ trong Q1 và Q2, theo thứ tự |
| `P1`, `P2` | Pha servo: 0 rảnh, 1 đẩy, 2 thu về, 3 chờ Delay |
| `G1`, `G2` | IR1/IR2 đang bị khóa (1) hay đang nhận tín hiệu (0) |
| `RST` | Số lần đã xóa FIFO, giúp phần mềm đồng bộ lại |
| `ASOK`, `INA1OK`, `INA2OK` | Cảm biến hợp lệ hay không. Khi một cảm biến lỗi, các giá trị đo của nó không được gửi. |

---

## ⚙️ Cấu hình và tham số

### Thời gian (Tab 5, lưu trong NVS)

Thứ tự 10 giá trị của `SETCFG` (mặc định: `500,500,300,300,150,150,600,600,800,800`):

| # | Tham số | Giới hạn (ms) |
|---|---|---|
| 1–2 | Delay servo 1 / servo 2, tốc độ **chậm** | 0–5000 |
| 3–4 | Delay servo 1 / servo 2, tốc độ **vừa** | 0–5000 |
| 5–6 | Delay servo 1 / servo 2, tốc độ **nhanh** | 0–5000 |
| 7 | Thời gian giữ lệnh đẩy | 500–5000 |
| 8 | Thời gian chờ thu về | 500–5000 |
| 9–10 | Thời gian khóa IR1 / IR2, tính từ lúc PUSH | 0–5000 |

> [!NOTE]
> Giá trị mặc định chỉ để chạy thử. Thời gian trễ đã hiệu chỉnh qua thực nghiệm nằm ở [bảng kết quả](#-kết-quả-thực-nghiệm). `SETCFG` chỉ được chấp nhận khi băng tải đã dừng và servo đã về HOME.

### Hằng số trong firmware

| Hằng số | Mặc định | Mô tả |
|---|---|---|
| `SSID` / `PASSWORD` | `ESP32_ColorSort` / `12345678` | Tên và mật khẩu WiFi do ESP32 phát |
| `SPEED_HZ[]` | `{600, 1200, 1800}` | Tần số STEP của 3 cấp tốc độ |
| `HOME` / `PUSH` | `175` / `5` | Góc nghỉ / góc đẩy của servo |
| `ACTIVE` / `ENTRY_ACTIVE` | `HIGH` / `LOW` | Mức tích cực của IR1, IR2 / của IR3 |
| `INA_SHUNT_OHM[]` | `{0.100, 0.100}` | Điện trở shunt của từng INA219 |
| `ROLLER_DIAMETER_MM` | `0` | Đường kính con lăn. Khi > 0, firmware gửi thêm tốc độ băng tải `M_MIN` (m/phút). |
| `TELEM_MS` | `250` | Chu kỳ gửi TELEM |

### Cấu hình xử lý ảnh mặc định (`VisionConfig`)

| Màu | H | S | V |
|---|---|---|---|
| Đỏ (dải thấp) | 0–10 | 90–255 | 60–255 |
| Đỏ (dải cao) | 168–179 | 90–255 | 60–255 |
| Vàng | 18–38 | 90–255 | 80–255 |
| Xanh dương | 95–135 | 80–255 | 50–255 |

ROI mặc định 224×224, đặt giữa khung hình 640×480. Kernel làm mờ 5, kernel hình thái 5.

---

## 📈 Kết quả thực nghiệm

| Hạng mục | Kết quả |
|---|---|
| Điện áp các khối nguồn | Sai số < 0,5% |
| Vận tốc băng tải (600 / 1200 / 1800 Hz) | 1,46 / 2,84 / 3,77 cm/s |
| Một lần đẩy – thu về | 1,135 s (servo 1), 1,208 s (servo 2) |
| ResNet18, tập test 120 ảnh | **Accuracy 99,17%**, F1 trung bình 99,17% |
| Phân loại khi ánh sáng mạnh / bình thường | **100%** (40/40 mẫu) |
| Phân loại khi môi trường tối | 75% (30/40 mẫu, các mẫu sai đều là màu vàng) |

**Bộ dữ liệu ResNet18:** 1620 ảnh, chia 1200 train / 300 validation / 120 test, mỗi lớp màu 540 ảnh. Huấn luyện 15 epoch.

**Thời gian trễ đã hiệu chỉnh qua thực nghiệm (ms):**

| Cấp tốc độ | Servo 1 (vàng) | Servo 2 (xanh) |
|---|---|---|
| Chậm (600 Hz) | 1400 | 800 |
| Vừa (1200 Hz) | 400 | 80 |
| Nhanh (1800 Hz) | 250 | 0 |

---

## ⚠️ Hạn chế và hướng phát triển

**Hạn chế**
- Động cơ bước đôi khi mất bước, làm vị trí thực tế của sản phẩm lệch so với tính toán
- Độ chính xác giảm mạnh khi thiếu sáng
- Chưa có thực nghiệm so sánh định lượng giữa HSV và ResNet18
- Chưa đánh giá định lượng FIFO, TCP và độ ổn định khi chạy lâu
- INA219 chỉ dùng để giám sát. Mốc 900/1200 mA chỉ là cảnh báo tham khảo, **không tự ngắt khi quá dòng**
- Servo không gửi phản hồi vị trí; `DONE` không xác nhận sản phẩm đã rơi vào máng
- Không có điều khiển vòng kín theo RPM

**Hướng phát triển**
- Phân loại theo mã QR, mã vạch, hình dạng và kích thước
- Dùng AI phát hiện lỗi và kiểm tra chất lượng bề mặt
- Thay servo bằng xi lanh khí nén có cảm biến hành trình
- Tự hiệu chỉnh thời gian trễ theo vận tốc đo được từ AS5600
- Bảo vệ quá dòng bằng phần cứng; giám sát từ xa theo hướng IoT

---

## 🛠️ Công cụ phát triển

| Mục đích | Công cụ |
|---|---|
| Firmware | Arduino IDE, Arduino-ESP32 core 3.x |
| Phần mềm giám sát | Visual Studio 2026, C# .NET 8 WinForms |
| Xử lý ảnh / AI | OpenCvSharp4, ONNX Runtime, PyTorch (huấn luyện ResNet18) |
| Mạch và PCB | EasyEDA |
| Cơ khí | CAD, in 3D FDM bằng PETG |

---

## 👥 Thành viên

| Họ và tên | MSSV | Phân công công việc |
|---|---|---|
| Phạm Thanh Triều | 23021363 | Thiết kế app giao diện, cơ cấu chấp hành, truyền thông |
| Nguyễn Hoàng Tuyển | 23021351 | Thiết kế mạch điện tử, thuật toán điều khiển |
| Nguyễn Đình Trung | 23021367 | Điều chỉnh hệ thống phân biệt màu sắc, truyền thông giao tiếp ||

**Giảng viên hướng dẫn:** NCS. Nguyễn Tất Việt, NCS. Nguyễn Quốc Trưởng
