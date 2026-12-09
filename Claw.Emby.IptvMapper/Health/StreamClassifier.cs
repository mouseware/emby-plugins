using System;
using System.Collections.Generic;
using System.Text;

namespace Claw.Emby.IptvMapper.Health
{
    public enum ProbeVerdict
    {
        Online,
        Offline,
        Unclear
    }

    public class BodyClassification
    {
        public ProbeVerdict Verdict { get; set; }
        public string Kind { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>Classifies the first bytes of a stream/playlist response. Content-Type is deliberately ignored
    /// (providers label MPEG-TS as video/mp4).</summary>
    public static class StreamClassifier
    {
        public const int TsPacket = 188;

        public static BodyClassification Classify(byte[] buf, int n, int httpStatus)
        {
            if (httpStatus >= 400)
            {
                return new BodyClassification { Verdict = ProbeVerdict.Offline, Kind = "http-error", Detail = "HTTP " + httpStatus };
            }

            if (httpStatus >= 300)
            {
                return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = "redirect-not-followed", Detail = "HTTP " + httpStatus };
            }

            if (n <= 0)
            {
                return new BodyClassification { Verdict = ProbeVerdict.Offline, Kind = "empty", Detail = "empty response" };
            }

            if (buf[0] == 0x47)
            {
                var r = TsSync(buf, n);
                if (r.checks == 0)
                {
                    return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = "ts-short", Detail = "starts with 0x47 but shorter than 2 packets" };
                }

                if (r.ok == r.checks)
                {
                    return new BodyClassification { Verdict = ProbeVerdict.Online, Kind = "ts", Detail = "MPEG-TS sync " + r.ok + "/" + r.checks };
                }

                return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = "binary", Detail = "0x47 sync " + r.ok + "/" + r.checks };
            }

            var text = TextHead(buf, n);
            var t = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            if (t.StartsWith("#EXTM3U", StringComparison.Ordinal))
            {
                var master = text.IndexOf("#EXT-X-STREAM-INF", StringComparison.Ordinal) >= 0;
                return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = master ? "hls-master" : "hls-media", Detail = "HLS playlist" };
            }

            if (t.IndexOf("<MPD", StringComparison.OrdinalIgnoreCase) >= 0 && t.TrimStart().StartsWith("<", StringComparison.Ordinal))
            {
                return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = "dash", Detail = "DASH manifest" };
            }

            var lower = t.ToLowerInvariant();
            if (lower.StartsWith("<!doctype html", StringComparison.Ordinal) || lower.StartsWith("<html", StringComparison.Ordinal) || lower.Contains("<html"))
            {
                return new BodyClassification { Verdict = ProbeVerdict.Offline, Kind = "html", Detail = "HTML page" + Title(t) };
            }

            // fMP4 / MP4 segment
            if (n >= 8)
            {
                var box = Encoding.ASCII.GetString(buf, 4, 4);
                if (box == "ftyp" || box == "styp" || box == "moof" || box == "sidx")
                {
                    return new BodyClassification { Verdict = ProbeVerdict.Online, Kind = "fmp4", Detail = "MP4 segment (" + box + ")" };
                }
            }

            return new BodyClassification { Verdict = ProbeVerdict.Unclear, Kind = "unknown", Detail = "unrecognized content" };
        }

        public static (int ok, int checks) TsSync(byte[] buf, int n)
        {
            // Find first sync byte within the first packet.
            var start = -1;
            for (var i = 0; i < Math.Min(n, TsPacket); i++)
            {
                if (buf[i] == 0x47 && (i + TsPacket >= n || buf[i + TsPacket] == 0x47))
                {
                    start = i;
                    break;
                }
            }

            if (start < 0) return (0, 1);
            var ok = 0;
            var checks = 0;
            for (var off = start; off < n; off += TsPacket)
            {
                checks++;
                if (buf[off] == 0x47) ok++;
            }

            if (checks < 2) return (0, 0);
            return (ok, checks);
        }

        public static string TextHead(byte[] buf, int n)
        {
            try
            {
                return Encoding.UTF8.GetString(buf, 0, Math.Min(n, 65536));
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>Parses an HLS playlist: returns variant/segment URIs (unresolved) and whether it is a master playlist.</summary>
        public static List<string> PlaylistUris(string text, out bool isMaster)
        {
            isMaster = false;
            var uris = new List<string>();
            if (string.IsNullOrEmpty(text)) return uris;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)) isMaster = true;
                if (l[0] == '#') continue;
                uris.Add(l);
            }

            return uris;
        }

        private static string Title(string t)
        {
            var i = t.IndexOf("<title", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return string.Empty;
            var j = t.IndexOf('>', i);
            var k = t.IndexOf("</title", StringComparison.OrdinalIgnoreCase);
            if (j < 0 || k < 0 || k < j) return string.Empty;
            var s = t.Substring(j + 1, k - j - 1).Trim();
            if (s.Length > 60) s = s.Substring(0, 60);
            return s.Length == 0 ? string.Empty : " (" + s + ")";
        }
    }
}
