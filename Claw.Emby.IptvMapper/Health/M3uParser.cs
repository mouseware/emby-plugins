using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>One channel parsed from an M3U playlist. StreamUrl is kept in memory only and never written to disk or logs.</summary>
    public class M3uChannel
    {
        public string TvgId { get; set; }
        public string Name { get; set; }
        public string Number { get; set; }
        public string Group { get; set; }
        public string StreamUrl { get; set; }
    }

    public static class M3uParser
    {
        public static List<M3uChannel> Parse(string text)
        {
            var list = new List<M3uChannel>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }

            M3uChannel pending = null;
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.Trim().TrimStart('\uFEFF');
                if (line.Length == 0)
                {
                    continue;
                }

                if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    pending = ParseExtInf(line);
                    continue;
                }

                if (line[0] == '#')
                {
                    // #EXTGRP, #EXTVLCOPT, #KODIPROP... attach group if present
                    if (pending != null && line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(pending.Group))
                    {
                        pending.Group = line.Substring(8).Trim();
                    }
                    continue;
                }

                if (pending == null)
                {
                    continue; // stray URL before any EXTINF
                }

                pending.StreamUrl = line;
                list.Add(pending);
                pending = null;
            }

            return list;
        }

        internal static M3uChannel ParseExtInf(string line)
        {
            var c = new M3uChannel();
            var colon = line.IndexOf(':');
            var body = colon >= 0 ? line.Substring(colon + 1) : line;

            // Find the comma that separates attributes from the display name (commas inside quotes don't count).
            var inQuotes = false;
            var comma = -1;
            for (var i = 0; i < body.Length; i++)
            {
                var ch = body[i];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (ch == ',' && !inQuotes)
                {
                    comma = i;
                    break;
                }
            }

            var attrs = comma >= 0 ? body.Substring(0, comma) : body;
            var name = comma >= 0 ? body.Substring(comma + 1).Trim() : string.Empty;
            c.Name = name;
            c.TvgId = Attr(attrs, "tvg-id");
            c.Number = Attr(attrs, "tvg-chno") ?? Attr(attrs, "channel-number");
            c.Group = Attr(attrs, "group-title");
            if (string.IsNullOrWhiteSpace(c.Name))
            {
                c.Name = Attr(attrs, "tvg-name") ?? string.Empty;
            }

            return c;
        }

        internal static string Attr(string attrs, string key)
        {
            if (string.IsNullOrEmpty(attrs))
            {
                return null;
            }

            var idx = 0;
            while (true)
            {
                idx = attrs.IndexOf(key, idx, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    return null;
                }

                var before = idx == 0 ? ' ' : attrs[idx - 1];
                var after = idx + key.Length < attrs.Length ? attrs[idx + key.Length] : ' ';
                if (char.IsWhiteSpace(before) && (after == '=' ))
                {
                    var p = idx + key.Length + 1;
                    while (p < attrs.Length && attrs[p] == ' ') p++;
                    if (p < attrs.Length && attrs[p] == '"')
                    {
                        var end = attrs.IndexOf('"', p + 1);
                        if (end < 0) return null;
                        var v = attrs.Substring(p + 1, end - p - 1).Trim();
                        return v.Length == 0 ? null : v;
                    }

                    var e = p;
                    while (e < attrs.Length && !char.IsWhiteSpace(attrs[e])) e++;
                    var v2 = attrs.Substring(p, e - p).Trim();
                    return v2.Length == 0 ? null : v2;
                }

                idx += key.Length;
            }
        }
    }

    /// <summary>Stable channel keys shared with the mapper: tunerHostId|tvg:&lt;id&gt; or tunerHostId|name:&lt;normalized&gt;.</summary>
    public static class ChannelKeys
    {
        public static string Build(string tunerHostId, string tvgId, string name)
        {
            if (!string.IsNullOrWhiteSpace(tvgId))
            {
                return tunerHostId + "|tvg:" + tvgId.Trim().ToLowerInvariant();
            }

            return tunerHostId + "|name:" + Normalize(name);
        }

        public static string Normalize(string name)
        {
            var sb = new StringBuilder();
            foreach (var ch in (name ?? string.Empty).Normalize(NormalizationForm.FormKC))
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
            }

            return sb.ToString();
        }

        /// <summary>Assigns keys to a list, suffixing duplicates with #2, #3... (same rule as the mapper page).</summary>
        public static List<string> UniqueKeys(string tunerHostId, IList<M3uChannel> channels)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var keys = new List<string>(channels.Count);
            foreach (var c in channels)
            {
                var k = Build(tunerHostId, c.TvgId, c.Name);
                if (counts.TryGetValue(k, out var n))
                {
                    n++;
                    counts[k] = n;
                    keys.Add(k + "#" + n.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    counts[k] = 1;
                    keys.Add(k);
                }
            }

            return keys;
        }
    }
}
