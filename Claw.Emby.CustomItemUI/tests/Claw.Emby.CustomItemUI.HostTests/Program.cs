using System;
using System.Reflection;
using Claw.Emby.CustomItemUI;
using Claw.Emby.CustomItemUI.Api;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;

class Program
{
    static int P, F;
    static void Ok(bool c, string m)
    {
        Console.WriteLine((c ? "PASS " : "FAIL ") + m);
        if (c) P++; else F++;
    }

    static int Main()
    {
        DiFallback();
        ClientConfigChecks();
        Console.WriteLine(P + " passed, " + F + " failed");
        return F == 0 ? 0 : 1;
    }

    static void DiFallback()
    {
        Ok(typeof(InjectEntryPoint).GetConstructors().Length == 1, "InjectEntryPoint has exactly one public constructor (SimpleInjector requirement)");
        Ok(typeof(TrailerService).GetConstructors().Length == 1, "TrailerService has exactly one public constructor (SimpleInjector requirement)");

        CustomItemUiServices.ResetForTests();
        var svc = new TrailerService();
        var empty = (TrailerMapResult)svc.Get(new GetTrailerMap { Ids = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa" });
        Ok(empty.Items.Count == 0, "TrailerMap returns no swaps when ILibraryManager is missing (the 1.3.0 bug, no crash)");

        var stats = (TrailerStats)svc.Get(new GetTrailerStats());
        Ok(stats.Trailers == 0 && stats.Swapped == 0, "TrailerStats returns zeros instead of throwing when ILibraryManager is missing");

        var library = Stub<ILibraryManager>();
        var logs = Stub<ILogManager>();
        var auth = Stub<IAuthorizationContext>();
        var dto = Stub<IDtoService>();
        var ep = new InjectEntryPoint(logs, library, auth, dto);
        try
        {
            Ok(object.ReferenceEquals(CustomItemUiServices.Library, library), "IServerEntryPoint constructor stores ILibraryManager as the fallback");
            Ok(object.ReferenceEquals(CustomItemUiServices.Auth, auth), "IServerEntryPoint constructor stores IAuthorizationContext as the fallback");
            Ok(object.ReferenceEquals(CustomItemUiServices.Dto, dto), "IServerEntryPoint constructor stores IDtoService as the fallback");
        }
        finally
        {
            ep.Dispose();
            CustomItemUiServices.ResetForTests();
        }
    }

    static void ClientConfigChecks()
    {
        Ok(typeof(ClientConfigService).GetConstructors().Length == 1, "ClientConfigService has exactly one public constructor (SimpleInjector requirement)");
        Ok(typeof(GetClientConfig).GetCustomAttributes(typeof(AuthenticatedAttribute), true).Length == 1, "ClientConfig route is [Authenticated]");
        var asAttr = (AuthenticatedAttribute)typeof(GetClientConfig).GetCustomAttributes(typeof(AuthenticatedAttribute), true)[0];
        Ok(string.IsNullOrEmpty(asAttr.Roles), "ClientConfig route has no admin role requirement (non-admin users can read it)");

        var names = new System.Collections.Generic.List<string>();
        foreach (var p in typeof(ClientConfig).GetProperties()) names.Add(p.Name);
        Ok(!names.Exists(n => n.StartsWith("AllowedUser")), "ClientConfig does not expose the allow-list of users");
        Ok(!names.Exists(n => n.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("secret", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0), "ClientConfig has no key/token/secret/password fields");

        var cfg = new PluginConfiguration { ApplyMode = "allowlist", AllowedUserNames = "Alice, bob", AllowedUserIds = "ABC123" };
        Ok(ClientConfigBuilder.Build(cfg, "alice", "x", false).AllowedForCurrentUser, "allowlist: name match is case-insensitive");
        Ok(ClientConfigBuilder.Build(cfg, "zed", "abc123", false).AllowedForCurrentUser, "allowlist: id match is case-insensitive");
        Ok(!ClientConfigBuilder.Build(cfg, "carol", "zzz", true).AllowedForCurrentUser, "allowlist: a listed-nowhere admin is not covered");
        cfg.ApplyMode = "admins";
        Ok(ClientConfigBuilder.Build(cfg, "carol", "zzz", true).AllowedForCurrentUser && !ClientConfigBuilder.Build(cfg, "dave", "yyy", false).AllowedForCurrentUser, "admins mode: admin yes, non-admin no");
        cfg.ApplyMode = "all";
        Ok(ClientConfigBuilder.Build(cfg, null, null, false).AllowedForCurrentUser, "all mode: everyone, even an unresolved user");
        cfg.ApplyMode = "admins";
        Ok(!ClientConfigBuilder.Build(cfg, null, null, false).AllowedForCurrentUser, "admins mode: unresolved user is not covered");
        var built = ClientConfigBuilder.Build(new PluginConfiguration { ReplaceOwnedTrailers = true, EnableDashboardLayout = true }, "a", "b", false);
        Ok(built.ReplaceOwnedTrailers && built.EnableDashboardLayout && built.Enabled, "settings pass through");
        Ok(ClientConfigBuilder.Build(null, "a", "b", false) != null, "null configuration gives defaults, no crash");

        CustomItemUiServices.ResetForTests();
        var obj = new ClientConfigService().Get(new GetClientConfig()) as ClientConfig;
        Ok(obj != null, "service answers with defaults when auth/plugin are not resolved (no crash)");
    }

    static T Stub<T>() where T : class
    {
        return Dispatch.Create<T>();
    }
}

class Dispatch : System.Reflection.DispatchProxy
{
    public static T Create<T>() where T : class
    {
        return (T)Create<T, Dispatch>();
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method == null) return null;
        var t = method.ReturnType;
        if (t == typeof(void)) return null;
        if (t.IsValueType) return Activator.CreateInstance(t);
        return null;
    }
}
