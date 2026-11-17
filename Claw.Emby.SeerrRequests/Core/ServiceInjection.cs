using System;

namespace Claw.Emby.SeerrRequests.Core
{
    /// <summary>
    /// Emby 4.10 constructs plugin IService types (and can inject a constructor) but does not
    /// auto-wire public properties on those types. IServerEntryPoint constructors are injected,
    /// so the service must use constructor-supplied instances first, then an entry-point fallback.
    /// </summary>
    public static class ServiceInjection
    {
        public static T Resolve<T>(T fromService, T fromEntryPoint) where T : class
        {
            return fromService ?? fromEntryPoint;
        }
    }
}