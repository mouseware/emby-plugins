using System;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;

namespace Claw.Emby.CustomItemUI.Api
{
    /// <summary>
    /// Read-only settings for the web client script, for ANY signed-in user.
    /// Emby's own Plugins/{id}/Configuration route needs the ManageServer feature, so every non-admin who opened a page got a
    /// 403 there (and Guard counted each one as an attack strike). This route carries only what the script needs to draw the UI.
    /// Deliberately left out: the allow-list of user names and ids (the server answers "does this apply to you?" instead).
    /// </summary>
    [Route("/ClawCustomItemUI/Config", "GET", Summary = "Custom Item UI: the display settings the web client script needs (any signed-in user, read-only)")]
    [Authenticated]
    public class GetClientConfig : IReturn<ClientConfig> { }

    public class ClientConfig
    {
        public bool Enabled { get; set; }
        public bool EnableMoveLinksUp { get; set; }
        public string LinksInsertAfter { get; set; }
        public int LinksOrder { get; set; }
        public bool HideLinksHeading { get; set; }
        public bool AlignLinksLeft { get; set; }
        public bool RemoveLinkCommas { get; set; }
        public string LinksGap { get; set; }
        public bool EnableVlcPathLinks { get; set; }
        public string VlcUrlTemplate { get; set; }
        public bool ShowVlcIcon { get; set; }
        public bool EnableRaisedLinkButtons { get; set; }
        public string ButtonBorderRadius { get; set; }
        public string ButtonTextColor { get; set; }
        public string ButtonCustomCss { get; set; }
        /// <summary>all | admins | allowlist (the list itself is not sent).</summary>
        public string ApplyMode { get; set; }
        /// <summary>Whether the display tweaks apply to the user making this request (computed here, so the allow-list stays private).</summary>
        public bool AllowedForCurrentUser { get; set; }
        public bool ReplaceOwnedTrailers { get; set; }
        public bool EnableDashboardLayout { get; set; }
        public DashboardSectionLayout[] DashboardSections { get; set; }
        public int DashboardStackBelowPx { get; set; }
        public bool DashboardFillRows { get; set; }
        public int DashboardAlertsLimit { get; set; }
        public int DashboardActivityLimit { get; set; }
        public int DashboardNowPlayingPerRow { get; set; }
        public bool DashboardActivityTable { get; set; }
        public bool DashboardAlertsTable { get; set; }
    }

    public static class ClientConfigBuilder
    {
        public static ClientConfig Build(PluginConfiguration c, string userName, string userId, bool isAdmin)
        {
            c = c ?? new PluginConfiguration();
            return new ClientConfig
            {
                Enabled = c.Enabled,
                EnableMoveLinksUp = c.EnableMoveLinksUp,
                LinksInsertAfter = c.LinksInsertAfter,
                LinksOrder = c.LinksOrder,
                HideLinksHeading = c.HideLinksHeading,
                AlignLinksLeft = c.AlignLinksLeft,
                RemoveLinkCommas = c.RemoveLinkCommas,
                LinksGap = c.LinksGap,
                EnableVlcPathLinks = c.EnableVlcPathLinks,
                VlcUrlTemplate = c.VlcUrlTemplate,
                ShowVlcIcon = c.ShowVlcIcon,
                EnableRaisedLinkButtons = c.EnableRaisedLinkButtons,
                ButtonBorderRadius = c.ButtonBorderRadius,
                ButtonTextColor = c.ButtonTextColor,
                ButtonCustomCss = c.ButtonCustomCss,
                ApplyMode = c.ApplyMode,
                AllowedForCurrentUser = AppliesTo(c, userName, userId, isAdmin),
                ReplaceOwnedTrailers = c.ReplaceOwnedTrailers,
                EnableDashboardLayout = c.EnableDashboardLayout,
                DashboardSections = c.DashboardSections == null ? null : c.DashboardSections.Select(s => new DashboardSectionLayout
                    { Id = s.Id, Row = s.Row, Order = s.Order, Span = s.Span, Visible = s.Visible }).ToArray(),
                DashboardStackBelowPx = c.DashboardStackBelowPx,
                DashboardFillRows = c.DashboardFillRows,
                DashboardAlertsLimit = c.DashboardAlertsLimit,
                DashboardActivityLimit = c.DashboardActivityLimit,
                DashboardNowPlayingPerRow = c.DashboardNowPlayingPerRow,
                DashboardActivityTable = c.DashboardActivityTable,
                DashboardAlertsTable = c.DashboardAlertsTable
            };
        }

        /// <summary>Same rule the script used client-side: all | admins | allow-list of names / ids (comma separated, case-insensitive).</summary>
        public static bool AppliesTo(PluginConfiguration c, string userName, string userId, bool isAdmin)
        {
            var mode = (c.ApplyMode ?? "all").Trim().ToLowerInvariant();
            if (mode == "all" || mode.Length == 0) return true;
            if (string.IsNullOrEmpty(userName) && string.IsNullOrEmpty(userId)) return false;
            if (mode == "admins") return isAdmin;
            var names = Split(c.AllowedUserNames);
            var ids = Split(c.AllowedUserIds);
            return names.Contains((userName ?? "").ToLowerInvariant()) || ids.Contains((userId ?? "").ToLowerInvariant());
        }

        private static string[] Split(string s)
        {
            return (s ?? "").Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToArray();
        }
    }

    public class ClientConfigService : IService
    {
        public IAuthorizationContext Auth { get; set; }
        public IRequest Request { get; set; }

        public object Get(GetClientConfig r)
        {
            string name = null, id = null; var admin = false;
            try
            {
                var auth = CustomItemUiServices.Resolve(Auth, CustomItemUiServices.Auth);
                var user = auth != null && Request != null ? auth.GetAuthorizationInfo(Request)?.User : null;
                if (user != null)
                {
                    name = user.Name;
                    id = user.Id.ToString("N");
                    admin = user.Policy != null && user.Policy.IsAdministrator;
                }
            }
            catch { /* unresolved user: only the "all" mode applies */ }
            return ClientConfigBuilder.Build(Plugin.Instance?.Configuration, name, id, admin);
        }
    }
}
