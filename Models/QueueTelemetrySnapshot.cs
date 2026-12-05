using System;
using System.Collections.Generic;
using System.Globalization;

namespace ColorSortHMI.Models
{
    // A single coherent snapshot of the ESP32 FIFO and actuators.
    public sealed record QueueTelemetrySnapshot(string Q1, string Q2, char A1, char A2, int Q0, uint Entered, uint Classified, uint DroppedUnclassified, uint ResetEpoch, bool Running, bool Locked)
    {
        // Optional V3 fields, kept nullable for compatibility with V2 firmware.
        public bool? Gate1 { get; init; }
        public bool? Gate2 { get; init; }
        public int? Phase1 { get; init; }
        public int? Phase2 { get; init; }
        public const int Capacity = 32;
        public int Pending => Q0 + Q1.Length + Q2.Length + (A1 == 'Y' ? 1 : 0) + (A2 == 'B' ? 1 : 0);

        public static bool TryParse(string line, out QueueTelemetrySnapshot? snapshot)
        {
            snapshot = null;
            if (!line.StartsWith("TELEM:", StringComparison.OrdinalIgnoreCase)) return false;
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string token in line.Substring(6).Split(','))
            {
                int sep = token.IndexOf('=');
                if (sep <= 0) continue;
                string key = token.Substring(0, sep).Trim();
                string value = token.Substring(sep + 1).Trim();
                if (!fields.TryAdd(key, value)) return false;
            }
            if (!ReadQueue(fields, "Q1", "Q1C", "YBR", out string q1) ||
                !ReadQueue(fields, "Q2", "Q2C", "BR", out string q2) ||
                !ReadActuator(fields, "A1", "YT-", out char a1) ||
                !ReadActuator(fields, "A2", "BT-", out char a2)) return false;
            uint dropped = 0, resetEpoch = 0;
            if (fields.TryGetValue("DROP0", out var dropText) && !uint.TryParse(dropText, NumberStyles.None, CultureInfo.InvariantCulture, out dropped)) return false;
            if (fields.TryGetValue("RST", out var resetText) && !uint.TryParse(resetText, NumberStyles.None, CultureInfo.InvariantCulture, out resetEpoch)) return false;
            if (!fields.TryGetValue("Q0", out var q0Text) || !int.TryParse(q0Text, NumberStyles.None, CultureInfo.InvariantCulture, out int q0) || q0 < 0 || q0 > Capacity ||
                !fields.TryGetValue("IN", out var inText) || !uint.TryParse(inText, NumberStyles.None, CultureInfo.InvariantCulture, out uint entered) ||
                !fields.TryGetValue("CLASSIFIED", out var classText) || !uint.TryParse(classText, NumberStyles.None, CultureInfo.InvariantCulture, out uint classified) ||
                (ulong)classified + dropped + (uint)q0 != entered ||
                !fields.TryGetValue("RUN", out var run) || (run != "0" && run != "1") ||
                !fields.TryGetValue("LOCK", out var locked) || (locked != "0" && locked != "1")) return false;
            bool? Gate(string key) => fields.TryGetValue(key, out var value) ? value switch { "0" => false, "1" => true, _ => (bool?)null } : null;
            int? Phase(string key) => fields.TryGetValue(key, out var value) && int.TryParse(value, out int phase) && phase >= 0 && phase <= 3 ? phase : (int?)null;
            snapshot = new QueueTelemetrySnapshot(q1, q2, a1, a2, q0, entered, classified, dropped, resetEpoch, run == "1", locked == "1")
            { Gate1 = Gate("G1"), Gate2 = Gate("G2"), Phase1 = Phase("P1"), Phase2 = Phase("P2") };
            return true;
        }

        private static bool ReadQueue(Dictionary<string, string> fields, string countKey, string dataKey,
            string allowed, out string result)
        {
            result = "";
            if (!fields.TryGetValue(countKey, out string? rawCount) ||
                !int.TryParse(rawCount, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
                count < 0 || count > Capacity || !fields.TryGetValue(dataKey, out string? data)) return false;
            if (data == "-") data = "";
            else if (data.Length == 0) return false;
            if (data.Length != count) return false;
            foreach (char c in data) if (allowed.IndexOf(c) < 0) return false;
            result = data;
            return true;
        }

        private static bool ReadActuator(Dictionary<string, string> fields, string key, string allowed, out char value)
        {
            value = '-';
            if (!fields.TryGetValue(key, out string? raw) || raw.Length != 1 || allowed.IndexOf(raw[0]) < 0) return false;
            value = raw[0];
            return true;
        }
    }
}
