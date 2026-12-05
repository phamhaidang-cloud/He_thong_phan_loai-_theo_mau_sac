using System;

namespace ColorSortHMI.Models
{
    public enum MotorRunState
    {
        Offline,
        Stopped,
        Running,
        Actuating,
        Warning,
        Fault
    }

    public sealed class MotorTelemetryState
    {
        public double As5600Raw { get; set; }
        public double As5600Deg { get; set; }
        public double ConveyorRpm { get; set; }
        public string SpeedMode { get; set; } = "UNKNOWN";
        public bool As5600Valid { get; set; }
        public int StepHz { get; set; }
        public bool StartPressed { get; set; }
        public bool StopPressed { get; set; }
        public double? BeltMetersPerMinute { get; set; }
        public bool ConveyorRunning { get; set; }

        public bool Ina1Valid { get; set; }
        public bool Ina2Valid { get; set; }
        public double? Servo1BusV { get; set; }
        public double? Servo2BusV { get; set; }
        public double Servo1CurrentMa { get; set; }
        public double Servo2CurrentMa { get; set; }
        public double Servo1AngleDeg { get; set; }
        public double Servo2AngleDeg { get; set; }

        /// <summary>0 = Bình thường, 1 = Kẹt Servo 1, 2 = Kẹt Servo 2, 3 = Kẹt/trượt băng tải</summary>
        public int JamCode { get; set; }

        public int Ir1 { get; set; }
        public int Ir2 { get; set; }
        public int Ir3 { get; set; }

        public DateTime LastUpdated { get; set; } = DateTime.MinValue;
    }
}
