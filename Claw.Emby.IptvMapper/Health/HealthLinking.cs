using System;
using System.Collections.Generic;
using System.Linq;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>
    /// 1.5.4: keeps a channel's Health record (failure count, Offline status, tag/name-marker ownership) when the channel is
    /// renamed. A name-keyed channel gets a new key when its name changes, so the record is moved to the new key, linked by
    /// the stream-id hash (or by the lineup diff's pairing).
    /// </summary>
    public static class HealthLinking
    {
        /// <summary>
        /// Record for a scan target: the one with the same key; else a record of the same tuner with the same stream id whose key
        /// is no longer in the lineup (the channel was renamed). Null = a fresh record is needed.
        /// </summary>
        public static ChannelHealthRecord FindRecordForTarget(IList<ChannelHealthRecord> records, string tunerHostId, string key, string streamId, ISet<string> currentKeys)
        {
            var byKey = records.FirstOrDefault(r => r.Key == key);
            if (byKey != null) return byKey;
            if (string.IsNullOrEmpty(streamId)) return null;
            var cand = records.Where(r => string.Equals(r.TunerHostId, tunerHostId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.StreamId, streamId, StringComparison.Ordinal)
                && (currentKeys == null || !currentKeys.Contains(r.Key))).ToList();
            return cand.Count == 1 ? cand[0] : null;
        }

        /// <summary>Moves the records of renamed channels to their new keys. Returns how many records were moved.</summary>
        public static int Migrate(HealthState state, string tunerHostId, IEnumerable<Relink> relinks)
        {
            var moved = 0;
            if (state?.Channels == null || relinks == null) return 0;
            lock (state)
            {
                foreach (var rl in relinks)
                {
                    if (rl == null || string.IsNullOrEmpty(rl.OldKey) || string.IsNullOrEmpty(rl.NewKey) || rl.OldKey == rl.NewKey) continue;
                    var old = state.Channels.FirstOrDefault(r => r.Key == rl.OldKey);
                    if (old == null) continue;
                    var fresh = state.Channels.FirstOrDefault(r => r.Key == rl.NewKey && !ReferenceEquals(r, old));
                    if (fresh != null) state.Channels.Remove(fresh); // a record created under the new key before the link was known has no history
                    old.Key = rl.NewKey;
                    if (!string.IsNullOrEmpty(rl.NewName))
                    {
                        old.ChannelName = rl.NewName;
                        if (old.BaseName != null && !old.MarkerApplied) old.BaseName = rl.NewName;
                    }

                    if (!string.IsNullOrEmpty(rl.StreamId)) old.StreamId = rl.StreamId;
                    if (string.IsNullOrEmpty(old.TunerHostId)) old.TunerHostId = tunerHostId;
                    moved++;
                }
            }

            return moved;
        }

        /// <summary>Stores the stream-id hash on the existing records of a tuner (records written before 1.5.4 have none).</summary>
        public static int BackfillStreamIds(HealthState state, string tunerHostId, IEnumerable<SnapshotChannel> current)
        {
            var n = 0;
            if (state?.Channels == null || current == null) return 0;
            var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in current)
            {
                if (c?.Key != null && !string.IsNullOrEmpty(c.StreamId) && !byKey.ContainsKey(c.Key)) byKey[c.Key] = c.StreamId;
            }

            lock (state)
            {
                foreach (var r in state.Channels)
                {
                    string sid;
                    if (r.StreamId == null && string.Equals(r.TunerHostId, tunerHostId, StringComparison.OrdinalIgnoreCase) && byKey.TryGetValue(r.Key, out sid))
                    {
                        r.StreamId = sid;
                        n++;
                    }
                }
            }

            return n;
        }
    }
}
