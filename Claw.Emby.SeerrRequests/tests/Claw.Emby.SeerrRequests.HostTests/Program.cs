using System;
using System.Reflection;
using Claw.Emby.SeerrRequests;
using Claw.Emby.SeerrRequests.Api;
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
        Ok(typeof(SeerrRequestsService).GetConstructors().Length == 1, "SeerrRequestsService has exactly one public constructor (SimpleInjector requirement)");

        SeerrServices.ResetForTests();
        if (InjectEntryPoint.Instance != null) InjectEntryPoint.Instance.Dispose();

        // This is how Emby 4.10 constructs a plugin IService when it does not auto-wire properties.
        var svc = new SeerrRequestsService();
        var dto = (PeopleDto)svc.Get(new GetSeerrPeople());
        Ok(dto.EmbyUsers.Count == 0 && (dto.Error ?? "").IndexOf("UserManager was not available", StringComparison.Ordinal) >= 0,
            "parameterless IService with no fallback reports UserManager was not available (the 1.0.3 bug)");

        var users = Stub<IUserManager>();
        var library = Stub<ILibraryManager>();
        var logs = Stub<ILogManager>();
        var auth = Stub<IAuthorizationContext>();
        using (var ep = new InjectEntryPoint(users, library, logs, auth))
        {
            Ok(object.ReferenceEquals(SeerrServices.Users, users), "IServerEntryPoint constructor stores IUserManager as the fallback");
            Ok(object.ReferenceEquals(SeerrServices.Auth, auth), "IServerEntryPoint constructor stores IAuthorizationContext as the fallback");
            dto = (PeopleDto)svc.Get(new GetSeerrPeople());
            Ok((dto.Error ?? "").IndexOf("UserManager was not available", StringComparison.Ordinal) < 0,
                "People uses the entry-point IUserManager when the IService property was never set");
        }

        SeerrServices.ResetForTests();
        var ctorUsers = Stub<IUserManager>();
        var ctorSvc = new SeerrRequestsService(ctorUsers, Stub<ILibraryManager>(), Stub<ILogManager>());
        dto = (PeopleDto)ctorSvc.Get(new GetSeerrPeople());
        Ok((dto.Error ?? "").IndexOf("UserManager was not available", StringComparison.Ordinal) < 0,
            "People uses IUserManager from the IService constructor");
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
        if (t == typeof(string)) return null;
        return null;
    }
}