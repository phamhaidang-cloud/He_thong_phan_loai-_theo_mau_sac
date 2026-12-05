using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ColorSortHMI.Models;

namespace ColorSortHMI.Services
{
    public class StatisticsManager
    {
        private readonly object _sync = new();
        private readonly List<SortRecord> _records = new();
        private readonly List<double> _recentLatencies = new();
        private DateTime _sessionStart = DateTime.Now;

        public int RedCount { get; private set; }
        public int YellowCount { get; private set; }
        public int BlueCount { get; private set; }
        public int TotalCount => RedCount + YellowCount + BlueCount;

        public int ConfirmedDoneCount { get; private set; }
        public int InFlightQueueCount { get; private set; }

        public double AverageLatencyMs
        {
            get
            {
                lock (_sync)
                {
                    return _records.Count == 0 ? 0.0 : _records.Average(r => r.ProcessingTimeMs);
                }
            }
        }

        public double ThroughputPerMinute
        {
            get
            {
                double minutes = Math.Max(0.1, (DateTime.Now - _sessionStart).TotalMinutes);
                return TotalCount / minutes;
            }
        }

        public SortRecord AddRecord(string mode, string colorLabel, float confidence, double procMs, string commandSent, bool sentOk)
        {
            lock (_sync)
            {
                if (colorLabel == "red") RedCount++;
                else if (colorLabel == "yellow") YellowCount++;
                else if (colorLabel == "blue") BlueCount++;

                if (sentOk) InFlightQueueCount++;

                var record = new SortRecord
                {
                    Index = _records.Count + 1,
                    Timestamp = DateTime.Now,
                    Mode = mode,
                    ColorLabel = colorLabel,
                    Confidence = confidence,
                    ProcessingTimeMs = procMs,
                    CommandSent = commandSent,
                    EspStatus = sentOk ? "SENT" : "OFFLINE"
                };

                _records.Add(record);
                _recentLatencies.Add(procMs);
                if (_recentLatencies.Count > 30) _recentLatencies.RemoveAt(0);
                return record;
            }
        }

        public void MarkAck(string cmd)
        {
            lock (_sync)
            {
                var rec = _records.FirstOrDefault(r => r.CommandSent == cmd && r.EspStatus == "SENT");
                if (rec != null) rec.EspStatus = "ACK";
            }
        }

        public void MarkRejected(string cmd, string reason)
        {
            lock (_sync)
            {
                var rec = _records.FirstOrDefault(r => r.CommandSent == cmd && r.EspStatus == "SENT");
                if (rec != null) { rec.EspStatus = "REJECT:" + reason; if (InFlightQueueCount > 0) InFlightQueueCount--; }
            }
        }

        public void MarkDone(string cmd)
        {
            lock (_sync)
            {
                var rec = _records.FirstOrDefault(r => r.CommandSent == cmd && (r.EspStatus == "ACK" || r.EspStatus == "SENT"));
                if (rec != null) rec.EspStatus = "DONE";

                ConfirmedDoneCount++;
                if (InFlightQueueCount > 0) InFlightQueueCount--;
            }
        }

        public void ClearInFlight()
        {
            lock (_sync)
            {
                foreach (var record in _records.Where(r => r.EspStatus is "SENT" or "ACK"))
                    record.EspStatus = "CLEARED";
                InFlightQueueCount = 0;
            }
        }

        public List<SortRecord> GetRecordsSnapshot(string? colorFilter = null)
        {
            lock (_sync)
            {
                if (string.IsNullOrEmpty(colorFilter) || colorFilter == "all")
                    return _records.ToList();

                return _records.Where(r => r.ColorLabel.Equals(colorFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            }
        }

        public List<double> GetRecentLatencies()
        {
            lock (_sync)
            {
                return _recentLatencies.ToList();
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _records.Clear();
                _recentLatencies.Clear();
                RedCount = YellowCount = BlueCount = 0;
                ConfirmedDoneCount = 0;
                InFlightQueueCount = 0;
                _sessionStart = DateTime.Now;
            }
        }

        public void ExportCsv(string filePath)
        {
            var snapshot = GetRecordsSnapshot();
            var sb = new StringBuilder();
            sb.AppendLine("STT,ThoiGian,CheDo,MauPhanLoai,DoTinCay(%),ThoiGianXuLy(ms),LenhESP32,TrangThaiESP32");

            foreach (var r in snapshot)
            {
                sb.AppendLine(
                    $"{r.Index},{r.Timestamp:yyyy-MM-dd HH:mm:ss},{r.Mode},{r.ColorLabel},{r.Confidence * 100:F2},{r.ProcessingTimeMs:F2},{r.CommandSent},{r.EspStatus}");
            }

            // Xuất UTF-8 có BOM để Excel hiển thị đúng tiếng Việt
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
