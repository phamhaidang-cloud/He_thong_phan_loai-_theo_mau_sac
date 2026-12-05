using System;

namespace ColorSortHMI.Models
{
    public class SortRecord
    {
        public int Index { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Mode { get; set; } = "HSV";
        public string ColorLabel { get; set; } = "none";
        public float Confidence { get; set; }
        public double ProcessingTimeMs { get; set; }
        public string CommandSent { get; set; } = "";
        public string EspStatus { get; set; } = "PENDING";
    }
}
