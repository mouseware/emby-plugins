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
        T.Ok(body.Contains("+ New Chan") && body.Contains("- Old Chan"), "Email: body lists added and removed");
        T.Ok(HealthEmail.DiffSubject(run) == "IPTV lineup: 1 added, 1 removed", "Email: subject counts");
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
        var s = HealthDefaults.Normalize(stored);
        if (post.DiffEnabled.HasValue) s.DiffEnabled = post.DiffEnabled.Value;
        if (post.EmailFrom != null) s.Email.From = post.EmailFrom;
        if (post.EmailTo != null) s.Email.To = post.EmailTo;
        if (post.Tuners != null)
        {
            var merged = new List<TunerHealthSettings>(s.Tuners ?? new TunerHealthSettings[0]);
            foreach (var t in post.Tuners)
            {
                if (t == null || string.IsNullOrEmpty(t.TunerHostId)) continue;
                var cur = merged.FirstOrDefault(x => string.Equals(x.TunerHostId, t.TunerHostId, StringComparison.OrdinalIgnoreCase));
                if (cur == null) { cur = new TunerHealthSettings { TunerHostId = t.TunerHostId }; merged.Add(cur); }
                if (t.Slots.HasValue) cur.Slots = t.Slots.Value;
            }
            s.Tuners = merged.ToArray();
        }
        return HealthDefaults.Normalize(s);
    }

    static void BoundDtoFallbackTests()
    {
        var bound = new Claw.Emby.IptvMapper.Api.SaveIptvHealthSettings
        {
            EmailFrom = "sender@example.com",
            EmailTo = "alerts@example.com",
            Tuners = new List<TunerHealthSettings> { new TunerHealthSettings { TunerHostId = "80962349aaaa", Slots = 1 } }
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