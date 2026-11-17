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
