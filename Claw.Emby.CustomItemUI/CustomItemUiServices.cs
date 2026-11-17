using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;

namespace Claw.Emby.CustomItemUI
{
    /// <summary>
    /// Emby 4.10 SimpleInjector does not auto-wire public properties on IService types.
    /// The IServerEntryPoint constructor is injected, so TrailerService uses these as fallbacks.
    /// </summary>
    public static class CustomItemUiServices
    {
        public static ILibraryManager Library { get; set; }
        public static IAuthorizationContext Auth { get; set; }
        public static IDtoService Dto { get; set; }
        public static ILogManager Logs { get; set; }

        public static T Resolve<T>(T fromService, T fromEntryPoint) where T : class
        {
            return fromService ?? fromEntryPoint;
        }

        public static void ResetForTests()
        {
            Library = null;
            Auth = null;
            Dto = null;
            Logs = null;
        }
    }
}
