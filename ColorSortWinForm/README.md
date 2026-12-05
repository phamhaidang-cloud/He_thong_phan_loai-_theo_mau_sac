# ColorSortHMI – WiFi FIFO + IR3 + AS5600 + nút vật lý

## 1. Chạy chương trình
- Arduino IDE: chọn ESP32 Dev Module / ESP32 DevKit V1, Arduino-ESP32 core 3.x; thư viện ESP32Servo tương thích core 3.x. Wire và WiFi có sẵn. Nạp `../ColorSortESP32_HW_StopReset/ColorSortESP32_HW_StopReset.ino`.
- Serial Monitor 9600 baud. WiFi `ESP32_ColorSort`, mật khẩu `12345678`, TCP `192.168.4.1:5000`.
- Visual Studio 2022 có workload .NET desktop development và .NET 8 SDK: mở `ColorSortHMI.csproj` (hoặc `.slnx` nếu IDE hỗ trợ), restore NuGet, F5. Kết nối WiFi, mở camera, chọn HSV hoặc nạp ONNX, nhận dạng tự động, nhấn START bằng nút vật lý.
- Không đặt vật trên băng tải trước khi bắt đầu. Sau khi dừng/lỗi, nhấn STOP vật lý để xóa lỗi thông thường và FIFO. Chờ servo về HOME và ACK:STOP_RESET, dọn sạch băng tải, nhả STOP rồi START lại. STOP giữ số đầu vào, số đã gán màu, số DONE, bộ đếm màu và lịch sử. Vật chưa xử lý trong FIFO bị hủy; bản ghi chưa DONE được đánh dấu CLEARED. Tab 3 có nút riêng đặt lại thống kê WinForms. Bộ đếm ESP32 vẫn là bộ đếm theo thời gian cấp nguồn, không lưu qua mất nguồn.

## 2. GPIO theo SCH_Schematic1_2026-11-17.pdf
IR1=35, IR2=34, IR3=39 (VN); IR4=36 (VP) chưa dùng. Servo1=25, Servo2=26. TMC2209 STEP=18, DIR=17, EN=19, MS1=32, MS2=33. AS5600 SDA=21, SCL=22, 3.3V. START=27, STOP=14, SLOW=13, FAST=23. Nút nhấn nối GND khi nhấn; SLOW/FAST có điện trở kéo lên theo schematic. Jump_speed: pin1 GND, pin2 FAST, pin3 SLOW. Dùng công tắc có nấc giữa ngắt cả hai tiếp điểm; nối COM của công tắc về GND, hai ngả về FAST/SLOW (không suy ra thứ tự chân vật lý của công tắc từ connector).
- Chậm: SLOW=0 FAST=1, 600 Hz; vừa: 1/1, 1200 Hz; nhanh: 1/0, 1800 Hz. 0/0 duy trì sau debounce là lỗi. Chỉnh `SPEED_HZ[]` nếu cần. WinForms chỉ hiển thị nấc, không ghi đè công tắc.
- IR1/2 mặc định HIGH; IR3 tích cực LOW (`ENTRY_ACTIVE=LOW`), ghi nhận cạnh xuống HIGH → LOW khi phát hiện vật. GPIO34/35/39 chỉ input, không có pull-up nội. Dùng mạch chuyển mức 3.3V/5V trong schematic, tuyệt đối không đưa 5V trực tiếp vào GPIO ESP32.

## 3. Luồng phân loại
IR3 -> Q0 (chờ màu) -> camera ROI -> Q1 (chờ IR1) -> vàng: servo1; xanh/đỏ: Q2 -> IR2 -> xanh: servo2; đỏ: đi thẳng. Mỗi Q0/Q1/Q2 tối đa 32. ESP32 chỉ nhận màu khi RUN và Q0>0. Một lệnh màu đang chờ ACK/REJECT và snapshot; một vật phải rời ROI trước vật kế tiếp. Mặc định cooldown 300 ms, chỉnh theo băng tải. Chạy từng vật, đủ khoảng cách để camera nhận từng vật riêng và servo có đủ thời gian hoàn tất delay, đẩy, về và mở khóa cảm biến. Bỏ sót một lần IR/camera có thể làm lệch thứ tự; không đặt vật vào giữa IR3 và camera hoặc sau camera.
- START yêu cầu TCP WinForms kết nối; STOP vật lý ưu tiên, giữ STOP không cho START. STOP dừng băng tải ngay, xóa FIFO và lỗi quy trình; servo đang tác động hoàn tất về 175 độ trước ACK:STOP_RESET, giữ DONE. Không tự khởi động lại; không còn điều kiện tất cả IR phải thông thoáng để START. Dọn hết vật ra khỏi băng tải trước khi START. Lỗi phần cứng còn tồn tại không thể được sửa bằng STOP. Dừng/lỗi khi mất kết nối TCP được phát hiện. Đây không phải mạch dừng khẩn cấp an toàn phần cứng.
- Không có điều khiển vận hành từ WinForms. DIR=LOW. IR1/IR2 khóa độc lập 800 ms từ lúc servo tương ứng nhận lệnh PUSH, không khóa trong giai đoạn chờ Delay. Sau 800 ms, mở khi đầu vào ổn định ở mức không phát hiện vật, không cần chờ hết pha trở về.

## 4. AS5600
Đọc I2C 0x36, STATUS 0x0B và RAW ANGLE 0x0C–0x0D (12 bit); lấy mẫu khoảng 20 ms, cộng chênh lệch góc có xử lý vòng 4095↔0, tính RPM trong cửa sổ 200 ms. Khi không đọc được I2C, nam châm yếu/mạnh hoặc mất, ASOK=0 và HMI hiện — RPM, không giả lập tốc độ. Tốc độ STEP là giá trị đặt, RPM là tốc độ trục đo; không dùng AS5600 điều khiển kín hoặc ngắt tự động khi kẹt. Để đo tốc độ tuyến tính, đo đường kính con lăn và tỉ số truyền thực; chỉnh `ROLLER_DIAMETER_MM` và `ROLLER_REV_PER_SENSOR_REV` trong sketch. Giá trị mặc định đường kính 0 (chưa tính m/phút). Nếu AS5600 trên trục con lăn trực tiếp, tỉ số = 1. V (m/phút)=RPM×tỉ số×π×D(mm)/1000.

## 5. Giao diện và giao thức
Tab 1: giữ camera ROI xanh, Q0/số đã vào/số đã gán màu, Q1/Q2 theo thứ tự, servo đang chạy, chỉ báo IR3/tốc độ/nút vật lý. KPI CHỜ tính Q0 + Q1 + Q2 + sản phẩm servo đang xử lý. DONE là xác nhận chu trình, không xác nhận sản phẩm đã rơi máng. Tab 3: thống kê phiên và lịch sử như cũ, ghi REJECT nếu bị ESP32 từ chối. Tab 4: RPM/AS5600, góc trục, biểu đồ RPM và 3 IR, các chỉ báo nấc tốc độ. INA219 0x40 và 0x41 đo riêng dòng/áp hai servo; góc servo hiển thị là góc lệnh, không phải đo phản hồi.
TCP mỗi dòng kết thúc LF. Lệnh màu Y/B/R, GETCFG, SETCFG. Lệnh START/STOP/ESTOP/CLEAR/RESET/TEST1/TEST2/SPEED từ HMI bị từ chối. Bản tin mẫu:
```
TELEM:IR1=0,IR2=0,IR3=0,Q0=1,IN=4,CLASSIFIED=3,DROP0=0,RST=0,Q1=2,Q2=1,Q1C=YB,Q2C=R,A1=-,A2=-,RUN=1,LOCK=0,SPD=MEDIUM,HZ=1200,START=0,STOP=0,ASOK=1,S1=175,S2=175,RAW=1024,ANGLE_DEG=90.00,RPM=30.00
```
Mẫu trên là ví dụ, không phải kết quả đo. DROP0 là số lượt đầu vào chưa được gán màu đã hủy; IN = CLASSIFIED + Q0 + DROP0. RST tăng mỗi lần reset FIFO thành công để HMI đồng bộ cả khi STOP vật lý xảy ra lúc mất kết nối. ACK:STOP_RESET chỉ gửi sau DONE của các servo đang chạy; LOCK=1 trong khi đang đợi hoàn tất. HMI giữ nguyên số nhận dạng và DONE; lịch sử SENT/ACK còn lại được đánh dấu CLEARED. Khi ASOK=0 không gửi RPM/RAW/ANGLE_DEG. ENTRY:n khi phát hiện đầu vào, ACK:Y/B/R khi nhận màu, REJECT:<màu>:<lý do> khi từ chối, PUSH:1/2 và DONE:Y/B/R như trước. Bản tin đầy đủ gửi qua TCP khoảng 250 ms và ngay sau ENTRY/ACK màu; Serial Monitor in tóm tắt khoảng 1 giây để tránh nghẽn 9600 baud. Mất telemetry >3s, UI không dùng số FIFO cũ để gửi màu.

## 6. Cài đặt Delay (Tab 5)

- Thứ tự `SETCFG:500,500,300,300,150,150,600,600,800,800`: delay servo 1/2 ở tốc độ chậm, vừa, nhanh; thời gian giữ lệnh đẩy và chờ về chung cho 2 servo; thời gian khóa IR1/IR2 tính từ lệnh PUSH thực tế.
- Các giá trị ban đầu chỉ để chạy thử; không phải số đo thực nghiệm. Delay và khóa IR 0–5000 ms; thời gian đẩy/về 500–5000 ms. Servo được ra lệnh trực tiếp 175° -> 5° -> 175° (PWM 50 Hz), không chia góc nhỏ để làm chậm. Thời gian giữ lệnh ban đầu 600 ms không đảm bảo servo thực đã tới vị trí; tăng nếu tải cơ khí yêu cầu.
- Dừng băng tải bằng STOP, chờ servo về HOME, đọc cấu hình, chỉnh giá trị rồi nhấn Lưu vào ESP32. Firmware kiểm tra giới hạn, ghi NVS và trả ACK:CFG + CFG:...; nếu lỗi ghi, không đổi cấu hình đang chạy. Đọc lại sau khi mất nguồn để xác nhận. Chỉ đổi tốc độ giữa các lượt thử để tránh sai thời điểm khi sản phẩm đang di chuyển.
- STOP hủy các lệnh đẩy chưa bắt đầu, cho chu trình đang chạy kết thúc; giữ thống kê, xóa FIFO. Không có khóa SENSORS_NOT_CLEAR khi START. IR1/IR2 bất ngờ khi FIFO rỗng chỉ cảnh báo, không tự dừng. Giữ dừng khi mất TCP, lỗi PWM, tràn FIFO và công tắc không hợp lệ. Không bỏ ưu tiên STOP. Sau STOP/lỗi phải dọn hết sản phẩm để tránh lệch FIFO.
- Kiểm tra với từng vật ở tốc độ thấp, sau đó đo lại delay ở cả 3 nấc; kiểm tra STOP trong giai đoạn delay và đẩy, mất kết nối, lưu/đọc lại NVS sau mất nguồn. Không đưa tay vào cơ cấu đang chạy. STOP trong firmware không thay thế mạch dừng khẩn cấp phần cứng.

## 7. Trạng thái kiểm thử phiên bản mới
Chưa biên dịch với Arduino ESP32 core thật, chưa build/run WinForms trên Windows, chưa thử trên thiết bị thực. Mô hình ONNX không có trong ZIP nguồn; sử dụng model đã huấn luyện của bạn.

## 7. Thay đổi V3
- V3 chuyển cấu hình NVS sang khóa `v2`: lần nạp đầu giữ sáu Delay và hai thời gian servo đã lưu từ V2, đặt IR1/IR2 về 800 ms. Các lần khởi động sau giữ giá trị đã chỉnh từ Tab 5.
- Cảm biến không bị khóa khi chờ Delay. IR1 và IR2 mở độc lập khi đủ thời gian và tín hiệu đã thông. Mặc định 800 ms có thể hết trong pha servo về; nếu cần gạt vẫn che cảm biến, thời gian khóa thực tế dài hơn. Nếu cần gạt gây cạnh giả sau mở khóa, tăng thời gian tương ứng tại Tab 5.
- Telemetry G1/G2: 1 đang khóa, 0 nhận tín hiệu. P1/P2: 0 rảnh, 1 đẩy, 2 về, 3 chờ Delay. HMI hiển thị các trạng thái này ở FIFO. Nhật ký WARN:IR1_IGNORED_GATE / WARN:IR2_IGNORED_GATE báo cạnh bị bỏ qua trong thời gian khóa.
- Nếu một sản phẩm khác màu đi qua trong pha chờ, FIFO vẫn xử lý bình thường. Nếu sản phẩm tiếp theo cũng cần chính servo đang bận, firmware vẫn dừng với SERVO1_BUSY / SERVO2_BUSY để tránh ghi đè lệnh và phân loại sai. Cần giãn khoảng cách vật; không tự động đẩy muộn.
- IR2 được xử lý trước IR1 khi hai cạnh cùng xuất hiện để không lấy nhầm vật mới chuyển vào Q2.

## V3.3 - Hai INA219
- Dùng I2C chung GPIO21 SDA, GPIO22 SCL, 100 kHz với AS5600 0x36. INA219 số 1 = 0x40 (A0/A1 GND), số 2 = 0x41 (A0 VS, A1 GND). Kiểm tra cầu hàn theo module thực; không phải SPI. Cấp VCC logic 3.3 V và GND chung; pull-up SDA/SCL chỉ lên 3.3 V.
- Mỗi module đo nối tiếp dây dương cấp servo tương ứng: nguồn servo + -> VIN+; VIN- -> servo +. GND nguồn servo nối GND servo/ESP32. Không cấp servo từ chân 3.3 V ESP32. INA219 giới hạn điện áp bus 26 V; kiểm tra khả năng dòng và công suất điện trở shunt.
- Mặc định cả hai shunt R100 = 0.100 ohm. Nếu khác, chỉnh INA_SHUNT_OHM[2] trong sketch. Dòng mA = signed(raw shunt) x 0.01 / R_ohm; bus V = (raw bus >> 3) x 0.004. Công suất tải W = V x mA / 1000 trên HMI. Không cần cài thư viện INA219 riêng.
- Firmware luân phiên 2 kênh mỗi 25 ms (mỗi kênh khoảng 50 ms), thử khởi tạo lại sau lỗi 1 s, không delay chờ chuyển đổi. AS5600 vẫn chạy. I2C timeout 5 ms theo code gốc. Telemetry INA1OK/INA2OK là trạng thái độc lập; I1/I2 (mA), V1/V2 (V), PK1/PK2 (đỉnh trị tuyệt đối các mẫu từ lần truyền trước) chỉ gửi khi kênh hợp lệ. Ví dụ INA1OK=1,INA2OK=0,I1=350.00,V1=5.980,PK1=500.00. Đây là dữ liệu minh họa.
- Tab 4 hiển thị dòng có dấu, điện áp, công suất, peak mẫu và lỗi từng INA độc lập. 900/1200 mA là mốc cảnh báo tham khảo, không xác nhận kẹt, không ngắt servo/băng tải. Không giả lập dòng nếu mất cảm biến. Peak là cực đại đã lấy mẫu, không đảm bảo bắt được xung ngắn.
- NVS/tốc độ 600/1200/1800 Hz, FIFO, delay và khóa IR giữ nguyên. Firmware và HMI cần cập nhật cùng nhau. Kiểm tra từng module với đồng hồ và tải an toàn, sau đó chạy từng servo để xác nhận thứ tự 0x40/0x41. Chưa build Arduino/WinForms hoặc đo trên phần cứng thật.
