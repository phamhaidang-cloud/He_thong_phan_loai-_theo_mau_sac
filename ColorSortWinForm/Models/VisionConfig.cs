using System;
using System.IO;
using System.Text.Json;

namespace ColorSortHMI.Models
{
    public class HsvRange
    {
        public int HMin { get; set; }
        public int HMax { get; set; }
        public int SMin { get; set; }
        public int SMax { get; set; }
        public int VMin { get; set; }
        public int VMax { get; set; }

        public HsvRange() { }

        public HsvRange(int hMin, int hMax, int sMin, int sMax, int vMin, int vMax)
        {
            HMin = hMin;
            HMax = hMax;
            SMin = sMin;
            SMax = sMax;
            VMin = vMin;
            VMax = vMax;
        }
    }

    public class VisionConfig
    {
        // ROI mặc định cho khung 640x480 (khối mẫu 30x30 mm đặt giữa băng tải)
        public bool CenterRoi { get; set; } = true;
        public int RoiX { get; set; } = 208;
        public int RoiY { get; set; } = 128;
        public int RoiWidth { get; set; } = 224;
        public int RoiHeight { get; set; } = 224;

        // Tiền xử lý ảnh
        public double ContrastAlpha { get; set; } = 1.0;     // 0.5 .. 2.5
        public int BrightnessBeta { get; set; } = 0;         // -100 .. 100
        public int BlurKernelSize { get; set; } = 5;         // số lẻ: 1, 3, 5, 7, 9
        public int MorphKernelSize { get; set; } = 5;        // số lẻ: 1, 3, 5, 7
        public bool EnableWhiteBalance { get; set; } = false;

        // Ngưỡng phát hiện có vật trong vùng ROI (%)
        public double MinObjectAreaPercent { get; set; } = 12.0;

        // Ngưỡng HSV chuẩn cho 3 màu (OpenCV Hue: 0..179, Sat: 0..255, Val: 0..255)
        public HsvRange RedLow { get; set; } = new(0, 10, 90, 255, 60, 255);
        public HsvRange RedHigh { get; set; } = new(168, 179, 90, 255, 60, 255);
        public HsvRange Yellow { get; set; } = new(18, 38, 90, 255, 80, 255);
        public HsvRange Blue { get; set; } = new(95, 135, 80, 255, 50, 255);

        public static VisionConfig CreateDefault() => new VisionConfig();

        public void SaveToFile(string path)
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(this, options);
            File.WriteAllText(path, json);
        }

        public static VisionConfig LoadFromFile(string path)
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<VisionConfig>(json) ?? CreateDefault();
        }
    }
}
