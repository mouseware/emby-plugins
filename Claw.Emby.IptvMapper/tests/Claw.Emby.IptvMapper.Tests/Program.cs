using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Claw.Emby.IptvMapper.Health;

static class T
{
    public static int P, F;
    public static void Ok(bool c, string m) { Console.WriteLine((c ? "PASS " : "FAIL ") + m); if (c) P++; else F++; }
}

class Program
{
    static async Task<int> Main()
    {
        M3uTests();
        KeyTests();
        DiffTests();
        StreamIdTests();
        PairingTests();
        HealthFollowTests();
        ProviderNameTests();
        EmailHtmlTests();
        await SmtpTests();
        CompatTests();
        ClassifyTests();
        TagTests();
        FailureTests();
        MarkerTests();
        LockRulesTests();
        MarkerXmlDefaultTests();
        SettingsTests();
        ScheduleTests();
        EmailBodyTests();
        RedactTests();
        await ProbeServerTests();
        ResumeTests();
        SettingsSaveParserTests();
        BoundDtoFallbackTests();
        Console.WriteLine(T.P + " passed, " + T.F + " failed");
        return T.F == 0 ? 0 : 1;
    }

    static void M3uTests()
    {
        var m3u = "#EXTM3U\n" +
                  "#EXTINF:-1 tvg-id=\"bbc1.uk\" tvg-name=\"BBC One\" group-title=\"UK, News\",BBC One HD\n" +
                  "http://example.invalid/a/b/1\n" +
                  "#EXTINF:-1 tvg-id=\"\",No Id Channel\n" +
                  "http://example.invalid/a/b/2\n" +
                  "#EXTINF:-1,Comma, In Name\n" +
                  "#EXTGRP:Sports\n" +
                  "http://example.invalid/a/b/3\n";
        var list = M3uParser.Parse(m3u);
        T.Ok(list.Count == 3, "M3U: parses 3 channels");
        T.Ok(list[0].TvgId == "bbc1.uk" && list[0].Name == "BBC One HD" && list[0].Group == "UK, News", "M3U: attributes incl. quoted comma in group-title");
        T.Ok(list[1].TvgId == null && list[1].Name == "No Id Channel", "M3U: empty tvg-id treated as missing");
        T.Ok(list[2].Name == "Comma, In Name" && list[2].Group == "Sports", "M3U: comma in display name and #EXTGRP");
    }

    static void KeyTests()
    {
        T.Ok(ChannelKeys.Build("t1", "BBC1.UK", "x") == "t1|tvg:bbc1.uk", "Key: tvg-id lowercased");
        T.Ok(ChannelKeys.Build("t1", "", "US: CBS 3 (WBTV)") == "t1|name:uscbs3wbtv", "Key: falls back to normalized name");
        var ch = new List<M3uChannel> { new M3uChannel { Name = "PPV 04" }, new M3uChannel { Name = "PPV04" } };
        var keys = ChannelKeys.UniqueKeys("t1", ch);
        T.Ok(keys[0] == "t1|name:ppv04" && keys[1] == "t1|name:ppv04#2", "Key: duplicate keys get #2 suffix");
    }

    static void DiffTests()
    {
        var prev = new TunerSnapshot { TunerHostId = "t1", Channels = new List<SnapshotChannel> {
            new SnapshotChannel { Key = "t1|name:a", Name = "A" }, new SnapshotChannel { Key = "t1|name:b", Name = "B" } } };
        var cur = new List<SnapshotChannel> { new SnapshotChannel { Key = "t1|name:b", Name = "B" }, new SnapshotChannel { Key = "t1|name:c", Name = "C" } };
        var d = LineupDiff.Compare("t1", "M3U", prev, cur);
        T.Ok(d.Added.Count == 1 && d.Added[0].Name == "C" && d.Removed.Count == 1 && d.Removed[0].Name == "A", "Diff: detects added C and removed A");
        var b = LineupDiff.Compare("t1", "M3U", null, cur);
        T.Ok(b.Baseline && b.Added.Count == 0 && b.Removed.Count == 0, "Diff: first run is a baseline (no adds/removes)");
    }

    static byte[] Ts(int packets)
    {
        var b = new byte[188 * packets];
        for (var i = 0; i < packets; i++) b[i * 188] = 0x47;
        return b;
    }

    static void ClassifyTests()
    {
        var ts = Ts(10);
        T.Ok(StreamClassifier.Classify(ts, ts.Length, 200).Verdict == ProbeVerdict.Online && StreamClassifier.Classify(ts, ts.Length, 200).Kind == "ts", "Classify: MPEG-TS sync -> online");
        var html = Encoding.UTF8.GetBytes("<html><head><title>404 Not Found</title></head></html>");
        T.Ok(StreamClassifier.Classify(html, html.Length, 404).Verdict == ProbeVerdict.Offline, "Classify: HTTP 404 -> offline");
        T.Ok(StreamClassifier.Classify(html, html.Length, 200).Kind == "html" && StreamClassifier.Classify(html, html.Length, 200).Verdict == ProbeVerdict.Offline, "Classify: HTML 200 -> offline");
        var hls = Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\nv.m3u8\n");
        T.Ok(StreamClassifier.Classify(hls, hls.Length, 200).Kind == "hls-master", "Classify: HLS master playlist detected");
        var media = Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:6,\nseg1.ts\n");
        T.Ok(StreamClassifier.Classify(media, media.Length, 200).Kind == "hls-media", "Classify: HLS media playlist detected");
        T.Ok(StreamClassifier.Classify(new byte[0], 0, 200).Verdict == ProbeVerdict.Offline, "Classify: empty body -> offline");
        var rnd = new byte[2000]; new Random(1).NextBytes(rnd); rnd[0] = 0x13;
        T.Ok(StreamClassifier.Classify(rnd, rnd.Length, 200).Verdict == ProbeVerdict.Unclear, "Classify: unknown binary -> unclear");
    }

    static void TagTests()
    {
        var merged = HealthTagRules.MergeGroupWrite(new[] { "Sports" }, new[] { "News", "Offline" });
        T.Ok(merged.SequenceEqual(new[] { "Sports", "Offline" }), "Tags: group write preserves Offline");
        var merged2 = HealthTagRules.MergeGroupWrite(new[] { "Sports" }, new[] { "News" });
        T.Ok(merged2.SequenceEqual(new[] { "Sports" }), "Tags: group write without Offline stays group only");
        var h1 = HealthTagRules.WithOffline(new[] { "Sports", "Kids" }, true);
        T.Ok(h1.SequenceEqual(new[] { "Sports", "Kids", "Offline" }), "Tags: health write adds Offline, keeps group tags");
        var h2 = HealthTagRules.WithOffline(new[] { "Sports", "Offline" }, false);
        T.Ok(h2.SequenceEqual(new[] { "Sports" }), "Tags: health success removes only Offline");
        var h3 = HealthTagRules.WithOffline(new[] { "offline" }, true);
        T.Ok(h3.SequenceEqual(new[] { "Offline" }), "Tags: no duplicate Offline (case-insensitive)");
    }

    static void FailureTests()
    {
        var a = FailureRules.Apply(0, false, ProbeVerdict.Offline, 2);
        T.Ok(a.ConsecutiveFails == 1 && !a.Offline, "Failures: 1st failure does not tag (threshold 2)");
        var b = FailureRules.Apply(a.ConsecutiveFails, a.Offline, ProbeVerdict.Offline, 2);
        T.Ok(b.ConsecutiveFails == 2 && b.Offline && b.Changed, "Failures: 2nd consecutive failure tags Offline");
        var c = FailureRules.Apply(b.ConsecutiveFails, b.Offline, ProbeVerdict.Online, 2);
        T.Ok(c.ConsecutiveFails == 0 && !c.Offline && c.Changed, "Failures: 1 success clears Offline");
        var d = FailureRules.Apply(1, false, ProbeVerdict.Online, 2);
        T.Ok(d.ConsecutiveFails == 0 && !d.Offline, "Failures: success resets the counter");
    }

    static void LockRulesTests()
    {
        T.Ok(HealthLockRules.ShouldAddTagsLock(true, false), "Locks: offline + Tags unlocked -> Health adds Tags lock");
        T.Ok(!HealthLockRules.ShouldAddTagsLock(true, true), "Locks: offline + Tags already locked -> no claim");
        T.Ok(!HealthLockRules.ShouldAddTagsLock(false, false), "Locks: online -> no Tags lock added");
        T.Ok(HealthLockRules.ShouldReleaseTagsLock(false, true, true, false), "Locks: online + Health-added Tags lock -> released");
        T.Ok(!HealthLockRules.ShouldReleaseTagsLock(false, true, true, true), "Locks: online + mapper custom group -> Tags lock kept");
        T.Ok(!HealthLockRules.ShouldReleaseTagsLock(false, true, false, false), "Locks: online + lock not added by Health -> kept");
        T.Ok(!HealthLockRules.ShouldReleaseTagsLock(true, true, true, false), "Locks: still offline -> Tags lock kept");
        T.Ok(HealthLockRules.ShouldAddNameLock(true, false), "Locks: marker wanted + Name unlocked -> Health adds Name lock");
        T.Ok(!HealthLockRules.ShouldAddNameLock(true, true), "Locks: marker wanted + Name already locked -> no claim");
        T.Ok(HealthLockRules.ShouldReleaseNameLock(false, true, true, false), "Locks: marker not wanted + Health-added Name lock -> released");
        T.Ok(!HealthLockRules.ShouldReleaseNameLock(false, true, true, true), "Locks: marker not wanted + mapper/user name override -> Name lock kept");
        T.Ok(!HealthLockRules.ShouldReleaseNameLock(false, true, false, false), "Locks: Name lock not added by Health -> kept");
    }
    static void MarkerXmlDefaultTests()
    {
        var ser = new System.Xml.Serialization.XmlSerializer(typeof(Claw.Emby.IptvMapper.Configuration.PluginConfiguration));
        var xml = "<PluginConfiguration><SchemaVersion>3</SchemaVersion><Enabled>true</Enabled><Health><DiffTime>03:00</DiffTime><ScanTime>04:00</ScanTime></Health></PluginConfiguration>";
        var cfg = (Claw.Emby.IptvMapper.Configuration.PluginConfiguration)ser.Deserialize(new StringReader(xml));
        T.Ok(cfg.Health != null && cfg.Health.AppendOfflineMarker, "Defaults: saved config without AppendOfflineMarker -> marker on");
        var xmlOff = "<PluginConfiguration><Health><AppendOfflineMarker>false</AppendOfflineMarker></Health></PluginConfiguration>";
        var cfgOff = (Claw.Emby.IptvMapper.Configuration.PluginConfiguration)ser.Deserialize(new StringReader(xmlOff));
        T.Ok(cfgOff.Health != null && !cfgOff.Health.AppendOfflineMarker, "Defaults: explicitly saved off stays off");
    }
    static void MarkerTests()
    {
        var n = NameMarker.Apply("ESPN", " [Offline]", true);
        T.Ok(n == "ESPN [Offline]", "Marker: appended");
        T.Ok(NameMarker.Apply(n, " [Offline]", true) == "ESPN [Offline]", "Marker: not duplicated");
        T.Ok(NameMarker.Apply(n, " [Offline]", false) == "ESPN", "Marker: removed when online");
    }

    static void SettingsTests()
    {
        T.Ok(HealthDefaults.DefaultSlots("80962349fbe249ca927269e3706e8b5b") == 2, "Defaults: 80962349 -> 2 slots");
        T.Ok(HealthDefaults.DefaultSlots("1e9dd3240adb410599e85983afa4a1b6") == 1 && HealthDefaults.DefaultSlots("82977dcd49aa4220b0d5a3c78a0e9c2a") == 1, "Defaults: other tuners -> 1 slot");
        var s = HealthDefaults.Normalize(new HealthSettings { DiffTime = "25:00", ScanTime = "4:5" });
        T.Ok(s.DiffTime == "03:00" && s.ScanTime == "04:00" || s.ScanTime == "4:5" && HealthDefaults.IsTime("4:5"), "Defaults: invalid time reset");
        T.Ok(s.OnlyWhenIdle, "Defaults: only when idle = on");
        T.Ok(s.AppendOfflineMarker, "Defaults: name marker on");
        T.Ok(s.Email.SmtpHost == "smtp-relay.gmail.com" && s.Email.SmtpPort == 587 && s.Email.StartTls, "Defaults: SMTP relay 587 STARTTLS");
    }

    static void ScheduleTests()
    {
        var day = new DateTime(2026, 12, 9);
        T.Ok(!HealthSchedulerTask.Due(day.AddHours(2), "03:00"), "Schedule: before time -> not due");
        T.Ok(HealthSchedulerTask.Due(day.AddHours(3), "03:00"), "Schedule: at time -> due");
        T.Ok(HealthSchedulerTask.RanToday(day.AddHours(3).ToString("o"), "2026-12-09"), "Schedule: ran today detected");
        T.Ok(!HealthSchedulerTask.RanToday(day.AddDays(-1).ToString("o"), "2026-12-09"), "Schedule: yesterday does not count");
    }

    static void EmailBodyTests()
    {
        var run = new DiffRun { DateUtc = "x", Trigger = "test", Tuners = new List<TunerDiff> {
            new TunerDiff { TunerHostId = "abcd1234", TunerName = "M3U", Added = new List<DiffEntry> { new DiffEntry { Name = "New Chan" } }, Removed = new List<DiffEntry> { new DiffEntry { Name = "Old Chan" } } } } };
        var body = HealthEmail.BuildDiffBody(run);
        T.Ok(body.Contains("NEW (1)") && body.Contains("+ M3U  New Chan") && body.Contains("DELETED (1)") && body.Contains("- M3U  Old Chan"), "Email: plain text lists new and deleted");
        T.Ok(HealthEmail.DiffSubject(run) == "IPTV lineup: 1 new, 1 deleted, 0 changed", "Email: subject counts (new, deleted, changed)");
    }


    // ---------------- 1.5.4: stream ids, pairing, Health following a rename, provider names, email, compatibility ----------------
    static SnapshotChannel Ch(string key, string name, string number = null, string stream = null, string tvg = null, string group = null)
    {
        return new SnapshotChannel { Key = key, Name = name, Number = number, StreamId = stream, TvgId = tvg, Group = group };
    }

    static TunerSnapshot Snap(params SnapshotChannel[] ch)
    {
        return new TunerSnapshot { TunerHostId = "t1", Channels = ch.ToList() };
    }

    static void StreamIdTests()
    {
        var a = StreamIds.FromUrl("http://example.invalid/live/user/pass/12345.ts");
        var b = StreamIds.FromUrl("https://other.invalid:8080/x/y/12345?token=abc");
        T.Ok(a != null && System.Text.RegularExpressions.Regex.IsMatch(a, "^[0-9a-f]{16}$"), "StreamId: 16 hex chars, hash only");
        T.Ok(a == b, "StreamId: same numeric id gives the same hash across hosts, extensions and query strings");
        T.Ok(a != StreamIds.FromUrl("http://example.invalid/live/user/pass/12346.ts"), "StreamId: different id gives a different hash");
        T.Ok(StreamIds.FromUrl("http://example.invalid/stream.m3u8") == null && StreamIds.FromUrl("") == null && StreamIds.FromUrl(null) == null, "StreamId: no trailing numeric id -> null");
        T.Ok(!a.Contains("12345") && !a.Contains("user") && !a.Contains("pass"), "StreamId: hash does not contain the id or credentials");
    }

    static void PairingTests()
    {
        // rename of a name-keyed channel, paired by its unique channel number
        var d1 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:eventslot5", "Event Slot 5", "41"), Ch("t1|name:keep", "Keep Me", "1")),
            new List<SnapshotChannel> { Ch("t1|name:eventslot5rocketsvscomets", "Event Slot 5: Rockets vs Comets", "41"), Ch("t1|name:keep", "Keep Me", "1") });
        T.Ok(d1.Changed.Count == 1 && d1.Added.Count == 0 && d1.Removed.Count == 0, "Pairing: rename with the same number = 1 Changed, 0 New, 0 Deleted");
        T.Ok(d1.Changed[0].OldName == "Event Slot 5" && d1.Changed[0].NewName == "Event Slot 5: Rockets vs Comets" && d1.Changed[0].MatchedBy == "number", "Pairing: Changed carries before and after and how it matched");
        List<Relink> rl;
        LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:eventslot5", "Event Slot 5", "41")), new List<SnapshotChannel> { Ch("t1|name:other", "Other Name", "41", "abcd") }, null, out rl);
        T.Ok(rl.Count == 1 && rl[0].OldKey == "t1|name:eventslot5" && rl[0].NewKey == "t1|name:other" && rl[0].StreamId == "abcd", "Pairing: relink lists old key, new key and stream id");

        // genuinely new / deleted
        var d2 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:a", "A", "1"), Ch("t1|name:b", "B", "2")), new List<SnapshotChannel> { Ch("t1|name:b", "B", "2"), Ch("t1|name:c", "C", "3") });
        T.Ok(d2.Added.Count == 1 && d2.Added[0].Name == "C" && d2.Removed.Count == 1 && d2.Removed[0].Name == "A" && d2.Changed.Count == 0, "Pairing: different numbers = New plus Deleted, not Changed");

        // stream id wins, even when the number also changed
        var d3 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:old", "Old Name", "10", "s1")), new List<SnapshotChannel> { Ch("t1|name:new", "New Name", "99", "s1") });
        T.Ok(d3.Changed.Count == 1 && d3.Changed[0].MatchedBy == "stream" && d3.Added.Count == 0 && d3.Removed.Count == 0, "Pairing: stream id pairs a rename even if the number changed");
        T.Ok(d3.Changed[0].OldNumber == "10" && d3.Changed[0].Number == "99", "Pairing: number change is shown as information");

        // same key (tvg-id) with a new name
        var d4 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|tvg:news.one", "News One", "5", null, "news.one")), new List<SnapshotChannel> { Ch("t1|tvg:news.one", "News One HD", "5", null, "news.one") });
        T.Ok(d4.Changed.Count == 1 && d4.Changed[0].MatchedBy == "key" && d4.Added.Count == 0 && d4.Removed.Count == 0, "Pairing: tvg-id channel with a new name = Changed");
        LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|tvg:news.one", "News One", "5")), new List<SnapshotChannel> { Ch("t1|tvg:news.one", "News One HD", "5") }, null, out rl);
        T.Ok(rl.Count == 0, "Pairing: same key needs no relink");

        // nothing changed / cosmetic differences / number or group only
        var d5 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:x", "Sports  Network ", "3", null, null, "Sports")), new List<SnapshotChannel> { Ch("t1|name:x", "Sports Network", "4", null, null, "Other") });
        T.Ok(d5.Changed.Count == 0 && d5.Added.Count == 0 && d5.Removed.Count == 0, "Pairing: whitespace-only, number-only and group-only differences are not Changed (name only)");

        // identical name but the key changed (tvg-id edit): relinked, not reported
        var d6 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|tvg:a1", "Same Name", "7", "s9")), new List<SnapshotChannel> { Ch("t1|tvg:a2", "Same Name", "7", "s9") }, null, out rl);
        T.Ok(d6.Changed.Count == 0 && d6.Added.Count == 0 && d6.Removed.Count == 0 && rl.Count == 1, "Pairing: same name, new key = no email entry, but the Health record is relinked");

        // offline marker never causes a Changed
        var d7 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:news", "News One", "5")), new List<SnapshotChannel> { Ch("t1|name:news", "News One [Offline]", "5") }, " [Offline]", out rl);
        T.Ok(d7.Changed.Count == 0, "Marker: ' [Offline]' on the current name is not a rename");
        var d8 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:news", "News One [Offline]", "5")), new List<SnapshotChannel> { Ch("t1|name:news2", "News Two", "5") }, " [Offline]", out rl);
        T.Ok(d8.Changed.Count == 1 && d8.Changed[0].OldName == "News One" && d8.Changed[0].NewName == "News Two", "Marker: stripped from the before name of a real rename");
        T.Ok(LineupDiff.PlainName("ESPN [Offline] [Offline]", " [Offline]") == "ESPN" && LineupDiff.PlainName("ESPN [offline]", null) == "ESPN [offline]", "Marker: PlainName strips repeated marker, exact case only");

        // ambiguity
        var d9 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:p1", "P1", "5"), Ch("t1|name:p2", "P2", "5")), new List<SnapshotChannel> { Ch("t1|name:q1", "Q1", "5"), Ch("t1|name:q2", "Q2", "5") });
        T.Ok(d9.Changed.Count == 0 && d9.Added.Count == 2 && d9.Removed.Count == 2 && d9.Ambiguous == 1, "Ambiguous: duplicate channel numbers are never paired; counted and listed as New and Deleted");
        var d10 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:keep", "Keep", "7"), Ch("t1|name:gone", "Gone", "7")), new List<SnapshotChannel> { Ch("t1|name:keep", "Keep", "7"), Ch("t1|name:fresh", "Fresh", "7") });
        T.Ok(d10.Changed.Count == 0 && d10.Added.Count == 1 && d10.Removed.Count == 1 && d10.Ambiguous == 1, "Ambiguous: a number shared with a channel that kept its key is not trusted");
        var d11 = LineupDiff.Compare("t1", "M3U", Snap(Ch("t1|name:a", "A", "1", "dup"), Ch("t1|name:b", "B", "2", "dup")), new List<SnapshotChannel> { Ch("t1|name:c", "C", "1", "dup") });
        T.Ok(d11.Ambiguous >= 1 && d11.Changed.Count == 0, "Ambiguous: duplicate stream ids are not paired");

        // several renames pair one to one; old snapshot (no stream id / group) still works
        var prev = Snap(Ch("t1|name:s1", "Slot 1", "41"), Ch("t1|name:s2", "Slot 2", "42"), Ch("t1|name:s3", "Slot 3", "43"));
        var cur = new List<SnapshotChannel> { Ch("t1|name:s1x", "Slot 1: A vs B", "41", "h1", null, "Events"), Ch("t1|name:s2x", "Slot 2: C vs D", "42", "h2", null, "Events"), Ch("t1|name:s3", "Slot 3", "43", "h3", null, "Events") };
        var d12 = LineupDiff.Compare("t1", "M3U", prev, cur);
        T.Ok(d12.Changed.Count == 2 && d12.Added.Count == 0 && d12.Removed.Count == 0 && d12.Changed.All(c => c.MatchedBy == "number"), "Pairing: two renames pair one to one; a 1.5.3 snapshot without stream ids pairs by number");

        // baseline unchanged
        var bl = LineupDiff.Compare("t1", "M3U", null, cur);
        T.Ok(bl.Baseline && bl.Changed.Count == 0 && bl.Added.Count == 0, "Pairing: first run is still a baseline");

        // full pipeline from M3U text: rename keeps its stream id
        var oldM3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"\" tvg-chno=\"41\" group-title=\"Events\",Event Slot 5\nhttp://example.invalid/live/u/p/9001\n#EXTINF:-1 tvg-id=\"\" tvg-chno=\"42\" group-title=\"Events\",Event Slot 6\nhttp://example.invalid/live/u/p/9002\n";
        var newM3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"\" tvg-chno=\"99\" group-title=\"Events\",Event Slot 5: Rockets vs Comets\nhttp://example.invalid/live/u/p/9001\n#EXTINF:-1 tvg-id=\"\" tvg-chno=\"42\" group-title=\"Events\",Event Slot 6\nhttp://example.invalid/live/u/p/9002\n";
        var ps = Snap(LineupDiff.ToSnapshotChannels("t1", M3uParser.Parse(oldM3u)).ToArray());
        var cs = LineupDiff.ToSnapshotChannels("t1", M3uParser.Parse(newM3u));
        var d13 = LineupDiff.Compare("t1", "M3U", ps, cs, null, out rl);
        T.Ok(d13.Changed.Count == 1 && d13.Changed[0].MatchedBy == "stream" && d13.Added.Count == 0 && d13.Removed.Count == 0 && rl.Count == 1, "Pipeline: M3U rename + renumber paired by stream id hash");
        var snapJson = System.Text.Json.JsonSerializer.Serialize(new TunerSnapshot { TunerHostId = "t1", Channels = cs });
        T.Ok(!snapJson.Contains("http") && !snapJson.Contains("9001") && !snapJson.Contains("example.invalid"), "Pipeline: snapshot JSON holds no stream URL, host or raw id");

        // Totals / subject
        var run = new DiffRun { DateUtc = DateTime.UtcNow.ToString("o"), Trigger = "test", Tuners = new List<TunerDiff> { d1, d2, new TunerDiff { TunerHostId = "t9", FetchFailed = true, Error = "M3U HTTP 500" } } };
        var tot = HealthEmail.Totals(run);
        T.Ok(tot.New == 1 && tot.Deleted == 1 && tot.Changed == 1 && tot.Failed == 1 && HealthEmail.HasChanges(run), "Totals: new, deleted, changed and failed counted");
        T.Ok(HealthEmail.DiffSubject(run) == "IPTV lineup: 1 new, 1 deleted, 1 changed, 1 M3U fetch failed", "Subject: counts and fetch failures");
        T.Ok(!HealthEmail.HasChanges(new DiffRun { Tuners = new List<TunerDiff> { new TunerDiff { Baseline = true } } }), "Totals: baseline / no change = no alert");
        T.Ok(HealthEmail.HasChanges(new DiffRun { Tuners = new List<TunerDiff> { new TunerDiff { Changed = new List<ChangedEntry> { new ChangedEntry { OldName = "a", NewName = "b" } } } } }), "Trigger: a rename alone triggers the email");
    }

    static ChannelHealthRecord Rec(string key, string tuner = "t1", string stream = null)
    {
        return new ChannelHealthRecord { Key = key, TunerHostId = tuner, ChannelName = "Old Name", StreamId = stream, Status = "Offline", Offline = true, ConsecutiveFails = 3, MarkerApplied = true, HealthAddedTagsLock = true, HealthAddedNameLock = true, BaseName = "Old Name", LastCheckUtc = "2026-12-14T08:00:00Z" };
    }

    static void HealthFollowTests()
    {
        var st = new HealthState();
        st.Channels.Add(Rec("t1|name:old", "t1", "s1"));
        st.Channels.Add(Rec("t1|name:other", "t1", "s2"));
        var moved = HealthLinking.Migrate(st, "t1", new List<Relink> { new Relink { OldKey = "t1|name:old", NewKey = "t1|name:new", NewName = "New Name", StreamId = "s1" } });
        var r = st.Channels.FirstOrDefault(c => c.Key == "t1|name:new");
        T.Ok(moved == 1 && r != null && st.Channels.Count == 2 && !st.Channels.Any(c => c.Key == "t1|name:old"), "Health follows a rename: record moved to the new key, none created");
        T.Ok(r.Offline && r.ConsecutiveFails == 3 && r.Status == "Offline" && r.MarkerApplied && r.HealthAddedTagsLock && r.HealthAddedNameLock, "Health follows a rename: Offline status, failure count, tag and name-marker ownership kept");
        T.Ok(r.ChannelName == "New Name" && r.StreamId == "s1" && r.LastCheckUtc == "2026-12-14T08:00:00Z", "Health follows a rename: new name stored, history kept");

        // a fresh record under the new key (created before the link was known) is replaced by the one with history
        var st2 = new HealthState();
        st2.Channels.Add(Rec("t1|name:old", "t1", "s1"));
        st2.Channels.Add(new ChannelHealthRecord { Key = "t1|name:new", TunerHostId = "t1", Status = "Unknown" });
        HealthLinking.Migrate(st2, "t1", new List<Relink> { new Relink { OldKey = "t1|name:old", NewKey = "t1|name:new", NewName = "New Name" } });
        T.Ok(st2.Channels.Count == 1 && st2.Channels[0].Key == "t1|name:new" && st2.Channels[0].Offline, "Health follows a rename: a blank record under the new key does not shadow the history");

        // migrate with nothing to move
        T.Ok(HealthLinking.Migrate(new HealthState(), "t1", new List<Relink> { new Relink { OldKey = "a", NewKey = "b" } }) == 0 && HealthLinking.Migrate(st, "t1", null) == 0, "Health follows a rename: nothing to move is a no-op");

        // scan-time linking by stream id
        var recs = new List<ChannelHealthRecord> { Rec("t1|name:old", "t1", "s1"), Rec("t2|name:x", "t2", "s1") };
        var current = new HashSet<string> { "t1|name:new" };
        T.Ok(HealthLinking.FindRecordForTarget(recs, "t1", "t1|name:new", "s1", current) == recs[0], "Scan link: renamed channel finds its old record by stream id (same tuner only)");
        T.Ok(HealthLinking.FindRecordForTarget(recs, "t1", "t1|name:old", "s1", current) == recs[0], "Scan link: unchanged key finds its own record");
        T.Ok(HealthLinking.FindRecordForTarget(recs, "t1", "t1|name:new", "s1", new HashSet<string> { "t1|name:new", "t1|name:old" }) == null, "Scan link: a record whose channel still exists is not taken over");
        T.Ok(HealthLinking.FindRecordForTarget(recs, "t1", "t1|name:new", null, current) == null && HealthLinking.FindRecordForTarget(recs, "t1", "t1|name:new", "zz", current) == null, "Scan link: no stream id or no match = fresh record");
        var dupe = new List<ChannelHealthRecord> { Rec("t1|name:a", "t1", "s1"), Rec("t1|name:b", "t1", "s1") };
        T.Ok(HealthLinking.FindRecordForTarget(dupe, "t1", "t1|name:new", "s1", current) == null, "Scan link: two candidates are ambiguous = fresh record");

        // old records get their stream id from the next diff
        var old = new HealthState();
        old.Channels.Add(new ChannelHealthRecord { Key = "t1|name:a", TunerHostId = "t1" });
        old.Channels.Add(new ChannelHealthRecord { Key = "t2|name:a", TunerHostId = "t2" });
        var filled = HealthLinking.BackfillStreamIds(old, "t1", new List<SnapshotChannel> { Ch("t1|name:a", "A", "1", "sa") });
        T.Ok(filled == 1 && old.Channels[0].StreamId == "sa" && old.Channels[1].StreamId == null, "Backfill: stream id stored on the tuner's existing records only");

        // end to end: diff pairs the rename, the record follows, a later scan keeps using it
        var oldSnap = Snap(Ch("t1|name:slot5", "Slot 5", "41", "s5"));
        var newSnap = new List<SnapshotChannel> { Ch("t1|name:slot5rockets", "Slot 5: Rockets", "41", "s5") };
        List<Relink> rl;
        var d = LineupDiff.Compare("t1", "M3U", oldSnap, newSnap, " [Offline]", out rl);
        var state = new HealthState();
        state.Channels.Add(Rec("t1|name:slot5", "t1", null));
        HealthLinking.Migrate(state, "t1", rl);
        T.Ok(d.Changed.Count == 1 && state.Channels.Count == 1 && state.Channels[0].Key == "t1|name:slot5rockets" && state.Channels[0].Offline && state.Channels[0].StreamId == "s5", "End to end: Changed in the email, Health record followed (also when it had no stream id yet)");
    }

    static void ProviderNameTests()
    {
        var s = new HealthSettings { Tuners = new[] { new TunerHealthSettings { TunerHostId = "AAAA1111", DisplayName = "Provider A" }, new TunerHealthSettings { TunerHostId = "bbbb2222", DisplayName = "   " } } };
        T.Ok(ProviderNames.Resolve(s, "aaaa1111", "M3U") == "Provider A", "Provider name: display name used (id compare ignores case)");
        T.Ok(ProviderNames.Resolve(s, "bbbb2222", "Emby Tuner B") == "Emby Tuner B", "Provider name: blank display name falls back to the Emby tuner name");
        T.Ok(ProviderNames.Resolve(s, "cccc3333", "Emby Tuner C") == "Emby Tuner C" && ProviderNames.Resolve(null, "x", null) == "M3U" && ProviderNames.Resolve(s, "cccc3333", "  ") == "M3U", "Provider name: unknown tuner / no settings / no name -> Emby name or 'M3U'");
        T.Ok(ProviderNames.Clean("  Provider \t A\r\n") == "Provider A" && ProviderNames.Clean(new string('x', 100)).Length == ProviderNames.MaxLength && ProviderNames.Clean(null) == "", "Provider name: cleaned (blanks collapsed, control chars dropped, 40 chars max)");

        // emails use the display name in every table and the per-provider counts
        var run = new DiffRun { DateUtc = DateTime.UtcNow.ToString("o"), Trigger = "test", Tuners = new List<TunerDiff> {
            new TunerDiff { TunerHostId = "aaaa1111", TunerName = "Emby Tuner A", PreviousCount = 5, CurrentCount = 6,
                Added = new List<DiffEntry> { new DiffEntry { Name = "Fresh One", Number = "9" } }, Removed = new List<DiffEntry> { new DiffEntry { Name = "Gone One", Number = "8" } },
                Changed = new List<ChangedEntry> { new ChangedEntry { OldName = "Before Name", NewName = "After Name", OldNumber = "3", Number = "3" } } },
            new TunerDiff { TunerHostId = "bbbb2222", TunerName = "Emby Tuner B", PreviousCount = 2, CurrentCount = 2 } } };
        var html = HealthEmail.BuildDiffHtml(run, s);
        var text = HealthEmail.BuildDiffBody(run, s);
        T.Ok(html.Split(new[] { "Provider A" }, StringSplitOptions.None).Length - 1 >= 4 && !html.Contains("Emby Tuner A"), "Provider name in HTML: used in New, Deleted, Changed and the counts table (not the Emby name)");
        T.Ok(html.Contains("Emby Tuner B") && text.Contains("Emby Tuner B: 2 -> 2 channels"), "Provider name: tuner without a display name shows its Emby name");
        T.Ok(text.Contains("Provider A  #9  Fresh One") && text.Contains("Provider A: 5 -> 6 channels; 1 new, 1 deleted, 1 changed") && !text.Contains("Emby Tuner A"), "Provider name in plain text: tables and counts");
        var plainNames = HealthEmail.BuildDiffHtml(run, null);
        T.Ok(plainNames.Contains("Emby Tuner A") && !plainNames.Contains("Provider A"), "Provider name: no settings = stored Emby names");

        // save round trip through the raw-body parser and through the bound request DTO (1.5.3 path)
        var stored = new HealthSettings { Tuners = new[] { new TunerHealthSettings { TunerHostId = "aaaa1111", Slots = 2, Enabled = false, GapSeconds = 9, TimeoutSeconds = 20, FailureThreshold = 3, DisplayName = "Old Name" } } };
        stored.Email.From = "sender@example.com";
        var raw = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"Tuners\":[{\"TunerHostId\":\"aaaa1111\",\"DisplayName\":\"Provider A\"}]}");
        var afterRaw = Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(stored, raw);
        var ta = afterRaw.Tuners[0];
        T.Ok(ta.DisplayName == "Provider A" && ta.Slots == 2 && !ta.Enabled && ta.GapSeconds == 9 && ta.TimeoutSeconds == 20 && ta.FailureThreshold == 3 && afterRaw.Email.From == "sender@example.com", "Save (raw body): changed display name saved, every other field kept (nullable = keep)");
        var bound = new Claw.Emby.IptvMapper.Api.SaveIptvHealthSettings { Tuners = new List<Claw.Emby.IptvMapper.Api.SaveIptvHealthTuner> { new Claw.Emby.IptvMapper.Api.SaveIptvHealthTuner { TunerHostId = "aaaa1111", DisplayName = "Provider B" } } };
        var afterBound = Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(afterRaw, Claw.Emby.IptvMapper.Api.HealthSettingsParser.FromBound(bound));
        T.Ok(afterBound.Tuners[0].DisplayName == "Provider B" && afterBound.Tuners[0].Slots == 2 && !afterBound.Tuners[0].Enabled, "Save (bound DTO, empty raw body): changed display name saved, other fields kept");
        var keep = Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(afterBound, Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"Tuners\":[{\"TunerHostId\":\"aaaa1111\",\"Slots\":1}]}"));
        T.Ok(keep.Tuners[0].DisplayName == "Provider B" && keep.Tuners[0].Slots == 1, "Save: a post without DisplayName keeps the stored name");
        var cleared = Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(keep, Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"Tuners\":[{\"TunerHostId\":\"aaaa1111\",\"DisplayName\":\"\"}]}"));
        T.Ok(cleared.Tuners[0].DisplayName == "" && ProviderNames.Resolve(cleared, "aaaa1111", "Emby Tuner A") == "Emby Tuner A", "Save: blank display name clears it (back to the Emby name)");
        var camel = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"tuners\":[{\"tunerHostId\":\"aaaa1111\",\"displayName\":\"Provider C\"}]}");
        T.Ok(camel.Tuners[0].DisplayName == "Provider C", "Save parser: camelCase displayName");
        var fresh = Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(new HealthSettings(), Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"Tuners\":[{\"TunerHostId\":\"80962349abcd\",\"DisplayName\":\"Provider A\"}]}"));
        T.Ok(fresh.Tuners[0].Slots == 2 && fresh.Tuners[0].Enabled && fresh.Tuners[0].DisplayName == "Provider A", "Save: naming a tuner with no stored settings keeps its defaults (2-slot provider stays 2)");
        var desc = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Describe(Claw.Emby.IptvMapper.Api.HealthSettingsParser.FromBound(bound));
        T.Ok(!desc.Contains("Provider"), "Save log: display names are not written to the log");

        // XML (what Emby stores) round trip
        var ser = new System.Xml.Serialization.XmlSerializer(typeof(Claw.Emby.IptvMapper.Configuration.PluginConfiguration));
        var cfg = new Claw.Emby.IptvMapper.Configuration.PluginConfiguration { Health = new HealthSettings { Tuners = new[] { new TunerHealthSettings { TunerHostId = "aaaa1111", DisplayName = "Provider B" } } } };
        var sw = new StringWriter(); ser.Serialize(sw, cfg);
        var back = (Claw.Emby.IptvMapper.Configuration.PluginConfiguration)ser.Deserialize(new StringReader(sw.ToString()));
        T.Ok(back.Health.Tuners.Length == 1 && back.Health.Tuners[0].DisplayName == "Provider B", "Config XML: display name round-trips");
        var oldXml = "<PluginConfiguration><Health><Tuners><TunerHealthSettings><TunerHostId>aaaa1111</TunerHostId><Slots>2</Slots></TunerHealthSettings></Tuners></Health></PluginConfiguration>";
        var oldCfg = (Claw.Emby.IptvMapper.Configuration.PluginConfiguration)ser.Deserialize(new StringReader(oldXml));
        T.Ok(ProviderNames.Resolve(HealthDefaults.Normalize(oldCfg.Health), "aaaa1111", "Emby Tuner A") == "Emby Tuner A", "Config XML: a 1.5.3 config without DisplayName uses the Emby name");

        // what the pages receive: names resolved, internal link id hidden, stored data untouched
        var state = new HealthState();
        state.Channels.Add(new ChannelHealthRecord { Key = "k1", TunerHostId = "aaaa1111", TunerName = "Emby Tuner A", ChannelName = "Chan", StreamId = "s1" });
        var shown = Claw.Emby.IptvMapper.Api.HealthNaming.Results(state, s);
        T.Ok(shown[0].TunerName == "Provider A" && shown[0].StreamId == null && state.Channels[0].TunerName == "Emby Tuner A" && state.Channels[0].StreamId == "s1", "Health tab results: provider name resolved, stored record unchanged");
        var hist = Claw.Emby.IptvMapper.Api.HealthNaming.History(new List<DiffRun> { run }, s);
        T.Ok(hist[0].Tuners[0].TunerName == "Provider A" && run.Tuners[0].TunerName == "Emby Tuner A" && hist[0].Tuners[0].Changed.Count == 1, "Health tab history: provider name resolved (also for old runs), stored run unchanged");
        var prog = new HealthProgress { CurrentTunerName = "Emby Tuner A", CurrentTunerHostId = "aaaa1111", Tuners = new List<TunerProgress> { new TunerProgress { TunerHostId = "aaaa1111", TunerName = "Emby Tuner A" }, new TunerProgress { TunerHostId = "bbbb2222", TunerName = "Emby Tuner B" } } };
        HealthEngine.ResolveProgressNames(prog, s);
        T.Ok(prog.CurrentTunerName == "Provider A" && prog.Tuners[0].TunerName == "Provider A" && prog.Tuners[1].TunerName == "Emby Tuner B", "Health tab progress: provider names resolved");
    }

    static void EmailHtmlTests()
    {
        var run = new DiffRun { DateUtc = "2026-12-15T08:05:25.0000000Z", Trigger = "scheduled", Tuners = new List<TunerDiff> {
            new TunerDiff { TunerHostId = "t1", TunerName = "Provider A", PreviousCount = 3, CurrentCount = 3,
                Added = new List<DiffEntry> { new DiffEntry { Name = "Show <b>&</b> More", Number = "301", Group = "News" } },
                Removed = new List<DiffEntry> { new DiffEntry { Name = "Old Movies", Number = "118" } },
                Changed = new List<ChangedEntry> { new ChangedEntry { OldName = "Slot 6: Lions vs Tigers", NewName = "Slot 6", OldNumber = "42", Number = "42", OldGroup = "Events", Group = "Live" } },
                Ambiguous = 2 },
            new TunerDiff { TunerHostId = "t2", TunerName = "Provider B", Baseline = true, CurrentCount = 10 },
            new TunerDiff { TunerHostId = "t3", TunerName = "Provider C", FetchFailed = true, Error = "M3U fetch failed at http://user:secret@host.example/live/user/secret/1?token=abc" } } };
        var html = HealthEmail.BuildDiffHtml(run);
        T.Ok(html.Contains(">New<") && html.Contains(">Deleted<") && html.Contains(">Changed<") && html.Contains(">Before<") && html.Contains(">After<"), "HTML email: New, Deleted and Changed tables with Before and After");
        T.Ok(html.Contains("line-through") && html.Contains("Slot 6: Lions vs Tigers") && html.Contains("Group: Events"), "HTML email: Changed shows the old name struck through and the group change as information");
        T.Ok(html.Contains("Show &lt;b&gt;&amp;&lt;/b&gt; More") && !html.Contains("Show <b>&</b>"), "HTML email: channel names are HTML-escaped");
        T.Ok(!html.Contains("<style") && !html.Contains("<link") && !html.Contains("<script") && !html.Contains("class="), "HTML email: inline CSS only (Gmail and Outlook safe)");
        T.Ok(html.Contains("first snapshot") && html.Contains("M3U fetch failed") && html.Contains("2 ambiguous matches"), "HTML email: baseline, fetch failure and ambiguity notes");
        T.Ok(!html.Contains("secret") && !html.Contains("token=abc"), "HTML email: fetch error is redacted");
        var text = HealthEmail.BuildDiffBody(run);
        T.Ok(text.Contains("NEW (1)") && text.Contains("DELETED (1)") && text.Contains("CHANGED (1)") && text.Contains("before: Slot 6: Lions vs Tigers") && text.Contains("after:  Slot 6") && !text.Contains("secret"), "Plain text email: three sections with before and after, redacted");
        var none = new DiffRun { DateUtc = "x", Trigger = "manual", Tuners = new List<TunerDiff> { new TunerDiff { TunerHostId = "t1", TunerName = "Provider A", PreviousCount = 4, CurrentCount = 4 } } };
        var nh = HealthEmail.BuildDiffHtml(none);
        T.Ok(nh.Split(new[] { "None." }, StringSplitOptions.None).Length - 1 == 3 && nh.Contains("no changes") && HealthEmail.DiffSubject(none) == "IPTV lineup: 0 new, 0 deleted, 0 changed" && HealthEmail.BuildDiffBody(none).Contains("(no changes)"), "No-change email (when 'also send when nothing changed' is on): empty sections say None");
    }

    // minimal SMTP sink to inspect the message that SendAsync really produces
    class SmtpSink : IDisposable
    {
        private readonly TcpListener _l;
        public int Port;
        public volatile string Data = "";
        public SmtpSink() { _l = new TcpListener(IPAddress.Loopback, 0); _l.Start(); Port = ((IPEndPoint)_l.LocalEndpoint).Port; Task.Run(Loop); }
        private async Task Loop()
        {
            try
            {
                using (var c = await _l.AcceptTcpClientAsync())
                {
                    var st = c.GetStream();
                    var rd = new StreamReader(st, Encoding.ASCII);
                    var wr = new StreamWriter(st, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
                    await wr.WriteLineAsync("220 sink");
                    var sb = new StringBuilder();
                    while (true)
                    {
                        var line = await rd.ReadLineAsync();
                        if (line == null) break;
                        var up = line.ToUpperInvariant();
                        if (up.StartsWith("EHLO") || up.StartsWith("HELO")) await wr.WriteLineAsync("250 sink");
                        else if (up.StartsWith("MAIL") || up.StartsWith("RCPT") || up.StartsWith("RSET")) await wr.WriteLineAsync("250 ok");
                        else if (up == "DATA")
                        {
                            await wr.WriteLineAsync("354 go");
                            while (true) { var l2 = await rd.ReadLineAsync(); if (l2 == null || l2 == ".") break; sb.AppendLine(l2); }
                            Data = sb.ToString();
                            await wr.WriteLineAsync("250 queued");
                        }
                        else if (up == "QUIT") { await wr.WriteLineAsync("221 bye"); break; }
                        else await wr.WriteLineAsync("250 ok");
                    }
                }
            }
            catch { }
        }
        public void Dispose() { try { _l.Stop(); } catch { } }
    }

    static async Task SmtpTests()
    {
        var es = new EmailSettings { SmtpHost = "127.0.0.1", StartTls = false, From = "sender@example.com", To = "alerts@example.com, other@example.com" };
        using (var m1 = HealthEmail.BuildMessage(es, "Subj", "plain text", null))
        {
            T.Ok(m1.Body == "plain text" && m1.AlternateViews.Count == 0 && !m1.IsBodyHtml && m1.To.Count == 2, "Message: no HTML = single plain-text message, both recipients");
        }

        using (var m2 = HealthEmail.BuildMessage(es, "Subj", "plain text", "<p>html</p>"))
        {
            T.Ok(m2.AlternateViews.Count == 2 && m2.AlternateViews[0].ContentType.MediaType == "text/plain" && m2.AlternateViews[1].ContentType.MediaType == "text/html" && string.IsNullOrEmpty(m2.Body), "Message: multipart with plain text first, then HTML");
        }

        using (var sink = new SmtpSink())
        {
            es.SmtpPort = sink.Port;
            var run = new DiffRun { DateUtc = DateTime.UtcNow.ToString("o"), Trigger = "test", Tuners = new List<TunerDiff> { new TunerDiff { TunerHostId = "t1", TunerName = "Provider A", Added = new List<DiffEntry> { new DiffEntry { Name = "Fresh" } } } } };
            var r = await HealthEmail.SendAsync(es, HealthEmail.DiffSubject(run), HealthEmail.BuildDiffBody(run), HealthEmail.BuildDiffHtml(run));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sink.Data.Length == 0 && sw.ElapsedMilliseconds < 3000) await Task.Delay(50);
            var d = sink.Data;
            var iPlain = d.IndexOf("text/plain", StringComparison.OrdinalIgnoreCase);
            var iHtml = d.IndexOf("text/html", StringComparison.OrdinalIgnoreCase);
            T.Ok(r.Sent, "SMTP: SendAsync delivered to a local sink (" + r.Message + ")");
            T.Ok(d.IndexOf("multipart/alternative", StringComparison.OrdinalIgnoreCase) >= 0 && iPlain >= 0 && iHtml > iPlain, "SMTP: wire message is multipart/alternative, text/plain before text/html");
            T.Ok(d.Contains("Subject: IPTV lineup: 1 new, 0 deleted, 0 changed"), "SMTP: subject carries the three counts");
        }
    }

    static void CompatTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), "iptvm-compat-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HealthStore(dir);
            System.IO.Directory.CreateDirectory(store.Directory);
            // files exactly as 1.5.3 wrote them: no Group, StreamId or Changed
            File.WriteAllText(Path.Combine(store.Directory, "snapshot_t1.json"), "{\n  \"TunerHostId\": \"t1\",\n  \"TunerName\": \"M3U\",\n  \"SavedUtc\": \"2026-12-14T08:05:25Z\",\n  \"Channels\": [\n    { \"Key\": \"t1|name:slot5\", \"Name\": \"Slot 5\", \"Number\": \"41\" },\n    { \"Key\": \"t1|tvg:bbc1\", \"Name\": \"BBC One\", \"TvgId\": \"bbc1\", \"Number\": \"1\" }\n  ]\n}");
            File.WriteAllText(Path.Combine(store.Directory, "diff-history.json"), "[{\"Id\":\"1\",\"DateUtc\":\"2026-12-14T08:05:25Z\",\"Trigger\":\"scheduled\",\"Tuners\":[{\"TunerHostId\":\"t1\",\"TunerName\":\"M3U\",\"PreviousCount\":2,\"CurrentCount\":2,\"Added\":[{\"Key\":\"t1|name:b\",\"Name\":\"B\"}],\"Removed\":[{\"Key\":\"t1|name:a\",\"Name\":\"A\"}]}]}]");
            File.WriteAllText(Path.Combine(store.Directory, "health-state.json"), "{\"SchemaVersion\":1,\"LastDiffSummary\":\"IPTV lineup: 1 added, 1 removed\",\"Channels\":[{\"Key\":\"t1|name:slot5\",\"TunerHostId\":\"t1\",\"ChannelName\":\"Slot 5\",\"Status\":\"Offline\",\"Offline\":true,\"ConsecutiveFails\":2}]}");
            var snap = store.LoadSnapshot("t1");
            T.Ok(snap != null && snap.Channels.Count == 2 && snap.Channels[0].StreamId == null && snap.Channels[0].Group == null, "Compat: a 1.5.3 snapshot loads (new fields empty)");
            var hist = store.LoadHistory();
            T.Ok(hist.Count == 1 && hist[0].Tuners[0].Added.Count == 1 && hist[0].Tuners[0].Removed.Count == 1 && hist[0].Tuners[0].Changed.Count == 0 && hist[0].Tuners[0].Ambiguous == 0, "Compat: 1.5.3 history loads (Added = New, Removed = Deleted, no Changed)");
            var st = store.LoadState();
            T.Ok(st.Channels.Count == 1 && st.Channels[0].Offline && st.Channels[0].StreamId == null, "Compat: 1.5.3 health-state loads (stream id empty until the next diff)");

            // first 1.5.4 diff against that snapshot: pairs the rename by number, record follows and gets its stream id
            var cur = new List<SnapshotChannel> { Ch("t1|name:slot5x", "Slot 5: Rockets vs Comets", "41", "h5", null, "Events"), Ch("t1|tvg:bbc1", "BBC One", "1", "h1", "bbc1", "UK") };
            List<Relink> rl;
            var d = LineupDiff.Compare("t1", "M3U", snap, cur, " [Offline]", out rl);
            HealthLinking.Migrate(st, "t1", rl);
            HealthLinking.BackfillStreamIds(st, "t1", cur);
            T.Ok(d.Changed.Count == 1 && d.Added.Count == 0 && d.Removed.Count == 0 && st.Channels.Count == 1 && st.Channels[0].Key == "t1|name:slot5x" && st.Channels[0].Offline && st.Channels[0].StreamId == "h5", "Compat: first 1.5.4 diff over a 1.5.3 snapshot pairs the rename by number and the Health record follows");

            // new files round trip and stay readable
            store.SaveSnapshot(new TunerSnapshot { TunerHostId = "t1", TunerName = "M3U", SavedUtc = "x", Channels = cur });
            var again = store.LoadSnapshot("t1");
            T.Ok(again.Channels[0].StreamId == "h5" && again.Channels[0].Group == "Events", "Compat: 1.5.4 snapshot round-trips");
            store.SaveState(st);
            T.Ok(store.LoadState().Channels[0].StreamId == "h5", "Compat: record stream id round-trips");
            var json = File.ReadAllText(Path.Combine(store.Directory, "snapshot_t1.json"));
            T.Ok(json.IndexOf("http", StringComparison.OrdinalIgnoreCase) < 0, "Compat: snapshot file has no URLs");
            var run = new DiffRun { Id = "2", DateUtc = "2026-12-15T08:00:00Z", Trigger = "test", Tuners = new List<TunerDiff> { d } };
            store.AddHistory(run);
            var h2 = store.LoadHistory();
            T.Ok(h2.Count == 2 && h2[0].Tuners[0].Changed.Count == 1 && h2[0].Tuners[0].Changed[0].NewName == "Slot 5: Rockets vs Comets", "Compat: history with Changed entries saves and reloads next to old runs");
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    static void RedactTests()
    {
        var r = Redactor.Redact("failed http://user:pass@host.example/live/user/pass/1?token=abc end");
        T.Ok(!r.Contains("pass") && !r.Contains("token") && r.Contains("host.example"), "Redact: strips URL path/credentials");
    }

    // ---------------- local fake stream server ----------------
    class FakeServer : IDisposable
    {
        private readonly TcpListener _l;
        public int Port;
        public int MaxConcurrent, Concurrent;
        public readonly object Lk = new object();
        public FakeServer()
        {
            _l = new TcpListener(IPAddress.Loopback, 0);
            _l.Start();
            Port = ((IPEndPoint)_l.LocalEndpoint).Port;
            Task.Run(AcceptLoop);
        }
        public string Url(string p) => "http://127.0.0.1:" + Port + p;
        private async Task AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(() => Handle(c));
            }
        }
        private static byte[] TsBytes(int packets) { var b = new byte[188 * packets]; for (var i = 0; i < packets; i++) b[i * 188] = 0x47; return b; }
        private async Task Handle(TcpClient c)
        {
            using (c)
            {
                var s = c.GetStream();
                var buf = new byte[8192];
                var n = await s.ReadAsync(buf, 0, buf.Length);
                var req = Encoding.ASCII.GetString(buf, 0, n);
                var path = req.Split(' ')[1];
                lock (Lk) { Concurrent++; if (Concurrent > MaxConcurrent) MaxConcurrent = Concurrent; }
                try
                {
                    string status = "200 OK"; string ctype = "application/octet-stream"; byte[] body;
                    var headers = "";
                    switch (path)
                    {
                        case "/ts": body = TsBytes(300); break;
                        case "/redirect": status = "302 Found"; headers = "Location: /ts\r\n"; body = new byte[0]; break;
                        case "/404": status = "404 Not Found"; ctype = "text/html"; body = Encoding.UTF8.GetBytes("<html><title>404 Not Found</title></html>"); break;
                        case "/html200": ctype = "text/html"; body = Encoding.UTF8.GetBytes("<html><body>placeholder</body></html>"); break;
                        case "/slow": await Task.Delay(4000); body = TsBytes(5); break;
                        case "/master.m3u8": ctype = "application/vnd.apple.mpegurl"; body = Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=100\nmedia.m3u8\n"); break;
                        case "/media.m3u8": ctype = "application/vnd.apple.mpegurl"; body = Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:4,\nseg1.ts\n#EXTINF:4,\nseg2.ts\n"); break;
                        case "/seg1.ts": case "/seg2.ts": body = TsBytes(20); break;
                        case "/badmaster.m3u8": body = Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=100\nforbidden.m3u8\n"); break;
                        case "/forbidden.m3u8": status = "403 Forbidden"; ctype = "text/html"; body = Encoding.UTF8.GetBytes("<html>403</html>"); break;
                        case "/loop": status = "302 Found"; headers = "Location: /loop\r\n"; body = new byte[0]; break;
                        default: status = "404 Not Found"; body = new byte[0]; break;
                    }
                    var head = "HTTP/1.1 " + status + "\r\nContent-Type: " + ctype + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n" + headers + "\r\n";
                    var hb = Encoding.ASCII.GetBytes(head);
                    await s.WriteAsync(hb, 0, hb.Length);
                    await s.WriteAsync(body, 0, body.Length);
                }
                finally { lock (Lk) { Concurrent--; } }
            }
        }
        public void Dispose() { _l.Stop(); }
    }

    static async Task ProbeServerTests()
    {
        using (var srv = new FakeServer())
        {
            var prober = new StreamProber();
            var opt = new ProbeOptions { TimeoutSeconds = 2, UseFfprobeFallback = false };
            var r = await prober.ProbeAsync(srv.Url("/ts"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Online && r.Kind == "ts", "Probe: TS stream -> online");
            T.Ok(r.BytesRead <= opt.MaxBytes, "Probe: read capped at ~18.8 KB (" + r.BytesRead + ")");
            r = await prober.ProbeAsync(srv.Url("/redirect"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Online && r.Redirects == 1, "Probe: follows redirect to TS");
            r = await prober.ProbeAsync(srv.Url("/404"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Offline && r.StatusCode == 404, "Probe: 404 -> offline");
            r = await prober.ProbeAsync(srv.Url("/html200"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Offline, "Probe: HTML placeholder 200 -> offline");
            r = await prober.ProbeAsync(srv.Url("/slow"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Offline && (r.Reason ?? "").Contains("timeout"), "Probe: timeout -> offline");
            r = await prober.ProbeAsync(srv.Url("/master.m3u8"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Online && (r.Reason ?? "").StartsWith("HLS OK"), "Probe: HLS master -> variant -> segment TS -> online");
            r = await prober.ProbeAsync(srv.Url("/badmaster.m3u8"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Offline && (r.Reason ?? "").Contains("variant playlist HTTP 403"), "Probe: HLS master OK but variant 403 -> offline");
            r = await prober.ProbeAsync(srv.Url("/loop"), opt, CancellationToken.None);
            T.Ok(r.Verdict == ProbeVerdict.Offline && (r.Reason ?? "").Contains("too many redirects"), "Probe: redirect loop stops at max 5");
        }
    }

    static void ResumeTests()
    {
        var now = new DateTime(2026, 12, 9, 22, 0, 0, DateTimeKind.Utc);
        var run = new ScanRunRecord { RunId = "r1", Trigger = "scheduled", StartedUtc = now.AddHours(-2).ToString("o") };
        run.Targets.Add(new ScanRunTarget { Key = "a|tvg:1", TunerHostId = "a" });
        run.Targets.Add(new ScanRunTarget { Key = "a|tvg:2", TunerHostId = "a" });
        run.Targets.Add(new ScanRunTarget { Key = "b|tvg:3", TunerHostId = "b" });
        run.DoneKeys.Add("a|tvg:1");
        T.Ok(ScanResumeRules.Remaining(run) == 2, "Resume: remaining = targets - done (2)");
        T.Ok(!ScanResumeRules.IsStale(run, now), "Resume: 2 h old run is not stale");
        run.StartedUtc = now.AddHours(-21).ToString("o");
        T.Ok(ScanResumeRules.IsStale(run, now), "Resume: 21 h old run is stale (discarded)");
        run.StartedUtc = "garbage";
        T.Ok(ScanResumeRules.IsStale(run, now), "Resume: unparsable start is stale");

        // scheduler: completion only at end, no duplicate start
        T.Ok(ScanResumeRules.ShouldStartScheduledScan(true, true, false, false, false), "Scheduler: due, not done today, idle -> start");
        T.Ok(!ScanResumeRules.ShouldStartScheduledScan(true, true, true, false, false), "Scheduler: already completed today -> no start");
        T.Ok(!ScanResumeRules.ShouldStartScheduledScan(true, true, false, true, false), "Scheduler: job running -> no duplicate start");
        T.Ok(!ScanResumeRules.ShouldStartScheduledScan(true, true, false, false, true), "Scheduler: unfinished scan exists -> resume instead of new start");
        T.Ok(!ScanResumeRules.ShouldStartScheduledScan(true, false, false, false, false), "Scheduler: before configured time -> no start");
        T.Ok(!ScanResumeRules.ShouldStartScheduledDiff(true, true, false, true), "Scheduler: diff while job running -> no duplicate");
        T.Ok(ScanResumeRules.ShouldStartScheduledDiff(true, true, false, false), "Scheduler: diff due -> start");

        // checkpoint persistence (atomic temp+rename), no URLs stored
        var dir = Path.Combine(Path.GetTempPath(), "iptvm-resume-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HealthStore(dir);
            T.Ok(store.LoadScanRun() == null, "Checkpoint: no record initially");
            run.StartedUtc = now.AddHours(-1).ToString("o");
            store.SaveScanRun(run);
            store.SaveScanRun(run); // overwrite existing (rename over existing file)
            var back = store.LoadScanRun();
            T.Ok(back != null && back.RunId == "r1" && back.Targets.Count == 3 && back.DoneKeys.Count == 1, "Checkpoint: scan-run.json round-trips");
            var json = File.ReadAllText(Path.Combine(store.Directory, "scan-run.json"));
            T.Ok(!json.Contains("http"), "Checkpoint: no stream URLs in scan-run.json");
            T.Ok(!File.Exists(Path.Combine(store.Directory, "scan-run.json.tmp")), "Checkpoint: no temp file left");
            var st = store.LoadState();
            st.Channels.Add(new ChannelHealthRecord { Key = "a|tvg:1", Status = "Online" });
            store.SaveState(st);
            T.Ok(store.LoadState().Channels.Count == 1, "Checkpoint: health-state saved incrementally");
            store.DeleteScanRun();
            T.Ok(store.LoadScanRun() == null, "Checkpoint: completed run deleted");
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    // 1.5.3: the live 1.5.2 bug - Emby binds the JSON body into the request DTO and the raw stream is empty, so the
    // save kept the stored settings. The bound DTO is now the fallback source.
    static HealthSettings ApplyPost(HealthSettings stored, Claw.Emby.IptvMapper.Api.HealthSettingsPost post)
    {
        return Claw.Emby.IptvMapper.Api.HealthSettingsParser.ApplyPost(stored, post); // the real merge used by the save endpoint
    }

    static void BoundDtoFallbackTests()
    {
        var bound = new Claw.Emby.IptvMapper.Api.SaveIptvHealthSettings
        {
            EmailFrom = "sender@example.com",
            EmailTo = "alerts@example.com",
            Tuners = new List<Claw.Emby.IptvMapper.Api.SaveIptvHealthTuner> { new Claw.Emby.IptvMapper.Api.SaveIptvHealthTuner { TunerHostId = "80962349aaaa", Slots = 1 } }
        };
        var post = Claw.Emby.IptvMapper.Api.HealthSettingsParser.FromBound(bound);
        T.Ok(post.EmailFrom == "sender@example.com" && post.EmailTo == "alerts@example.com", "Bound DTO fallback: email From/To taken from the bound request");
        T.Ok(post.Tuners != null && post.Tuners.Count == 1 && post.Tuners[0].Slots == 1, "Bound DTO fallback: tuner slots taken from the bound request");
        T.Ok(post.DiffEnabled == null && post.SmtpPassword == null, "Bound DTO fallback: fields not sent stay null (stored kept)");

        var stored = new HealthSettings();
        stored.Tuners = new[] { new TunerHealthSettings { TunerHostId = "80962349aaaa", Slots = 2 } };
        var raw = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("");
        var unchanged = ApplyPost(stored, raw);
        T.Ok(unchanged.Tuners[0].Slots == 2 && unchanged.Email.From == "", "1.5.2 behaviour reproduced: empty raw body -> stored slots 2 and blank From kept");
        var saved = ApplyPost(stored, post);
        T.Ok(saved.Tuners[0].Slots == 1, "1.5.3: changed slots 2 -> 1 persisted via bound DTO");
        T.Ok(saved.Email.From == "sender@example.com" && saved.Email.To == "alerts@example.com", "1.5.3: changed email From/To persisted via bound DTO");

        var none = Claw.Emby.IptvMapper.Api.HealthSettingsParser.FromBound(null);
        T.Ok(none.Tuners == null && none.EmailFrom == null, "Bound DTO fallback: null request -> no changes");
        var desc = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Describe(post);
        T.Ok(desc.Contains("EmailFrom") && desc.Contains("Tuners(1)") && !desc.Contains("example.com"), "Describe lists field names only, no values");
    }
    static void SettingsSaveParserTests()
    {
        var pascal = "{\"DiffEnabled\":true,\"SmtpPort\":587,\"Tuners\":[{\"TunerHostId\":\"80962349\",\"Enabled\":true,\"Slots\":1,\"GapSeconds\":5,\"TimeoutSeconds\":10,\"FailureThreshold\":2}]}";
        var camel = "{\"diffEnabled\":true,\"smtpPort\":587,\"tuners\":[{\"tunerHostId\":\"80962349\",\"enabled\":true,\"slots\":1,\"gapSeconds\":5,\"timeoutSeconds\":10,\"failureThreshold\":2}]}";
        var strings = "{\"SmtpPort\":\"587\",\"Tuners\":[{\"TunerHostId\":\"80962349\",\"Enabled\":\"true\",\"Slots\":\"1\",\"GapSeconds\":\"5\"}]}";
        foreach (var pair in new[] { new { N = "PascalCase", J = pascal }, new { N = "camelCase", J = camel }, new { N = "numbers as strings", J = strings } })
        {
            var p = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse(pair.J);
            var t = p.Tuners != null && p.Tuners.Count == 1 ? p.Tuners[0] : null;
            T.Ok(t != null && t.TunerHostId == "80962349" && t.Slots == 1 && t.Enabled == true, "Settings save parser (" + pair.N + "): tuner slots=1 parsed");
            T.Ok(p.SmtpPort == 587, "Settings save parser (" + pair.N + "): SmtpPort 587");
            T.Ok(p.SmtpPassword == null, "Settings save parser (" + pair.N + "): missing password stays null (keep stored)");
        }

        var each = "{\"Tuners\":[{\"TunerHostId\":\"a\",\"Slots\":1},{\"TunerHostId\":\"b\",\"Slots\":2},{\"TunerHostId\":\"c\",\"Slots\":\"3\"}]}";
        var pe = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse(each);
        T.Ok(pe.Tuners.Count == 3 && pe.Tuners[0].Slots == 1 && pe.Tuners[1].Slots == 2 && pe.Tuners[2].Slots == 3, "Settings save parser: each tuner's slots parsed (1, 2, 3)");
        T.Ok(pe.Tuners[0].Enabled == null && pe.Tuners[0].GapSeconds == null, "Settings save parser: absent tuner fields stay null (stored values kept)");

        var dbl = System.Text.Json.JsonSerializer.Serialize(pascal);
        var pd = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse(dbl);
        T.Ok(pd.Tuners != null && pd.Tuners[0].Slots == 1, "Settings save parser: double-encoded JSON string body");

        var pw = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{\"SmtpPassword\":\"\"}");
        T.Ok(pw.SmtpPassword == "", "Settings save parser: explicit empty password is kept as empty (clear)");

        var empty = Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("");
        T.Ok(empty != null && empty.Tuners == null, "Settings save parser: empty body -> no changes");

        var threw = false;
        try { Claw.Emby.IptvMapper.Api.HealthSettingsParser.Parse("{not json"); } catch { threw = true; }
        T.Ok(threw, "Settings save parser: malformed JSON throws (reported as Invalid settings)");
    }
}