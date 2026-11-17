using System;
using System.Text.RegularExpressions;

namespace Claw.Emby.Shared
{
    /// <summary>Emby web clients often send the numeric InternalId (e.g. "12754950"), not a GUID.</summary>
    public static class LibraryIds
    {
        public static bool TryGuid(string id, out Guid guid)
        {
            guid = Guid.Empty;
            if (string.IsNullOrWhiteSpace(id)) return false;
            return Guid.TryParse(id.Trim(), out guid) && guid != Guid.Empty;
        }

        public static bool TryInternalId(string id, out long internalId)
        {
            internalId = 0;
            if (string.IsNullOrWhiteSpace(id)) return false;
            var s = id.Trim();
            if (s.IndexOf('-') >= 0) return false;
            return long.TryParse(s, out internalId) && internalId > 0;
        }
    }

    /// <summary>Inserts or updates a dashboard-ui script tag, always with ?v=version so browsers pick up a new inject.</summary>
    public static class ScriptTagPatcher
    {
        public static string Apply(string html, string scriptFileName, string version)
        {
            if (html == null || string.IsNullOrWhiteSpace(scriptFileName)) return html;
            var src = scriptFileName;
            if (!string.IsNullOrWhiteSpace(version)) src = scriptFileName + "?v=" + version.Trim();
            var tag = "<script src=\"" + src + "\" defer></script>";

            var rx = new Regex(
                "<script\\s+src=[\"']" + Regex.Escape(scriptFileName) + "(?:\\?[^\"']*)?[\"'][^>]*>\\s*</script>",
                RegexOptions.IgnoreCase);
            if (rx.IsMatch(html)) return rx.Replace(html, tag, 1);

            var replaced = Regex.Replace(html,
                "(<script\\s+src=[\"']apploader\\.js[\"'][^>]*>\\s*</script>)",
                tag + "\n    $1",
                RegexOptions.IgnoreCase);
            if (replaced != html) return replaced;

            return Regex.IsMatch(html, "</body>", RegexOptions.IgnoreCase)
                ? Regex.Replace(html, "</body>", "    " + tag + "\n</body>", RegexOptions.IgnoreCase)
                : html + "\n" + tag + "\n";
        }
    }
}
