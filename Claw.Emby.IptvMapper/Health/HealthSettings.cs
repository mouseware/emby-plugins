using System;
using System.Linq;

namespace Claw.Emby.IptvMapper.Health
{
    public class HealthSettings
    {
        /// <summary>Daily M3U lineup diff (adds/removes) + email.</summary>
        public bool DiffEnabled { get; set; } = true;
        /// <summary>Local server time HH:mm for the daily diff.</summary>
        public string DiffTime { get; set; } = "03:00";

        /// <summary>Daily channel health scan.</summary>
        public bool ScanEnabled { get; set; } = true;
        /// <summary>Local server time HH:mm for the health scan.</summary>
        public string ScanTime { get; set; } = "04:00";

        /// <summary>Only start/continue network work when no Emby session is playing.</summary>
        public bool OnlyWhenIdle { get; set; } = true;

        /// <summary>Append OfflineMarker to the channel display name while offline (default ON, user decision). A config saved without this element also gets ON.</summary>
        public bool AppendOfflineMarker { get; set; } = true;
        public string OfflineMarker { get; set; } = " [Offline]";

        public bool FfprobeFallback { get; set; } = true;

        public EmailSettings Email { get; set; } = new EmailSettings();

        public TunerHealthSettings[] Tuners { get; set; } = Array.Empty<TunerHealthSettings>();
    }

    public class EmailSettings
    {
        public bool Enabled { get; set; } = true;
        public bool SendWhenNoChanges { get; set; } = false;
        public string SmtpHost { get; set; } = "smtp-relay.gmail.com";
        public int SmtpPort { get; set; } = 587;
        public bool StartTls { get; set; } = true;
        public string Username { get; set; } = "";
        /// <summary>Never logged and never returned to the web page.</summary>
        public string Password { get; set; } = "";
        public string From { get; set; } = "";
        public string To { get; set; } = "";
    }

    public class TunerHealthSettings
    {
        public string TunerHostId { get; set; }
        public bool Enabled { get; set; } = true;
        public int Slots { get; set; } = 1;
        public int GapSeconds { get; set; } = 5;
        public int TimeoutSeconds { get; set; } = 10;
        public int FailureThreshold { get; set; } = 2;
        /// <summary>1.5.4: name shown for this provider everywhere in the plugin (emails, Health tab, channel list). Blank = use the Emby tuner name.</summary>
        public string DisplayName { get; set; } = "";
    }

    /// <summary>Provider (tuner) display names: the user's name if set, else the Emby tuner name.</summary>
    public static class ProviderNames
    {
        public const int MaxLength = 40;

        /// <summary>Trims, drops control characters, collapses blanks and caps the length. Null becomes "".</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new System.Text.StringBuilder();
            var lastSpace = false;
            foreach (var ch in s)
            {
                if (char.IsControl(ch) || char.IsWhiteSpace(ch))
                {
                    if (!lastSpace && sb.Length > 0) sb.Append(' ');
                    lastSpace = true;
                    continue;
                }

                sb.Append(ch);
                lastSpace = false;
            }

            var t = sb.ToString().Trim();
            return t.Length > MaxLength ? t.Substring(0, MaxLength).TrimEnd() : t;
        }

        public static string Resolve(HealthSettings s, string tunerHostId, string embyName)
        {
            var t = (s?.Tuners ?? Array.Empty<TunerHealthSettings>()).FirstOrDefault(x => x != null && string.Equals(x.TunerHostId, tunerHostId, StringComparison.OrdinalIgnoreCase));
            var dn = Clean(t?.DisplayName);
            if (dn.Length > 0) return dn;
            return string.IsNullOrWhiteSpace(embyName) ? "M3U" : embyName;
        }
    }

    public static class HealthDefaults
    {
        /// <summary>User decision: 207-channel provider (limit 3, one used elsewhere) -> 2 slots; 71-channel provider (limit 2) -> 1; HR list -> 1.</summary>
        public static int DefaultSlots(string tunerHostId)
        {
            if (tunerHostId != null && tunerHostId.StartsWith("80962349", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        public static HealthSettings Normalize(HealthSettings s)
        {
            s = s ?? new HealthSettings();
            s.Email = s.Email ?? new EmailSettings();
            s.Tuners = s.Tuners ?? Array.Empty<TunerHealthSettings>();
            if (!IsTime(s.DiffTime)) s.DiffTime = "03:00";
            if (!IsTime(s.ScanTime)) s.ScanTime = "04:00";
            if (string.IsNullOrEmpty(s.OfflineMarker)) s.OfflineMarker = " [Offline]";
            foreach (var t in s.Tuners)
            {
                if (t == null) continue;
                t.Slots = Math.Max(1, Math.Min(4, t.Slots));
                t.GapSeconds = Math.Max(0, Math.Min(600, t.GapSeconds));
                t.TimeoutSeconds = Math.Max(2, Math.Min(60, t.TimeoutSeconds));
                t.FailureThreshold = Math.Max(1, Math.Min(10, t.FailureThreshold));
                t.DisplayName = ProviderNames.Clean(t.DisplayName);
            }

            if (s.Email.SmtpPort <= 0 || s.Email.SmtpPort > 65535) s.Email.SmtpPort = 587;
            return s;
        }

        public static TunerHealthSettings ForTuner(HealthSettings s, string tunerHostId)
        {
            var t = (s?.Tuners ?? Array.Empty<TunerHealthSettings>()).FirstOrDefault(x => x != null && string.Equals(x.TunerHostId, tunerHostId, StringComparison.OrdinalIgnoreCase));
            if (t != null) return t;
            return new TunerHealthSettings { TunerHostId = tunerHostId, Slots = DefaultSlots(tunerHostId) };
        }

        public static bool IsTime(string hhmm)
        {
            if (string.IsNullOrWhiteSpace(hhmm)) return false;
            var parts = hhmm.Split(':');
            if (parts.Length != 2) return false;
            return int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) && h >= 0 && h < 24 && m >= 0 && m < 60;
        }

        public static TimeSpan ParseTime(string hhmm)
        {
            var parts = (hhmm ?? "00:00").Split(':');
            return new TimeSpan(int.Parse(parts[0]), int.Parse(parts[1]), 0);
        }
    }
}
