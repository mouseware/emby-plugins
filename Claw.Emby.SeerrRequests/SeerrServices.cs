using System;
using Claw.Emby.SeerrRequests.Core;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;

namespace Claw.Emby.SeerrRequests
{
    /// <summary>
    /// Holds IUserManager / ILibraryManager / ILogManager captured from the
    /// IServerEntryPoint constructor, for IService instances whose public properties were not set.
    /// </summary>
    public static class SeerrServices
    {
        public static IUserManager Users { get; set; }
        public static ILibraryManager Library { get; set; }
        public static ILogManager Logs { get; set; }
        public static IAuthorizationContext Auth { get; set; }

        public static IUserManager ResolveUsers(IUserManager fromService)
        {
            return ServiceInjection.Resolve(fromService, Users);
        }

        public static ILibraryManager ResolveLibrary(ILibraryManager fromService)
        {
            return ServiceInjection.Resolve(fromService, Library);
        }

        public static ILogManager ResolveLogs(ILogManager fromService)
        {
            return ServiceInjection.Resolve(fromService, Logs);
        }

        public static IAuthorizationContext ResolveAuth(IAuthorizationContext fromService)
        {
            return ServiceInjection.Resolve(fromService, Auth);
        }

        public static void ResetForTests()
        {
            Users = null;
            Library = null;
            Logs = null;
            Auth = null;
        }
    }
}