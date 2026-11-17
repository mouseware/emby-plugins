using System;
using Claw.Emby.Shared;

namespace Claw.Emby.SeerrRequests.Core
{
    /// <summary>Pure string patching of Emby's dashboard-ui/index.html (unit-tested).</summary>
    public static class IndexHtmlPatcher
    {
        public static string AddScriptTag(string html, string scriptFileName)
        {
            return AddScriptTag(html, scriptFileName, null);
        }

        public static string AddScriptTag(string html, string scriptFileName, string version)
        {
            return ScriptTagPatcher.Apply(html, scriptFileName, version);
        }
    }
}
