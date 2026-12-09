
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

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
