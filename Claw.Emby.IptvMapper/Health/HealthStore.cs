using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claw.Emby.IptvMapper.Health
{
    public class ChannelHealthRecord
    {
        public string Key { get; set; }
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
        public string ChannelName { get; set; }
        /// <summary>Online | Offline | Unknown | Skipped</summary>
        public string Status { get; set; } = "Unknown";
        public string LastCheckUtc { get; set; }
        public int ConsecutiveFails { get; set; }
        public string Reason { get; set; }
        /// <summary>Health state says the channel is offline (tag should be present).</summary>
        public bool Offline { get; set; }
        /// <summary>Name before the optional offline marker was appended.</summary>
        public string BaseName { get; set; }
        public bool MarkerApplied { get; set; }
        /// <summary>Health itself added the Tags lock on this channel (released by Health when back online, unless the mapper owns it).</summary>
        public bool HealthAddedTagsLock { get; set; }
        /// <summary>Health itself added the Name lock (for the optional marker).</summary>
        public bool HealthAddedNameLock { get; set; }
        public long LastTtfbMs { get; set; }
        /// <summary>1.5.4: one-way hash of the numeric stream id (never the URL). Lets this record follow the channel through a rename.</summary>
        public string StreamId { get; set; }

        public ChannelHealthRecord Clone() { return (ChannelHealthRecord)MemberwiseClone(); }
    }

    public class HealthState
    {
        public int SchemaVersion { get; set; } = 1;
        public string LastDiffRunLocal { get; set; }
        public string LastScanRunLocal { get; set; }
        public string LastDiffSummary { get; set; }
        public string LastScanSummary { get; set; }
        public List<ChannelHealthRecord> Channels { get; set; } = new List<ChannelHealthRecord>();
    }

    /// <summary>JSON files in &lt;Emby data&gt;\claw-iptvmapper\health. Never stores stream URLs.</summary>
    public class HealthStore
    {
        private readonly string _dir;
        private readonly object _lock = new object();
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public HealthStore(string dataPath)
        {
            _dir = Path.Combine(dataPath, "claw-iptvmapper", "health");
        }

        public string Directory => _dir;

        private string SnapPath(string tunerId) => Path.Combine(_dir, "snapshot_" + Safe(tunerId) + ".json");
        private string StatePath => Path.Combine(_dir, "health-state.json");
        private string HistoryPath => Path.Combine(_dir, "diff-history.json");

        private static string Safe(string s)
        {
            return new string((s ?? "x").Where(char.IsLetterOrDigit).ToArray());
        }

        public TunerSnapshot LoadSnapshot(string tunerId)
        {
            lock (_lock) return Read<TunerSnapshot>(SnapPath(tunerId));
        }

        public void SaveSnapshot(TunerSnapshot s)
        {
            lock (_lock) Write(SnapPath(s.TunerHostId), s);
        }

        public HealthState LoadState()
        {
            lock (_lock) return Read<HealthState>(StatePath) ?? new HealthState();
        }

        public void SaveState(HealthState s)
        {
            lock (_lock) Write(StatePath, s);
        }

        public List<DiffRun> LoadHistory()
        {
            lock (_lock) return Read<List<DiffRun>>(HistoryPath) ?? new List<DiffRun>();
        }

        public void AddHistory(DiffRun run, int keep = 60)
        {
            lock (_lock)
            {
                var h = Read<List<DiffRun>>(HistoryPath) ?? new List<DiffRun>();
                h.Insert(0, run);
                if (h.Count > keep) h = h.Take(keep).ToList();
                Write(HistoryPath, h);
            }
        }

        private string ScanRunPath => Path.Combine(_dir, "scan-run.json");

        public ScanRunRecord LoadScanRun()
        {
            lock (_lock) return Read<ScanRunRecord>(ScanRunPath);
        }

        public void SaveScanRun(ScanRunRecord r)
        {
            lock (_lock) Write(ScanRunPath, r);
        }

        public void DeleteScanRun()
        {
            lock (_lock)
            {
                try { if (File.Exists(ScanRunPath)) File.Delete(ScanRunPath); } catch { }
            }
        }
        private static T Read<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOpts);
            }
            catch
            {
                return null;
            }
        }

        private void Write<T>(string path, T value)
        {
            System.IO.Directory.CreateDirectory(_dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOpts));
            File.Move(tmp, path, true);
        }
    }
}
