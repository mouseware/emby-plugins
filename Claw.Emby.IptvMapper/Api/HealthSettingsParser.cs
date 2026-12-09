
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Claw.Emby.IptvMapper.Health;

namespace Claw.Emby.IptvMapper.Api
{
    /// <summary>Health settings posted by the page. SmtpPassword null = not sent (keep stored password).</summary>
    public class HealthSettingsPost
    {
        public bool? DiffEnabled { get; set; }
        public string DiffTime { get; set; }
        public bool? ScanEnabled { get; set; }
        public string ScanTime { get; set; }
        public bool? OnlyWhenIdle { get; set; }
        public bool? AppendOfflineMarker { get; set; }
        public string OfflineMarker { get; set; }
        public bool? FfprobeFallback { get; set; }
        public bool? EmailEnabled { get; set; }
        public bool? SendWhenNoChanges { get; set; }
        public string SmtpHost { get; set; }
        public int? SmtpPort { get; set; }
        public bool? StartTls { get; set; }
        public string SmtpUsername { get; set; }
        public string SmtpPassword { get; set; }
        public string EmailFrom { get; set; }
        public string EmailTo { get; set; }
        public List<TunerPost> Tuners { get; set; }

        public class TunerPost
        {
            public string TunerHostId { get; set; }
            public bool? Enabled { get; set; }
            public int? Slots { get; set; }
            public int? GapSeconds { get; set; }
            public int? TimeoutSeconds { get; set; }
            public int? FailureThreshold { get; set; }
        }
    }

    /// <summary>
    /// Tolerant parser for the Health settings body: accepts PascalCase or camelCase names, numbers or booleans sent as
    /// strings, and tells apart a missing field from a sent one (nullable fields), so absent values keep the stored ones.
    /// </summary>
    public static class HealthSettingsParser
    {
        public static HealthSettingsPost Parse(string json)
        {
            var post = new HealthSettingsPost();
            if (string.IsNullOrWhiteSpace(json)) return post;
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    // Double-encoded JSON string.
                    using (var inner = JsonDocument.Parse(root.GetString()))
                    {
                        Fill(inner.RootElement, post);
                    }

                    return post;
                }

                Fill(root, post);
                return post;
            }
        }

        private static void Fill(JsonElement root, HealthSettingsPost post)
        {
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("Settings body is not a JSON object.");
            post.DiffEnabled = Bool(root, "DiffEnabled");
            post.DiffTime = Str(root, "DiffTime");
            post.ScanEnabled = Bool(root, "ScanEnabled");
            post.ScanTime = Str(root, "ScanTime");
            post.OnlyWhenIdle = Bool(root, "OnlyWhenIdle");
            post.AppendOfflineMarker = Bool(root, "AppendOfflineMarker");
            post.OfflineMarker = Str(root, "OfflineMarker");
            post.FfprobeFallback = Bool(root, "FfprobeFallback");
            post.EmailEnabled = Bool(root, "EmailEnabled");
            post.SendWhenNoChanges = Bool(root, "SendWhenNoChanges");
            post.SmtpHost = Str(root, "SmtpHost");
            post.SmtpPort = Int(root, "SmtpPort");
            post.StartTls = Bool(root, "StartTls");
            post.SmtpUsername = Str(root, "SmtpUsername");
            post.SmtpPassword = Str(root, "SmtpPassword");
            post.EmailFrom = Str(root, "EmailFrom");
            post.EmailTo = Str(root, "EmailTo");

            JsonElement tuners;
            if (TryGet(root, "Tuners", out tuners) && tuners.ValueKind == JsonValueKind.Array)
            {
                post.Tuners = new List<HealthSettingsPost.TunerPost>();
                foreach (var t in tuners.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.Object) continue;
                    post.Tuners.Add(new HealthSettingsPost.TunerPost
                    {
                        TunerHostId = Str(t, "TunerHostId"),
                        Enabled = Bool(t, "Enabled"),
                        Slots = Int(t, "Slots"),
                        GapSeconds = Int(t, "GapSeconds"),
                        TimeoutSeconds = Int(t, "TimeoutSeconds"),
                        FailureThreshold = Int(t, "FailureThreshold")
                    });
                }
            }
        }

        /// <summary>
        /// 1.5.3: builds the posted settings from the request DTO that Emby bound from the JSON body (used when the raw
        /// stream was already consumed by the host). Null = not sent = keep the stored value.
        /// </summary>
        public static HealthSettingsPost FromBound(SaveIptvHealthSettings r)
        {
            var post = new HealthSettingsPost();
            if (r == null) return post;
            post.DiffEnabled = r.DiffEnabled;
            post.DiffTime = r.DiffTime;
            post.ScanEnabled = r.ScanEnabled;
            post.ScanTime = r.ScanTime;
            post.OnlyWhenIdle = r.OnlyWhenIdle;
            post.AppendOfflineMarker = r.AppendOfflineMarker;
            post.OfflineMarker = r.OfflineMarker;
            post.FfprobeFallback = r.FfprobeFallback;
            post.EmailEnabled = r.EmailEnabled;
            post.SendWhenNoChanges = r.SendWhenNoChanges;
            post.SmtpHost = r.SmtpHost;
            post.SmtpPort = r.SmtpPort;
            post.StartTls = r.StartTls;
            post.SmtpUsername = r.SmtpUsername;
            post.SmtpPassword = r.SmtpPassword;
            post.EmailFrom = r.EmailFrom;
            post.EmailTo = r.EmailTo;
            if (r.Tuners != null)
            {
                post.Tuners = new List<HealthSettingsPost.TunerPost>();
                foreach (var t in r.Tuners)
                {
                    if (t == null) continue;
                    post.Tuners.Add(new HealthSettingsPost.TunerPost
                    {
                        TunerHostId = t.TunerHostId,
                        Enabled = t.Enabled,
                        Slots = t.Slots,
                        GapSeconds = t.GapSeconds,
                        TimeoutSeconds = t.TimeoutSeconds,
                        FailureThreshold = t.FailureThreshold
                    });
                }
            }

            return post;
        }

        /// <summary>Short description of which fields were sent (field names only, so no email addresses or passwords in the log).</summary>
        public static string Describe(HealthSettingsPost p)
        {
            if (p == null) return "(none)";
            var f = new List<string>();
            if (p.DiffEnabled.HasValue) f.Add("DiffEnabled");
            if (p.DiffTime != null) f.Add("DiffTime");
            if (p.ScanEnabled.HasValue) f.Add("ScanEnabled");
            if (p.ScanTime != null) f.Add("ScanTime");
            if (p.OnlyWhenIdle.HasValue) f.Add("OnlyWhenIdle");
            if (p.AppendOfflineMarker.HasValue) f.Add("AppendOfflineMarker");
            if (p.OfflineMarker != null) f.Add("OfflineMarker");
            if (p.FfprobeFallback.HasValue) f.Add("FfprobeFallback");
            if (p.EmailEnabled.HasValue) f.Add("EmailEnabled");
            if (p.SendWhenNoChanges.HasValue) f.Add("SendWhenNoChanges");
            if (p.SmtpHost != null) f.Add("SmtpHost");
            if (p.SmtpPort.HasValue) f.Add("SmtpPort");
            if (p.StartTls.HasValue) f.Add("StartTls");
            if (p.SmtpUsername != null) f.Add("SmtpUsername");
            if (p.SmtpPassword != null) f.Add("SmtpPassword");
            if (p.EmailFrom != null) f.Add("EmailFrom");
            if (p.EmailTo != null) f.Add("EmailTo");
            if (p.Tuners != null) f.Add("Tuners(" + p.Tuners.Count + ")");
            return f.Count == 0 ? "(no fields)" : string.Join(",", f);
        }
        private static bool TryGet(JsonElement obj, string name, out JsonElement value)
        {
            foreach (var p in obj.EnumerateObject())
            {
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }

            value = default(JsonElement);
            return false;
        }

        private static string Str(JsonElement obj, string name)
        {
            JsonElement v;
            if (!TryGet(obj, name, out v)) return null;
            switch (v.ValueKind)
            {
                case JsonValueKind.String: return v.GetString();
                case JsonValueKind.Number: return v.GetRawText();
                case JsonValueKind.Null: return null;
                default: return v.GetRawText();
            }
        }

        private static bool? Bool(JsonElement obj, string name)
        {
            JsonElement v;
            if (!TryGet(obj, name, out v)) return null;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            if (v.ValueKind == JsonValueKind.String)
            {
                bool b;
                if (bool.TryParse(v.GetString(), out b)) return b;
            }

            if (v.ValueKind == JsonValueKind.Number)
            {
                int n;
                if (v.TryGetInt32(out n)) return n != 0;
            }

            return null;
        }

        private static int? Int(JsonElement obj, string name)
        {
            JsonElement v;
            if (!TryGet(obj, name, out v)) return null;
            if (v.ValueKind == JsonValueKind.Number)
            {
                int n;
                if (v.TryGetInt32(out n)) return n;
                double d;
                if (v.TryGetDouble(out d)) return (int)Math.Round(d);
            }

            if (v.ValueKind == JsonValueKind.String)
            {
                int n;
                if (int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            }

            return null;
        }
    }
}
