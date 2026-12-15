using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>
    /// 1.5.4: a short one-way hash of the numeric stream id at the end of an M3U stream URL (".../12345", ".../12345.ts").
    /// It follows a channel through renames and is stored instead of the URL, so no URL, host or credential reaches disk.
    /// </summary>
    public static class StreamIds
    {
        private static readonly Regex Tail = new Regex(@"/(\d{1,18})(?:\.[A-Za-z0-9]{1,5})?/?$", RegexOptions.Compiled);

        /// <summary>Null when the URL has no trailing numeric id.</summary>
        public static string FromUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            var path = url.Trim();
            var cut = path.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) path = path.Substring(0, cut);
            var m = Tail.Match(path);
            return m.Success ? Hash(m.Groups[1].Value) : null;
        }

        public static string Hash(string id)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes("claw-iptv-stream:" + id));
                var sb = new StringBuilder(16);
                for (var i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
