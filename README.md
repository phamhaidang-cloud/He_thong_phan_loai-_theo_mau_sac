# ColorSortHMI – phần mềm WinForms

Giao diện giám sát và nhận dạng màu cho băng tải phân loại. Phần mềm đọc camera, nhận dạng màu vật, gửi lệnh màu cho ESP32 qua WiFi (TCP) và hiển thị dữ liệu ESP32 gửi về.

## 1. Yêu cầu và chạy

- Windows, Visual Studio 2022 (workload .NET desktop development), .NET 8 SDK.
- Mở `ColorSortHMI.csproj` (hoặc `.slnx`), restore NuGet, nhấn F5.
- Thư viện NuGet: `OpenCvSharp4` (+ Extensions, runtime.win), `Microsoft.ML.OnnxRuntime`, `System.IO.Ports`.
- Cách dùng:
  1. Nối WiFi của ESP32 (`ESP32_ColorSort`, mật khẩu `12345678`).
  2. Nhấn **Kết nối WiFi** (mặc định `192.168.4.1`, cổng TCP 5000).
  3. Nhấn **Mở Camera**.
  4. Chọn chế độ nhận dạng: HSV hoặc ResNet18 (nạp file `.onnx`).
  5. Nhấn START bằng nút vật lý trên máy.
- File `.onnx` không đi kèm mã nguồn, dùng model bạn đã huấn luyện. Thứ tự lớp: blue, red, yellow (thứ tự mặc định của PyTorch `ImageFolder`).
- WinForms không điều khiển băng tải. START/STOP và công tắc tốc độ chỉ dùng nút vật lý, giao diện chỉ hiển thị trạng thái.

## 2. Các tab

**Tab 1 – Giám sát & nhận dạng**
- Hình camera kèm khung ROI xanh, nhãn màu và bounding box.
- Chọn cổng/IP, kết nối WiFi, mở camera, chọn chế độ HSV hoặc ResNet18.
- Ngưỡng tin cậy và thời gian chờ giữa hai lần gửi màu (cooldown, mặc định 300 ms).
- Kết quả nhận dạng trực tiếp, thẻ KPI, hàng đợi Q0/Q1/Q2, trạng thái servo.
- Nhãn trạng thái phần cứng: IR3, nấc tốc độ, tốc độ trục (vòng/phút), START/STOP.
- Ba nút lưu ảnh mẫu Dataset (red, yellow, blue) vào thư mục `DatasetCaptured/<màu>` cạnh file chạy.
- Nhật ký hệ thống, có nút **Lưu Log...**.

**Tab 2 – Xử lý ảnh & hiệu chỉnh HSV**
- Xem trước ROI sau tiền xử lý và mặt nạ HSV.
- Chỉnh độ tương phản, độ sáng, kernel làm mờ và kernel morphology.
- Chỉnh vị trí/kích thước ROI và ngưỡng phát hiện có vật.
- Chỉnh ngưỡng HSV cho từng màu.
- Lưu/nạp cấu hình ra file `.json`.

**Tab 3 – Thống kê, biểu đồ & lịch sử**
- Số lượng từng màu của phiên, biểu đồ cột, biểu đồ donut, đường độ trễ.
- Bảng lịch sử phân loại. Bản ghi bị ESP32 từ chối ghi là `REJECT`, bản ghi chưa xong khi STOP ghi là `CLEARED`.
- **Xuất báo cáo CSV** (UTF-8 có BOM, mở bằng Excel không lỗi tiếng Việt).
- **Đặt lại thống kê** chỉ xóa số liệu phía WinForms, không xóa bộ đếm trong ESP32.

**Tab 4 – Giám sát động cơ**
- Chỉ báo nấc tốc độ: chậm, vừa, nhanh.
- Thẻ băng tải: tốc độ trục theo **vòng/phút** (đo bằng AS5600), góc trục, nấc tốc độ + tần số bước, thời gian chạy, tình trạng trục. Thang đo thanh tải: 0–120 vòng/phút.
- Hai thẻ servo (vàng – INA219 0x40, xanh – INA219 0x41): dòng (mA), điện áp, công suất, dòng đỉnh, số lần đẩy, góc lệnh.
- Mốc 900 mA và 1200 mA chỉ là cảnh báo tham khảo, không xác nhận kẹt cơ khí. Góc servo là góc lệnh, không phải góc đo.
- Bốn biểu đồ thời gian thực: tốc độ trục AS5600 (vòng/phút), IR1, IR2, IR3.
- Khi AS5600 hoặc INA219 mất tín hiệu, giao diện hiện `—` thay vì số cũ. Nếu quá 3 giây không có telemetry, trạng thái chuyển sang "MẤT TÍN HIỆU".

**Tab 5 – Cài đặt Delay**
- Đọc/ghi 10 thông số thời gian của ESP32: delay servo 1/2 ở ba nấc tốc độ, thời gian đẩy, thời gian về, thời gian khóa IR1/IR2.
- Thứ tự gửi: `SETCFG:d1c,d2c,d1v,d2v,d1n,d2n,đẩy,về,khóaIR1,khóaIR2`.
- Khoảng cho phép: delay và khóa IR 0–5000 ms, thời gian đẩy/về 500–5000 ms.
- Nên dừng băng tải, chờ servo về HOME, đọc cấu hình, chỉnh rồi nhấn lưu. ESP32 trả `ACK:CFG` kèm `CFG:...` khi ghi thành công.

## 3. Giao thức HMI ↔ ESP32

TCP, mỗi dòng kết thúc bằng LF.

- **HMI gửi:** lệnh màu `Y` / `B` / `R`, `GETCFG`, `SETCFG:...`. Các lệnh `START`, `STOP`, `ESTOP`, `CLEAR`, `RESET`, `TEST1`, `TEST2`, `SPEED` từ HMI bị ESP32 từ chối.
- **HMI chỉ gửi màu khi** ESP32 báo có vật chưa gán màu ở Q0. Mỗi lúc chỉ có một lệnh màu chờ `ACK`/`REJECT` và snapshot kế tiếp. Nếu mất telemetry quá 3 giây, HMI không gửi màu.
- **ESP32 gửi:**
  - `TELEM:...` khoảng 250 ms một lần.
  - `ENTRY:n` khi phát hiện vật vào.
  - `ACK:Y/B/R`, `REJECT:<màu>:<lý do>`.
  - `PUSH:1/2`, `DONE:Y/B/R`.
  - `STATE:RUN` / `STATE:STOP`, `ACK:STOP_RESET`, `WARN:...`.
- Bản tin telemetry mẫu (ví dụ minh họa, không phải số đo):

```
TELEM:IR1=0,IR2=0,IR3=0,Q0=1,IN=4,CLASSIFIED=3,DROP0=0,RST=0,Q1=2,Q2=1,Q1C=YB,Q2C=R,A1=-,A2=-,RUN=1,LOCK=0,SPD=MEDIUM,HZ=1200,START=0,STOP=0,ASOK=1,S1=175,S2=175,RAW=1024,ANGLE_DEG=90.00,RPM=30.00
```

- Các trường HMI sử dụng:
  - Hàng đợi: `Q0`, `Q1`, `Q2`, `Q1C`, `Q2C`, `IN`, `CLASSIFIED`, `DROP0`.
  - Đồng bộ reset: `RST` tăng mỗi lần ESP32 reset FIFO để HMI đồng bộ lại, kể cả khi STOP xảy ra lúc mất kết nối.
  - Cảm biến: `IR1..3`.
  - Tốc độ: `SPD`, `HZ`.
  - Nút bấm: `START`, `STOP`.
  - Trục AS5600: `ASOK`, `RAW`, `ANGLE_DEG`, `RPM` (HMI hiển thị bằng vòng/phút). Khi `ASOK=0` ESP32 không gửi `RPM`/`RAW`/`ANGLE_DEG`.
  - Servo: `S1`, `S2`, `INA1OK`, `INA2OK`, `I1`, `I2`, `V1`, `V2`, `PK1`, `PK2`.
  - Khóa cảm biến và pha servo: `G1/G2` (1 = đang khóa), `P1/P2` (0 rảnh, 1 đẩy, 2 về, 3 chờ delay).
- Khi ESP32 không gửi `RPM`, HMI tự tính tốc độ từ hai lần đọc góc liên tiếp.

## 4. Cấu trúc mã nguồn

| File | Nội dung |
|---|---|
| `MainForm.cs` | Giao diện chính, tab 1–3, camera, kết nối, xuất CSV |
| `MainForm.MotorTelemetry.cs` | Tab 4, phân tích telemetry |
| `MainForm.QueueMonitor.cs` | Theo dõi hàng đợi Q0/Q1/Q2 |
| `MainForm.Timing.cs` | Tab 5 – cài đặt delay |
| `Controls/` | `MotorStatusCard`, `QueueStrip`, `StatsChartPanel`, `TelemetryChartPanel` |
| `Models/` | Cấu hình vision, trạng thái động cơ, snapshot hàng đợi, bản ghi phân loại |
| `Services/` | Xử lý ảnh (OpenCV), phân loại ResNet18 (ONNX), kết nối TCP, thống kê |

## 5. Lưu ý

- Cần nạp firmware ESP32 cùng phiên bản với bản WinForms này, nếu không telemetry và lệnh có thể không khớp.
- Chưa thử trên thiết bị thật trong bản này.
</Content>
