using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Claw.Emby.IptvMapper.Health
{
    public class SnapshotChannel
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string TvgId { get; set; }
        public string Number { get; set; }
        /// <summary>1.5.4: M3U group-title (information only). Missing in older snapshots.</summary>
        public string Group { get; set; }
        /// <summary>1.5.4: one-way hash of the numeric stream id (never the URL). Missing in older snapshots.</summary>
        public string StreamId { get; set; }
    }

    /// <summary>Previous M3U lineup of one tuner (no stream URLs).</summary>
    public class TunerSnapshot
    {
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
        public string SavedUtc { get; set; }
        public List<SnapshotChannel> Channels { get; set; } = new List<SnapshotChannel>();
    }

    /// <summary>A New (Added) or Deleted (Removed) channel. Property names are unchanged from 1.5.3 so old history loads.</summary>
    public class DiffEntry
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Number { get; set; }
        public string Group { get; set; }
    }

    /// <summary>1.5.4: the same channel whose name changed.</summary>
    public class ChangedEntry
    {
        public string Key { get; set; }
        public string OldKey { get; set; }
        public string OldName { get; set; }
        public string NewName { get; set; }
        public string Number { get; set; }
        public string OldNumber { get; set; }
        public string Group { get; set; }
        public string OldGroup { get; set; }
        /// <summary>key | stream | number</summary>
        public string MatchedBy { get; set; }
    }

    /// <summary>A channel whose key changed between two snapshots (used to move its Health record to the new key).</summary>
    public class Relink
    {
        public string OldKey { get; set; }
        public string NewKey { get; set; }
        public string NewName { get; set; }
        public string StreamId { get; set; }
        public string MatchedBy { get; set; }
    }

    /// <summary>One tuner's comparison of the fresh M3U with the previous snapshot. Added = New, Removed = Deleted.</summary>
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
        public List<ChangedEntry> Changed { get; set; } = new List<ChangedEntry>();
        /// <summary>Candidate pairs that could not be told apart (duplicate numbers or stream ids); listed as New and Deleted.</summary>
        public int Ambiguous { get; set; }

        public TunerDiff Clone() { return (TunerDiff)MemberwiseClone(); }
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
        public const string DefaultMarker = " [Offline]";

        public static List<SnapshotChannel> ToSnapshotChannels(string tunerHostId, IList<M3uChannel> channels)
        {
            var keys = ChannelKeys.UniqueKeys(tunerHostId, channels);
            var list = new List<SnapshotChannel>(channels.Count);
            for (var i = 0; i < channels.Count; i++)
            {
                list.Add(new SnapshotChannel
                {
                    Key = keys[i],
                    Name = channels[i].Name,
                    TvgId = channels[i].TvgId,
                    Number = channels[i].Number,
                    Group = channels[i].Group,
                    StreamId = StreamIds.FromUrl(channels[i].StreamUrl)
                });
            }

            return list;
        }

        /// <summary>Name used to decide "did the name change": offline marker removed, trimmed, whitespace collapsed.</summary>
        public static string PlainName(string name, string marker)
        {
            var n = (name ?? string.Empty).Trim();
            foreach (var mk in new[] { (marker ?? string.Empty).Trim(), DefaultMarker.Trim() })
            {
                if (mk.Length == 0) continue;
                while (n.Length >= mk.Length && n.EndsWith(mk, StringComparison.Ordinal)) n = n.Substring(0, n.Length - mk.Length).TrimEnd();
            }

            return Regex.Replace(n, @"\s+", " ");
        }

        public static TunerDiff Compare(string tunerHostId, string tunerName, TunerSnapshot previous, List<SnapshotChannel> current)
        {
            List<Relink> relinks;
            return Compare(tunerHostId, tunerName, previous, current, null, out relinks);
        }

        /// <summary>
        /// Pairs previous and current channels in passes: exact key, then stream-id hash, then channel number (only when it
        /// is unique in both lineups). Paired channels whose name differs are Changed; unpaired ones are New or Deleted.
        /// Ambiguous candidates are not paired. <paramref name="relinks"/> lists every pair whose key changed.
        /// </summary>
        public static TunerDiff Compare(string tunerHostId, string tunerName, TunerSnapshot previous, List<SnapshotChannel> current, string offlineMarker, out List<Relink> relinks)
        {
            relinks = new List<Relink>();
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
            var prevList = Dedup(previous.Channels);
            var curList = Dedup(current);
            var curByKey = new Dictionary<string, SnapshotChannel>(StringComparer.Ordinal);
            foreach (var c in curList) curByKey[c.Key] = c;
            var prevKeys = new HashSet<string>(prevList.Select(p => p.Key), StringComparer.Ordinal);

            var pairs = new List<Pair>();
            var unPrev = new List<SnapshotChannel>();
            foreach (var p in prevList)
            {
                SnapshotChannel c;
                if (curByKey.TryGetValue(p.Key, out c)) pairs.Add(new Pair { Prev = p, Cur = c, By = "key" });
                else unPrev.Add(p);
            }

            var unCur = curList.Where(c => !prevKeys.Contains(c.Key)).ToList();
            var blocked = new HashSet<SnapshotChannel>();
            d.Ambiguous += PairBy(unPrev, unCur, prevList, curList, x => x.StreamId, pairs, blocked, "stream");
            d.Ambiguous += PairBy(unPrev, unCur, prevList, curList, x => NumberOf(x), pairs, blocked, "number");

            foreach (var pr in pairs)
            {
                var oldName = PlainName(pr.Prev.Name, offlineMarker);
                var newName = PlainName(pr.Cur.Name, offlineMarker);
                if (!string.Equals(oldName, newName, StringComparison.Ordinal))
                {
                    d.Changed.Add(new ChangedEntry
                    {
                        Key = pr.Cur.Key,
                        OldKey = pr.Prev.Key,
                        OldName = oldName,
                        NewName = newName,
                        Number = pr.Cur.Number,
                        OldNumber = pr.Prev.Number,
                        Group = pr.Cur.Group,
                        OldGroup = pr.Prev.Group,
                        MatchedBy = pr.By
                    });
                }

                if (!string.Equals(pr.Prev.Key, pr.Cur.Key, StringComparison.Ordinal))
                {
                    relinks.Add(new Relink { OldKey = pr.Prev.Key, NewKey = pr.Cur.Key, NewName = pr.Cur.Name, StreamId = pr.Cur.StreamId, MatchedBy = pr.By });
                }
            }

            foreach (var c in unCur) d.Added.Add(new DiffEntry { Key = c.Key, Name = c.Name, Number = c.Number, Group = c.Group });
            foreach (var p in unPrev) d.Removed.Add(new DiffEntry { Key = p.Key, Name = p.Name, Number = p.Number, Group = p.Group });
            d.Added = d.Added.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            d.Removed = d.Removed.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            d.Changed = d.Changed.OrderBy(x => x.NewName, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.OldName, StringComparer.OrdinalIgnoreCase).ToList();
            return d;
        }

        private class Pair
        {
            public SnapshotChannel Prev;
            public SnapshotChannel Cur;
            public string By;
        }

        private static string NumberOf(SnapshotChannel c)
        {
            var n = (c.Number ?? string.Empty).Trim();
            return n.Length == 0 ? null : n.ToLowerInvariant();
        }

        private static List<SnapshotChannel> Dedup(IEnumerable<SnapshotChannel> list)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var res = new List<SnapshotChannel>();
            foreach (var c in list ?? Enumerable.Empty<SnapshotChannel>())
            {
                if (c?.Key == null || !seen.Add(c.Key)) continue;
                res.Add(c);
            }

            return res;
        }

        /// <summary>One pairing pass over the still unpaired channels. Returns the number of ambiguous groups.</summary>
        private static int PairBy(List<SnapshotChannel> unPrev, List<SnapshotChannel> unCur, List<SnapshotChannel> allPrev, List<SnapshotChannel> allCur,
            Func<SnapshotChannel, string> sel, List<Pair> pairs, HashSet<SnapshotChannel> blocked, string by)
        {
            var prevAll = allPrev.Select(sel).Where(v => !string.IsNullOrEmpty(v)).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var curAll = allCur.Select(sel).Where(v => !string.IsNullOrEmpty(v)).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var gp = unPrev.Where(x => !blocked.Contains(x) && !string.IsNullOrEmpty(sel(x))).GroupBy(sel, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var gc = unCur.Where(x => !blocked.Contains(x) && !string.IsNullOrEmpty(sel(x))).GroupBy(sel, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var ambiguous = 0;
            foreach (var kv in gp.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                List<SnapshotChannel> cs;
                if (!gc.TryGetValue(kv.Key, out cs)) continue;
                var unique = kv.Value.Count == 1 && cs.Count == 1 && prevAll[kv.Key] == 1 && curAll[kv.Key] == 1;
                if (unique)
                {
                    pairs.Add(new Pair { Prev = kv.Value[0], Cur = cs[0], By = by });
                    unPrev.Remove(kv.Value[0]);
                    unCur.Remove(cs[0]);
                }
                else
                {
                    ambiguous++;
                    foreach (var x in kv.Value) blocked.Add(x);
                    foreach (var x in cs) blocked.Add(x);
                }
            }

            return ambiguous;
        }
    }
}
