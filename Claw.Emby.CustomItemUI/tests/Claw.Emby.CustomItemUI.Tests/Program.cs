using System;
using System.Collections.Generic;
using Claw.Emby.Shared;

class Program
{
    static int P, F;
    static void Ok(bool c, string m)
    {
        Console.WriteLine((c ? "PASS " : "FAIL ") + m);
        if (c) P++; else F++;
    }

    static OwnedTitle M(string id, string name, int year, string imdb, string tmdb, string type = "Movie") =>
        new OwnedTitle { Id = id, Name = name, Year = year, Imdb = imdb, Tmdb = tmdb, Type = type };

    static TrailerInfo T(string id, string name, int? year, string imdb, string tmdb, bool extra = false) =>
        new TrailerInfo { Id = id, Name = name, Year = year, Imdb = imdb, Tmdb = tmdb, IsLibraryExtra = extra };

    static int Main()
    {
        Ok(TrailerIndex.NormTitle("The Silence of the Lambs (1991)") == "silence of the lambs", "norm: strip year and leading The");
        Ok(TrailerIndex.NormTitle("Carlito's Way") == "carlito s way", "norm: punctuation");
        Ok(TrailerIndex.NormId("  tt123  ") == "tt123" && TrailerIndex.NormId("") == null, "norm id");

        var ix = TrailerIndex.Build(new[]
        {
            M("m1", "The Silence of the Lambs", 1991, "tt0102926", "274"),
            M("m2", "Bambi", 1942, "tt0034492", "3170"),
            M("m3", "Clash of IDs", 1999, "tt0000001", "1"),
            M("s1", "Succession", 2018, "tt7660850", "100", "Series"),
            M("m4", "Only Year", 2001, null, null)
        });

        var a = ix.Match(T("t1", "Some Trailer", 1991, "tt0102926", "999"));
        Ok(a != null && a.Owned.Id == "m1" && a.How == "imdb", "IMDb wins even if TMDb differs");

        var b = ix.Match(T("t2", "Other", 1942, null, "3170"));
        Ok(b != null && b.Owned.Id == "m2" && b.How == "tmdb", "TMDb when IMDb missing");

        var c = ix.Match(T("t3", "The Silence of the Lambs", 1991, null, null));
        Ok(c != null && c.Owned.Id == "m1" && c.How == "title-year", "title+year fallback");

        var d = ix.Match(T("t4", "Silence of the Lambs", 1991, null, null));
        Ok(d != null && d.How == "title-year", "title without leading The still matches");

        var e = ix.Match(T("t5", "Unowned Flick", 2024, "tt9999999", "999999"));
        Ok(e == null, "unowned title stays unmatched");

        var f = ix.Match(T("t6", "Bambi", 1942, "tt0034492", "3170", extra: true));
        Ok(f == null, "library extra is not swapped");

        var g = ix.Match(T("t7", "Succession", 2018, "tt7660850", null));
        Ok(g != null && g.Owned.Type == "Series" && g.How == "imdb", "series matched by IMDb");

        var h = ix.Match(T("t8", "Only Year", 2001, null, null));
        Ok(h != null && h.Owned.Id == "m4" && h.How == "title-year", "title+year with no providers");

        var i = ix.Match(T("t9", "Clash of IDs", 1999, null, "100"));
        Ok(i != null && i.Owned.Id == "s1" && i.How == "tmdb", "TMDb movie miss falls through to series");

        var trailers = new List<TrailerInfo>
        {
            T("t1", "The Silence of the Lambs", 1991, "tt0102926", "274"),
            T("t2", "Bambi", 1942, null, "3170"),
            T("t3", "Only Year", 2001, null, null),
            T("tX", "Nope", 1990, "tt0000", null),
            T("tE", "Bambi", 1942, "tt0034492", "3170", extra: true)
        };
        int n = ix.CountMatches(trailers, out var considered, out var extras, out var imdb, out var tmdb, out var title);
        Ok(n == 3 && considered == 4 && extras == 1 && imdb == 1 && tmdb == 1 && title == 1, $"counts n={n} c={considered} e={extras} imdb={imdb} tmdb={tmdb} title={title}");

        // Mission: Impossible - The Final Reckoning (owned movie folder uses no colon; trailer title may use colon or en-dash)
        var miOwned = M("m-mi", "Mission Impossible The Final Reckoning", 2025, "tt9603212", "575265");
        var miIx = TrailerIndex.Build(new[] { miOwned, M("m1", "The Silence of the Lambs", 1991, "tt0102926", "274") });
        var colon = miIx.Match(T("t-mi", "Mission: Impossible - The Final Reckoning", 2025, null, null));
        Ok(colon != null && colon.Owned.Id == "m-mi" && colon.How == "title-year", "MI Final Reckoning: colon/dash trailer title matches owned movie");
        var dash = miIx.Match(T("t-mi2", "Mission Impossible - The Final Reckoning", 2025, null, null));
        Ok(dash != null && dash.Owned.Id == "m-mi", "MI Final Reckoning: hyphenated trailer title matches");
        var en = miIx.Match(T("t-mi3", "Mission: Impossible \u2013 The Final Reckoning", 2025, null, null));
        Ok(en != null && en.Owned.Id == "m-mi", "MI Final Reckoning: en-dash trailer title matches");
        var noYear = miIx.Match(T("t-mi4", "Mission: Impossible - The Final Reckoning", null, null, null));
        Ok(noYear != null && noYear.Owned.Id == "m-mi", "MI Final Reckoning: trailer with no year still matches the unique title");
        var byImdb = miIx.Match(T("t-mi5", "Something Else", 2025, "tt9603212", null));
        Ok(byImdb != null && byImdb.Owned.Id == "m-mi" && byImdb.How == "imdb", "MI Final Reckoning: IMDb id matches first");
        var byTmdb = miIx.Match(T("t-mi6", "Something Else", 2025, null, "575265"));
        Ok(byTmdb != null && byTmdb.How == "tmdb", "MI Final Reckoning: TMDb id matches when IMDb is missing");

        var batch = new List<TrailerInfo>
        {
            T("t-mi", "Mission: Impossible - The Final Reckoning", 2025, null, null),
            T("t1", "The Silence of the Lambs", 1991, "tt0102926", "274"),
            T("tX", "Nope", 1990, "tt0000", null)
        };
        int n2 = miIx.CountMatches(batch, out var c2, out var e2, out var i2, out var tm2, out var ty2);
        Ok(n2 == 2 && c2 == 3 && e2 == 0 && i2 == 1 && tm2 == 0 && ty2 == 1, $"MI batch counts n={n2} c={c2} title={ty2}");

        var shelter26 = M("m-s26", "Shelter", 2026, "tt32357218", "1290821");
        var shelterOnly = TrailerIndex.Build(new[] { shelter26 });
        Ok(shelterOnly.Match(T("t-s", "Shelter", 2026, null, null))?.Owned.Id == "m-s26", "Shelter 2026 trailer matches owned Shelter (2026) by title+year");
        Ok(shelterOnly.Match(T("t-s2", "Shelter", 2026, "tt32357218", null))?.How == "imdb", "Shelter 2026 matches by IMDb when the trailer has the id");
        Ok(shelterOnly.Match(T("t-s3", "Shelter", null, null, null))?.Owned.Id == "m-s26", "Shelter trailer with no year matches the only owned Shelter");
        var twoShelters = TrailerIndex.Build(new[] { shelter26, M("m-s14", "Shelter", 2014, "tt1414382", "241239") });
        Ok(twoShelters.Match(T("t-s", "Shelter", 2026, null, null))?.Owned.Id == "m-s26", "two films named Shelter: year 2026 picks the 2026 movie");
        Ok(twoShelters.Match(T("t-s14", "Shelter", 2014, null, null))?.Owned.Id == "m-s14", "two films named Shelter: year 2014 picks the 2014 movie");
        Ok(twoShelters.Match(T("t-sX", "Shelter", null, null, null)) == null, "two films named Shelter: no year and no provider id stays unmatched");

        Console.WriteLine(P + " passed, " + F + " failed");
        return F == 0 ? 0 : 1;
    }
}
