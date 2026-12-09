using System;
using System.Collections.Generic;
using System.Linq;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>Pure rules for the visible "Offline" tag, shared by the health scan and the re-apply after refreshes.</summary>
    public static class HealthTagRules
    {
        public const string OfflineTag = "Offline";

        public static bool IsOfflineTag(string tag)
        {
            return string.Equals((tag ?? string.Empty).Trim(), OfflineTag, StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasOffline(IEnumerable<string> tags)
        {
            return tags != null && tags.Any(IsOfflineTag);
        }

        /// <summary>Group tags = all tags except the health tag.</summary>
        public static List<string> WithoutOffline(IEnumerable<string> tags)
        {
            return (tags ?? Enumerable.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t) && !IsOfflineTag(t)).ToList();
        }

        /// <summary>Returns the tag list with Offline added (at the end) or removed, keeping every other tag in order.</summary>
        public static List<string> WithOffline(IEnumerable<string> current, bool offline)
        {
            var list = WithoutOffline(current);
            if (offline)
            {
                list.Add(OfflineTag);
            }

            return list;
        }

        /// <summary>Merges a mapper group write with the health tag: the new group tags plus Offline if the item had it.</summary>
        public static List<string> MergeGroupWrite(IEnumerable<string> newGroupTags, IEnumerable<string> currentItemTags)
        {
            var list = WithoutOffline(newGroupTags);
            if (HasOffline(currentItemTags))
            {
                list.Add(OfflineTag);
            }

            return list;
        }

        public static bool SameTags(IEnumerable<string> a, IEnumerable<string> b)
        {
            var la = (a ?? Enumerable.Empty<string>()).ToList();
            var lb = (b ?? Enumerable.Empty<string>()).ToList();
            if (la.Count != lb.Count) return false;
            for (var i = 0; i < la.Count; i++)
            {
                if (!string.Equals(la[i], lb[i], StringComparison.Ordinal)) return false;
            }

            return true;
        }
    }

    /// <summary>Consecutive-failure accounting. Offline after N consecutive failures; cleared after 1 success.</summary>
    public static class FailureRules
    {
        public class Outcome
        {
            public int ConsecutiveFails { get; set; }
            public bool Offline { get; set; }
            public bool Changed { get; set; }
        }

        public static Outcome Apply(int previousFails, bool wasOffline, ProbeVerdict verdict, int threshold)
        {
            if (threshold < 1) threshold = 1;
            var o = new Outcome { ConsecutiveFails = previousFails, Offline = wasOffline };
            if (verdict == ProbeVerdict.Online)
            {
                o.ConsecutiveFails = 0;
                o.Offline = false;
            }
            else if (verdict == ProbeVerdict.Offline)
            {
                o.ConsecutiveFails = previousFails + 1;
                if (o.ConsecutiveFails >= threshold)
                {
                    o.Offline = true;
                }
            }

            // Unclear results should already have been resolved by ffprobe; if still unclear, leave state unchanged.
            o.Changed = o.Offline != wasOffline;
            return o;
        }
    }

    /// <summary>Optional display-name marker, e.g. "ESPN [Offline]".</summary>
    public static class NameMarker
    {
        public static string Apply(string currentName, string marker, bool offline)
        {
            var baseName = Strip(currentName, marker);
            return offline && !string.IsNullOrEmpty(marker) ? baseName + marker : baseName;
        }

        public static string Strip(string name, string marker)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(marker)) return name ?? string.Empty;
            while (name.EndsWith(marker, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - marker.Length);
            }

            return name;
        }
    }
}
