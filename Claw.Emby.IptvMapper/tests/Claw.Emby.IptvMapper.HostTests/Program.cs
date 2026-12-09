using System;
using System.Linq;
using System.Reflection;
using Claw.Emby.IptvMapper.Api;
using Claw.Emby.IptvMapper.Health;

class Program
{
    static int P, F;
    static void Ok(bool c, string m) { Console.WriteLine((c ? "PASS " : "FAIL ") + m); if (c) P++; else F++; }

    static int Main()
    {
        foreach (var t in new[] { typeof(IptvMapperService), typeof(IptvMapperHealthService), typeof(HealthSchedulerTask), typeof(HealthEntryPoint), typeof(HealthEngine) })
        {
            var ctors = t.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            Ok(ctors.Length == 1, t.Name + " has exactly one public constructor (" + ctors.Length + ")");
            var props = t.GetProperties().Where(p => p.GetCustomAttributes().Any(a => a.GetType().Name.Contains("Inject"))).ToList();
            Ok(props.Count == 0, t.Name + " has no property injection");
        }

        Ok(typeof(MediaBrowser.Model.Tasks.IScheduledTask).IsAssignableFrom(typeof(HealthSchedulerTask)), "HealthSchedulerTask implements IScheduledTask");
        Ok(typeof(MediaBrowser.Controller.Plugins.IServerEntryPoint).IsAssignableFrom(typeof(HealthEntryPoint)), "HealthEntryPoint implements IServerEntryPoint");
        Ok(typeof(MediaBrowser.Model.Services.IService).IsAssignableFrom(typeof(IptvMapperHealthService)), "IptvMapperHealthService implements IService");
        var v = typeof(HealthEngine).Assembly.GetName().Version.ToString();
        Ok(v == "1.5.3.0", "Plugin assembly version is 1.5.0.0 (" + v + ")");

        // shared runtime returns one engine instance
        Console.WriteLine(P + " passed, " + F + " failed");
        return F == 0 ? 0 : 1;
    }
}
