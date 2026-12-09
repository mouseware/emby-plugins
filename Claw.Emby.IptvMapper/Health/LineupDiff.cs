using System;
using System.Collections.Generic;
using System.Linq;

namespace Claw.Emby.IptvMapper.Health
{
    public class SnapshotChannel
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string TvgId { get; set; }
        public string Number { get; set; }
    }

    /// <summary>Previous M3U lineup of one tuner (no stream URLs).</summary>
    public class TunerSnapshot
    {
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
        public string SavedUtc { get; set; }
        public List<SnapshotChannel> Channels { get; set; } = new List<SnapshotChannel>();
    }

    public class DiffEntry
    {
        public string Key { get; set; }
        public string Name { get; set; }
    }

    /// <summary>One tuner's comparison of the fresh M3U with the previous snapshot.</summary>
    public class TunerDiff
    {
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
        public string CheckedUtc { get; set; }
        public bool Baseline { get; set; }
        public bool FetchFailed { get; set; }
        public string Error { get; set; }
        public int PreviousCount { get; set; }
        public int CurrentCount { get; set; }
        public List<DiffEntry> Added { get; set; } = new List<DiffEntry>();
        public List<DiffEntry> Removed { get; set; } = new List<DiffEntry>();
    }

    public class DiffRun
    {
        public string Id { get; set; }
        public string DateUtc { get; set; }
        public string Trigger { get; set; }
        public List<TunerDiff> Tuners { get; set; } = new List<TunerDiff>();
    }

    public static class LineupDiff
    {
        public static List<SnapshotChannel> ToSnapshotChannels(string tunerHostId, IList<M3uChannel> channels)
        {
            var keys = ChannelKeys.UniqueKeys(tunerHostId, channels);
            var list = new List<SnapshotChannel>(channels.Count);
            for (var i = 0; i < channels.Count; i++)
            {
                list.Add(new SnapshotChannel { Key = keys[i], Name = channels[i].Name, TvgId = channels[i].TvgId, Number = channels[i].Number });
            }

            return list;
        }

        public static TunerDiff Compare(string tunerHostId, string tunerName, TunerSnapshot previous, List<SnapshotChannel> current)
        {
            var d = new TunerDiff
            {
                TunerHostId = tunerHostId,
                TunerName = tunerName,
                CheckedUtc = DateTime.UtcNow.ToString("o"),
                CurrentCount = current?.Count ?? 0
            };

            if (previous == null)
            {
                d.Baseline = true;
                return d;
            }

            d.PreviousCount = previous.Channels?.Count ?? 0;
            var prev = new Dictionary<string, SnapshotChannel>(StringComparer.Ordinal);
            foreach (var c in previous.Channels ?? new List<SnapshotChannel>())
            {
                if (c?.Key != null && !prev.ContainsKey(c.Key)) prev[c.Key] = c;
            }

            var cur = new Dictionary<string, SnapshotChannel>(StringComparer.Ordinal);
            foreach (var c in current ?? new List<SnapshotChannel>())
            {
                if (c?.Key != null && !cur.ContainsKey(c.Key)) cur[c.Key] = c;
            }

            foreach (var kv in cur)
            {
                if (!prev.ContainsKey(kv.Key))
                {
                    d.Added.Add(new DiffEntry { Key = kv.Key, Name = kv.Value.Name });
                }
            }

            foreach (var kv in prev)
            {
                if (!cur.ContainsKey(kv.Key))
                {
                    d.Removed.Add(new DiffEntry { Key = kv.Key, Name = kv.Value.Name });
                }
            }

            d.Added = d.Added.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            d.Removed = d.Removed.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return d;
        }
    }
}
