using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Claw.Emby.Guard.Core
{
    /// <summary>
    /// Emby writes two lines when a signed-in user calls an admin-only route:
    ///   "2026-12-12 17:31:44.496 Error PluginService-0HNQ...:0000015B: User alice does not have access to ManageServer feature."
    ///   "2026-12-12 17:31:44.496 Info  PluginService-0HNQ...:0000015B: http/2 Response 403 to 1.2.3.4. Time: 0ms. GET https://host/emby/Plugins/..."
    /// Both carry the same per-request id. The first line only exists when Emby already authenticated the caller as a real
    /// user, so a 403 that follows it is a permission refusal, not an attack signal. An anonymous caller gets a 401
    /// ("Access token is invalid or expired") and never produces this line.
    ///
    /// Safe correlation rules (all must hold): the message is the exact server wording at Error level, anchored to the start
    /// of the line; the Response line has the SAME request id; it is a 403 on a non-sign-in path; it follows the denial by
    /// at most 5 seconds; each denial is used once; and the engine additionally requires the named user to exist in Emby.
    /// </summary>
    public class PermissionDenialTracker
    {
        public class Denial
        {
            public DateTime LocalTime { get; set; }
            public string Token { get; set; }
            public string User { get; set; }
            public string Feature { get; set; }
        }

        public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
        private const int MaxPending = 256;

        private static readonly Regex Rx = new Regex(
            @"^(?<ts>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d(?:\.\d+)?) Error (?<tok>[A-Za-z0-9_.]+-[^\s:]+:[^\s:]+): User (?<user>[^\r\n]+?) does not have access to (?<feature>[A-Za-z0-9_]+) feature\.\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly object _lock = new object();
        private readonly Dictionary<string, Denial> _pending = new Dictionary<string, Denial>(StringComparer.Ordinal);

        public static Denial Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.IndexOf(" does not have access to ", StringComparison.Ordinal) < 0) return null;
            var m = Rx.Match(IpUtil.StripInvisible(raw));
            if (!m.Success) return null;
            DateTime.TryParseExact(m.Groups["ts"].Value, new[] { "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var ts);
            var user = m.Groups["user"].Value.Trim();
            if (user.Length == 0 || ts == default) return null;
            return new Denial { LocalTime = ts, Token = m.Groups["tok"].Value, User = user, Feature = m.Groups["feature"].Value };
        }

        /// <summary>Remembers the line when it is a permission-denial line. True = it was one (do not parse it further).</summary>
        public bool Observe(string raw)
        {
            var d = Parse(raw);
            if (d == null) return false;
            lock (_lock)
            {
                var old = _pending.Where(kv => (d.LocalTime - kv.Value.LocalTime) > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList();
                foreach (var k in old) _pending.Remove(k);
                if (_pending.Count >= MaxPending) _pending.Clear();
                _pending[d.Token] = d;
            }
            return true;
        }

        /// <summary>The denial that belongs to this 401/403 response (same request id, within the window), or null. Consumes it.</summary>
        public Denial Match(LogLineParser.Line line)
        {
            if (line == null || line.Status != 403 || line.IsSigninEndpoint || string.IsNullOrEmpty(line.Token)) return null;
            lock (_lock)
            {
                if (!_pending.TryGetValue(line.Token, out var d)) return null;
                _pending.Remove(line.Token);
                var gap = line.LocalTime - d.LocalTime;
                if (gap < TimeSpan.FromSeconds(-1) || gap > Window) return null;
                return d;
            }
        }
    }
}
