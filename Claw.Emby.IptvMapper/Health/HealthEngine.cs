using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Logging;
using Claw.Emby.IptvMapper.Configuration;

namespace Claw.Emby.IptvMapper.Health
{
    public class TunerDescriptor
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Url { get; set; }
        public string UserAgent { get; set; }
        public string Referer { get; set; }
    }

    /// <summary>Runs the daily M3U diff and the channel health scan. One public constructor (Emby 4.10 DI).</summary>
    public class HealthEngine
    {
        private static readonly HttpClient M3uClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(60) };
        private readonly IServerConfigurationManager _config;
        private readonly ILibraryManager _library;
        private readonly ISessionManager _sessions;
        private readonly ILogger _logger;
        private readonly HealthStore _store;
        private readonly StreamProber _prober = new StreamProber();
        private readonly SemaphoreSlim _runLock = new SemaphoreSlim(1, 1);
        private volatile bool _playbackActive;
        private volatile string _currentJob;

        public HealthEngine(IServerConfigurationManager config, ILibraryManager library, ISessionManager sessions, ILogManager logManager)
        {
            _config = config;
            _library = library;
            _sessions = sessions;
            _logger = logManager.GetLogger("IptvMapper.Health");
            _store = new HealthStore(config.ApplicationPaths.DataPath);
        }

        public HealthStore Store => _store;
        public string CurrentJob => _currentJob;

        /// <summary>General tab master switch. Off = Health schedules, scans, diffs and emails are stopped.</summary>
        public bool PluginEnabled => Plugin.Instance?.Configuration?.Enabled != false;

        public HealthSettings Settings
        {
            get
            {
                var cfg = Plugin.Instance?.Configuration;
                return HealthDefaults.Normalize(cfg?.Health);
            }
        }

        // ---------------------------------------------------------------- idle

        public bool IsIdle()
        {
            try
            {
                if (_sessions?.Sessions == null) return true;
                return !_sessions.Sessions.Any(s => s != null && s.NowPlayingItem != null);
            }
            catch
            {
                return true;
            }
        }

        public void NotifyPlaybackStart() { _playbackActive = true; }
        public void NotifyPlaybackStopped() { _playbackActive = !IsIdle(); }

        private bool MustWaitForIdle(HealthSettings s) => s.OnlyWhenIdle && (_playbackActive || !IsIdle());

        /// <summary>Waits (polling every 30 s) until idle, or returns false if cancelled.</summary>
        private async Task<bool> WaitForIdleAsync(HealthSettings s, CancellationToken ct, IProgress<double> progress, string what)
        {
            var logged = false;
            while (MustWaitForIdle(s))
            {
                if (!logged)
                {
                    _logger.Info("IptvMapper.Health: " + what + " paused - playback active (only scan when idle).");
                    logged = true;
                    lock (_progLock)
                    {
                        if (_prog != null) { _prog.PausedForPlayback = true; _prog.PausedSinceUtc = DateTime.UtcNow.ToString("o"); }
                    }

                    Checkpoint(null, true);
                }

                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            }

            if (logged)
            {
                lock (_progLock)
                {
                    if (_prog != null) { _prog.PausedForPlayback = false; _prog.PausedSinceUtc = null; }
                }
            }

            return true;
        }

        // ---------------------------------------------------------------- tuners

        public List<TunerDescriptor> GetTuners()
        {
            var list = new List<TunerDescriptor>();
            try
            {
                var options = (LiveTvOptions)_config.GetConfiguration("livetv");
                foreach (var t in options?.TunerHosts ?? Array.Empty<TunerHostInfo>())
                {
                    if (t == null || string.IsNullOrEmpty(t.Id) || !string.Equals(t.Type, "m3u", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new TunerDescriptor
                    {
                        Id = t.Id,
                        Name = string.IsNullOrWhiteSpace(t.FriendlyName) ? "M3U" : t.FriendlyName,
                        Url = t.Url,
                        UserAgent = t.UserAgent,
                        Referer = t.Referrer
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.Error("IptvMapper.Health: cannot read Live TV configuration: " + ex.GetType().Name);
            }

            return list;
        }

        private async Task<(List<M3uChannel> channels, string error)> FetchM3uAsync(TunerDescriptor t, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(t.Url)) return (null, "tuner has no M3U URL");
            if (!Uri.TryCreate(t.Url, UriKind.Absolute, out var uri))
            {
                // local file
                try
                {
                    var path = t.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(t.Url).LocalPath : t.Url;
                    return (M3uParser.Parse(await System.IO.File.ReadAllTextAsync(path, ct).ConfigureAwait(false)), null);
                }
                catch (Exception ex)
                {
                    return (null, "cannot read local M3U: " + ex.GetType().Name);
                }
            }

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    if (!string.IsNullOrWhiteSpace(t.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", t.UserAgent);
                    using (var resp = await M3uClient.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return (null, "M3U HTTP " + (int)resp.StatusCode);
                        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        return (M3uParser.Parse(text), null);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                var e = ex; while (e.InnerException != null) e = e.InnerException;
                return (null, "M3U fetch failed: " + e.GetType().Name);
            }
        }

        private HashSet<string> DisabledManagementIds()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var options = (LiveTvOptions)_config.GetConfiguration("livetv");
                foreach (var o in options?.ChannelOptions ?? Array.Empty<ChannelOptions>())
                {
                    if (o != null && o.Disabled && !string.IsNullOrEmpty(o.Id)) set.Add(o.Id);
                }
            }
            catch { }
            return set;
        }

        // ---------------------------------------------------------------- daily diff

        public async Task<DiffRun> RunDiffAsync(string trigger, CancellationToken ct, IProgress<double> progress = null)
        {
            if (!PluginEnabled) { _logger.Info("IptvMapper.Health: lineup diff skipped - plugin disabled on the General tab."); return new DiffRun { Id = DateTime.UtcNow.Ticks.ToString(), DateUtc = DateTime.UtcNow.ToString("o"), Trigger = trigger }; }
            await _runLock.WaitAsync(ct).ConfigureAwait(false);
            _currentJob = "diff";
                lock (_progLock) { _prog = new HealthProgress { JobType = "diff", Trigger = trigger, StartedUtc = DateTime.UtcNow.ToString("o"), Running = true }; }
            try
            {
                var s = Settings;
                var run = new DiffRun { Id = DateTime.UtcNow.Ticks.ToString(), DateUtc = DateTime.UtcNow.ToString("o"), Trigger = trigger };
                var diffTuners = GetTuners().Where(x => HealthDefaults.ForTuner(s, x.Id).Enabled).ToList();
                var relinkSets = new List<KeyValuePair<string, List<Relink>>>();
                var currentLineups = new List<KeyValuePair<string, List<SnapshotChannel>>>();
                lock (_progLock) { _prog.Total = diffTuners.Count; }
                foreach (var t in diffTuners)
                {
                    lock (_progLock)
                    {
                        if (_prog != null)
                        {
                            _prog.CurrentTunerName = t.Name;
                            _prog.CurrentTunerHostId = t.Id;
                            var tp = _prog.Tuners.FirstOrDefault(x => x.TunerHostId == t.Id);
                            if (tp == null) { tp = new TunerProgress { TunerHostId = t.Id, TunerName = t.Name, Total = 1 }; _prog.Tuners.Add(tp); }
                        }
                    }
                    try
                    {
                    ct.ThrowIfCancellationRequested();
                    var ts = HealthDefaults.ForTuner(s, t.Id);
                    var td = new TunerDiff { TunerHostId = t.Id, TunerName = t.Name, CheckedUtc = DateTime.UtcNow.ToString("o") };
                    if (!ts.Enabled)
                    {
                        // Tuner disabled in Health settings: skipped entirely (no fetch-failed entry, no email trigger).
                        continue;
                    }

                    var (channels, error) = await FetchM3uAsync(t, ct).ConfigureAwait(false);
                    if (channels == null || channels.Count == 0)
                    {
                        td.FetchFailed = true;
                        td.Error = error ?? "M3U contained no channels";
                        run.Tuners.Add(td);
                        continue;
                    }

                    var current = LineupDiff.ToSnapshotChannels(t.Id, channels);
                    var previous = _store.LoadSnapshot(t.Id);
                    List<Relink> relinks;
                    td = LineupDiff.Compare(t.Id, t.Name, previous, current, s.OfflineMarker, out relinks);
                    run.Tuners.Add(td);
                    relinkSets.Add(new KeyValuePair<string, List<Relink>>(t.Id, relinks));
                    currentLineups.Add(new KeyValuePair<string, List<SnapshotChannel>>(t.Id, current));
                    _store.SaveSnapshot(new TunerSnapshot { TunerHostId = t.Id, TunerName = t.Name, SavedUtc = DateTime.UtcNow.ToString("o"), Channels = current });

                    }
                    finally
                    {
                        lock (_progLock) { if (_prog != null) _prog.Done++; }
                        ReportTaskProgress(progress);
                    }
                }

                _store.AddHistory(run);
                var state = _store.LoadState();
                // 1.5.4: a renamed channel keeps its Health record (failure history, Offline status, tag and name-marker ownership).
                var followed = 0;
                foreach (var rs in relinkSets) followed += HealthLinking.Migrate(state, rs.Key, rs.Value);
                foreach (var cl in currentLineups) HealthLinking.BackfillStreamIds(state, cl.Key, cl.Value);
                if (followed > 0) _logger.Info("IptvMapper.Health: " + followed + " health record(s) followed renamed channels.");
                state.LastDiffSummary = HealthEmail.DiffSubject(run);
                _store.SaveState(state);

                string emailStatus;
                var anyChange = HealthEmail.HasChanges(run);
                if (s.Email.Enabled && (anyChange || s.Email.SendWhenNoChanges))
                {
                    var live = Settings; // display names are read at send time, so a rename in the settings applies at once
                    var r = await HealthEmail.SendAsync(s.Email, HealthEmail.DiffSubject(run), HealthEmail.BuildDiffBody(run, live), HealthEmail.BuildDiffHtml(run, live)).ConfigureAwait(false);
                    _logger.Info("IptvMapper.Health: diff email " + (r.Sent ? "sent" : "failed: " + r.Message));
                    emailStatus = r.Sent ? "sent" : ("failed: " + r.Message);
                }
                else
                {
                    emailStatus = s.Email.Enabled ? "not sent (no changes)" : "not sent (email disabled)";
                }

                _logger.Info("IptvMapper.Health: diff done (" + trigger + "): " + HealthEmail.DiffSubject(run));
                RecordCompletion("diff", trigger, true, "Done: lineup diff - " + HealthEmail.DiffSubject(run).Replace("IPTV lineup: ", "") + "; email " + emailStatus + ".", emailStatus);
                return run;
            }
            finally
            {
                lock (_progLock) { if (_prog != null && _prog.JobType == "diff") _prog = null; }
                _currentJob = null;
                _runLock.Release();
            }
        }

        // ---------------------------------------------------------------- progress + checkpoints (1.5.1)

        private readonly object _progLock = new object();
        private HealthProgress _prog;
        private ScanRunRecord _run;
        private readonly HashSet<string> _runDone = new HashSet<string>(StringComparer.Ordinal);
        private DateTime _lastCheckpointUtc = DateTime.MinValue;
        private CancellationTokenSource _jobCts;
        private static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(3);

        /// <summary>Live progress snapshot for the Health tab and the scheduled-task bar.</summary>
        public HealthProgress GetProgress()
        {
            var p = GetProgressRaw();
            ResolveProgressNames(p, Settings);
            return p;
        }

        /// <summary>Replaces the Emby tuner names in a progress snapshot with the providers' display names.</summary>
        public static void ResolveProgressNames(HealthProgress p, HealthSettings s)
        {
            if (p == null) return;
            foreach (var t in p.Tuners) t.TunerName = ProviderNames.Resolve(s, t.TunerHostId, t.TunerName);
            if (!string.IsNullOrEmpty(p.CurrentTunerHostId)) p.CurrentTunerName = ProviderNames.Resolve(s, p.CurrentTunerHostId, p.CurrentTunerName);
        }

        private HealthProgress GetProgressRaw()
        {
            lock (_progLock)
            {
                if (_prog != null && _prog.Running)
                {
                    return CloneProgress(_prog);
                }
            }

            var run = _store.LoadScanRun();
            if (run != null && ScanResumeRules.IsStale(run, DateTime.UtcNow)) run = null;
            if (run == null) return new HealthProgress();
            return BuildResumableProgress(run);
        }

        private static HealthProgress CloneProgress(HealthProgress p)
        {
            var c = new HealthProgress
            {
                JobType = p.JobType, Trigger = p.Trigger, RunId = p.RunId, StartedUtc = p.StartedUtc, Total = p.Total, Done = p.Done,
                CurrentTunerName = p.CurrentTunerName, CurrentTunerHostId = p.CurrentTunerHostId, PausedForPlayback = p.PausedForPlayback, PausedSinceUtc = p.PausedSinceUtc,
                Online = p.Online, Offline = p.Offline, Running = p.Running, Resumable = p.Resumable, Remaining = p.Remaining
            };
            foreach (var t in p.Tuners) c.Tuners.Add(new TunerProgress { TunerHostId = t.TunerHostId, TunerName = t.TunerName, Done = t.Done, Total = t.Total, Online = t.Online, Offline = t.Offline });
            return c;
        }

        private static HealthProgress BuildResumableProgress(ScanRunRecord run)
        {
            var p = new HealthProgress { JobType = "scan", Trigger = run.Trigger, RunId = run.RunId, StartedUtc = run.StartedUtc, Resumable = true, Running = false };
            var done = new HashSet<string>(run.DoneKeys ?? new List<string>(), StringComparer.Ordinal);
            foreach (var t in run.Targets ?? new List<ScanRunTarget>())
            {
                if (t == null) continue;
                var tp = p.Tuners.FirstOrDefault(x => x.TunerHostId == t.TunerHostId);
                if (tp == null) { tp = new TunerProgress { TunerHostId = t.TunerHostId, TunerName = t.TunerName }; p.Tuners.Add(tp); }
                tp.Total++;
                p.Total++;
                if (done.Contains(t.Key)) { tp.Done++; p.Done++; }
            }

            p.Remaining = p.Total - p.Done;
            return p;
        }

        /// <summary>Unfinished, non-stale scan record (null if none). Stale records are discarded.</summary>
        public ScanRunRecord GetUnfinishedScan()
        {
            var run = _store.LoadScanRun();
            if (run == null) return null;
            if (ScanResumeRules.IsStale(run, DateTime.UtcNow))
            {
                _logger.Info("IptvMapper.Health: unfinished scan from " + run.StartedUtc + " is older than 20 h - discarded.");
                _store.DeleteScanRun();
                return null;
            }

            return run;
        }

        public void DiscardUnfinishedScan()
        {
            _store.DeleteScanRun();
        }

        private void ReportTaskProgress(IProgress<double> progress)
        {
            if (progress == null) return;
            lock (_progLock)
            {
                if (_prog != null && _prog.Total > 0) progress.Report(Math.Min(100.0, 100.0 * _prog.Done / _prog.Total));
            }
        }

        /// <summary>Writes health-state.json and scan-run.json (atomic temp+rename). Throttled unless forced.</summary>
        private void Checkpoint(HealthState state, bool force)
        {
            lock (_progLock)
            {
                if (!force && DateTime.UtcNow - _lastCheckpointUtc < CheckpointInterval) return;
                _lastCheckpointUtc = DateTime.UtcNow;
                try
                {
                    if (state != null) { lock (state) _store.SaveState(state); }
                    if (_run != null)
                    {
                        _run.DoneKeys = _runDone.ToList();
                        _run.UpdatedUtc = DateTime.UtcNow.ToString("o");
                        _store.SaveScanRun(_run);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn("IptvMapper.Health: checkpoint failed: " + ex.GetType().Name);
                }
            }
        }

        /// <summary>Server shutdown: persist current progress of a running scan.</summary>
        public void CheckpointNow()
        {
            HealthState st = null;
            lock (_progLock) { st = _activeState; }
            Checkpoint(st, true);
        }

        private HealthState _activeState;
        private JobCompletion _lastCompleted;

        public JobCompletion LastCompleted { get { lock (_progLock) { return _lastCompleted; } } }

        public void RecordCompletion(string jobType, string trigger, bool ok, string message, string emailStatus)
        {
            lock (_progLock) { _lastCompleted = new JobCompletion { JobType = jobType, Trigger = trigger, Ok = ok, Message = message, EmailStatus = emailStatus, FinishedUtc = DateTime.UtcNow.ToString("o") }; }
        }
        // ---------------------------------------------------------------- health scan

        private class ScanTarget
        {
            public string Key;
            public string Name;
            public string Url;
            public string StreamId;
            public ISet<string> CurrentKeys;
        }

        private class TunerScanPlan
        {
            public TunerDescriptor Tuner;
            public TunerHealthSettings Settings;
            public List<ScanTarget> Targets = new List<ScanTarget>();
            public bool FetchFailed;
        }

        /// <summary>
        /// Runs (or resumes) the channel health scan. An unfinished scan saved in scan-run.json is resumed (remaining channels only,
        /// fresh M3U URLs) unless <paramref name="startOver"/> is true or it is older than 20 h.
        /// </summary>
        public async Task<string> RunScanAsync(string trigger, CancellationToken ct, IProgress<double> progress = null, bool startOver = false)
        {
            if (!PluginEnabled) { return "Health scan skipped - plugin disabled on the General tab."; }
            await _runLock.WaitAsync(ct).ConfigureAwait(false);
            _currentJob = "scan";
            var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_progLock) { _jobCts = linked; }
            var token = linked.Token;
            HealthState state = null;
            var completed = false;
            try
            {
                var s = Settings;
                var disabled = DisabledManagementIds();
                state = _store.LoadState();
                lock (_progLock) { _activeState = state; }

                var run = GetUnfinishedScan();
                if (run == null && (string.Equals(trigger, "resume", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(trigger, "scheduled", StringComparison.OrdinalIgnoreCase) && HealthSchedulerTask.RanToday(_store.LoadState().LastScanRunLocal, DateTime.Now.ToString("yyyy-MM-dd")))))
                {
                    // Another caller already finished/resumed it while we waited for the run lock.
                    return "No unfinished health scan to resume.";
                }
                if (run != null && startOver)
                {
                    _store.DeleteScanRun();
                    run = null;
                }

                var resumed = run != null;
                if (!resumed)
                {
                    run = new ScanRunRecord { RunId = Guid.NewGuid().ToString("N"), Trigger = trigger, StartedUtc = DateTime.UtcNow.ToString("o") };
                }

                lock (_progLock)
                {
                    _run = run;
                    _runDone.Clear();
                    foreach (var k in run.DoneKeys ?? new List<string>()) _runDone.Add(k);
                    _prog = new HealthProgress { JobType = "scan", Trigger = resumed ? (run.Trigger + ", resumed") : trigger, RunId = run.RunId, StartedUtc = run.StartedUtc, Running = true };
                }

                if (resumed) _logger.Info("IptvMapper.Health: resuming unfinished health scan (" + run.Trigger + ", started " + run.StartedUtc + ") - " + ScanResumeRules.Remaining(run) + " channels left.");

                // Build the plan from fresh M3U lists.
                var plans = new List<TunerScanPlan>();
                foreach (var t in GetTuners())
                {
                    var ts = HealthDefaults.ForTuner(s, t.Id);
                    if (!ts.Enabled) continue;
                    await WaitForIdleAsync(s, token, progress, "health scan").ConfigureAwait(false);
                    var plan = new TunerScanPlan { Tuner = t, Settings = ts };
                    var (channels, error) = await FetchM3uAsync(t, token).ConfigureAwait(false);
                    if (channels == null)
                    {
                        _logger.Warn("IptvMapper.Health: scan skipped tuner " + t.Id.Substring(0, 8) + ": " + error);
                        plan.FetchFailed = true;
                        plans.Add(plan);
                        continue;
                    }

                    var keys = ChannelKeys.UniqueKeys(t.Id, channels);
                    var currentKeys = new HashSet<string>(keys, StringComparer.Ordinal);
                    var disabledKeys = DisabledKeysForTuner(t.Id, disabled);
                    var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < channels.Count; i++)
                    {
                        var c = channels[i];
                        if (!seenKeys.Add(keys[i])) continue; // duplicate entries collapse into one channel
                        if (disabledKeys.Contains(keys[i])) continue; // disabled in Emby channel management: skipped
                        plan.Targets.Add(new ScanTarget { Key = keys[i], Name = c.Name, Url = c.StreamUrl, StreamId = StreamIds.FromUrl(c.StreamUrl), CurrentKeys = currentKeys });
                    }

                    plans.Add(plan);
                }

                lock (_progLock)
                {
                    if (!resumed)
                    {
                        foreach (var p in plans.Where(p => !p.FetchFailed))
                        {
                            foreach (var tg in p.Targets)
                            {
                                run.Targets.Add(new ScanRunTarget { Key = tg.Key, Name = tg.Name, TunerHostId = p.Tuner.Id, TunerName = p.Tuner.Name });
                            }
                        }
                    }

                    // Targets of this run (stored key list) - on resume, drop fresh channels that were not part of the run,
                    // and drop channels already done in this run.
                    var runKeys = new HashSet<string>(run.Targets.Select(x => x.Key), StringComparer.Ordinal);
                    var freshKeys = new HashSet<string>(plans.SelectMany(p => p.Targets).Select(x => x.Key), StringComparer.Ordinal);
                    foreach (var p in plans)
                    {
                        p.Targets = p.Targets.Where(x => runKeys.Contains(x.Key) && !_runDone.Contains(x.Key)).ToList();
                    }

                    // Run targets whose tuner M3U could not be fetched stay pending (retried on the next resume).
                    var failedTuners = new HashSet<string>(plans.Where(p => p.FetchFailed).Select(p => p.Tuner.Id), StringComparer.Ordinal);
                    var missing = run.Targets.Where(x => !_runDone.Contains(x.Key) && !freshKeys.Contains(x.Key) && !failedTuners.Contains(x.TunerHostId)).ToList();
                    if (missing.Count > 0)
                    {
                        _logger.Info("IptvMapper.Health: " + missing.Count + " channel(s) of the unfinished scan are no longer in the M3U - skipped.");
                        foreach (var m in missing) _runDone.Add(m.Key);
                    }

                    _prog.Total = run.Targets.Count;
                    _prog.Done = run.Targets.Count(x => _runDone.Contains(x.Key));
                    foreach (var rt in run.Targets)
                    {
                        var tp = _prog.Tuners.FirstOrDefault(x => x.TunerHostId == rt.TunerHostId);
                        if (tp == null) { tp = new TunerProgress { TunerHostId = rt.TunerHostId, TunerName = rt.TunerName }; _prog.Tuners.Add(tp); }
                        tp.Total++;
                        if (_runDone.Contains(rt.Key)) tp.Done++;
                    }
                }

                Checkpoint(state, true);
                ReportTaskProgress(progress);

                foreach (var p in plans)
                {
                    if (p.FetchFailed || p.Targets.Count == 0) continue;
                    await WaitForIdleAsync(s, token, progress, "health scan").ConfigureAwait(false);
                    await ScanTunerAsync(p.Tuner, p.Settings, p.Targets, s, state, token, progress).ConfigureAwait(false);
                }

                var pending = 0;
                var failedIds = new HashSet<string>(plans.Where(p => p.FetchFailed).Select(p => p.Tuner.Id), StringComparer.Ordinal);
                lock (_progLock)
                {
                    pending = run.Targets.Count(x => !_runDone.Contains(x.Key) && failedIds.Contains(x.TunerHostId));
                }

                if (pending > 0)
                {
                    state.LastScanSummary = "Health scan (" + run.Trigger + ") paused: M3U fetch failed for a tuner, " + pending + " channels left (will resume)";
                    Checkpoint(state, true);
                    _logger.Info("IptvMapper.Health: " + state.LastScanSummary);
                    return state.LastScanSummary;
                }

                completed = true;
                state.LastScanSummary = "Health scan (" + run.Trigger + (resumed ? ", resumed" : "") + ") finished " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (string.Equals(run.Trigger, "scheduled", StringComparison.OrdinalIgnoreCase))
                {
                    // The scheduled scan counts as done for the day only when it completes.
                    state.LastScanRunLocal = DateTime.Now.ToString("o");
                }

                lock (_progLock) { _run = null; }
                _store.DeleteScanRun();
                _store.SaveState(state);
                _logger.Info("IptvMapper.Health: " + state.LastScanSummary);
                RecordCompletion("scan", trigger, true, "Done: " + state.LastScanSummary + ".", null);
                return state.LastScanSummary;
            }
            catch (OperationCanceledException)
            {
                if (state != null)
                {
                    state.LastScanSummary = "Health scan interrupted " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " - progress saved, will resume";
                }

                _logger.Info("IptvMapper.Health: health scan cancelled - checkpoint saved.");
                throw;
            }
            finally
            {
                if (!completed) Checkpoint(state, true);
                lock (_progLock)
                {
                    _prog = null;
                    _run = null;
                    _activeState = null;
                    _jobCts = null;
                }

                linked.Dispose();
                _currentJob = null;
                _runLock.Release();
            }
        }

        private static DateTime RunStartedLocal(ScanRunRecord run)
        {
            DateTime d;
            if (run != null && DateTime.TryParse(run.StartedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out d)) return d.ToLocalTime();
            return DateTime.Now;
        }

        /// <summary>Cancels the running job (its progress is checkpointed).</summary>
        public void CancelRunningJob()
        {
            lock (_progLock) { try { _jobCts?.Cancel(); } catch { } }
        }

        /// <summary>Startup: resume a saved unfinished scan if the plugin is enabled (waits for idle inside the scan).</summary>
        public async Task ResumeUnfinishedScanIfAnyAsync(string why)
        {
            if (!PluginEnabled) return;
            var run = GetUnfinishedScan();
            if (run == null || _currentJob != null) return;
            _logger.Info("IptvMapper.Health: " + why + " - unfinished health scan found (" + ScanResumeRules.Remaining(run) + " channels left), resuming.");
            await RunScanAsync("resume", CancellationToken.None).ConfigureAwait(false);
        }
        /// <summary>Stable keys of channels disabled in Emby channel management, derived from Emby's tuner channel cache.</summary>
        private HashSet<string> DisabledKeysForTuner(string tunerId, HashSet<string> disabledManagementIds)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (disabledManagementIds.Count == 0) return result;
            foreach (var e in ReadTunerCache(tunerId))
            {
                if (e == null || string.IsNullOrEmpty(e.Id)) continue;
                if (disabledManagementIds.Contains(tunerId + "_" + e.Id) || disabledManagementIds.Contains(e.Id))
                {
                    var tvg = !string.IsNullOrWhiteSpace(e.TvgId) ? e.TvgId.Trim() : (!string.IsNullOrWhiteSpace(e.TunerChannelId) ? e.TunerChannelId.Trim() : null);
                    result.Add(ChannelKeys.Build(tunerId, tvg, e.Name));
                }
            }

            return result;
        }

        private List<Api.TunerCacheEntry> ReadTunerCache(string tunerId)
        {
            var path = System.IO.Path.Combine(_config.ApplicationPaths.DataPath, "livetv", "tuner_" + tunerId + "_channels");
            if (!System.IO.File.Exists(path)) return new List<Api.TunerCacheEntry>();
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<List<Api.TunerCacheEntry>>(System.IO.File.ReadAllText(path)) ?? new List<Api.TunerCacheEntry>();
            }
            catch
            {
                return new List<Api.TunerCacheEntry>();
            }
        }
        private async Task ScanTunerAsync(TunerDescriptor t, TunerHealthSettings ts, List<ScanTarget> targets, HealthSettings s, HealthState state, CancellationToken ct, IProgress<double> progress)
        {
            var slots = Math.Max(1, ts.Slots);
            var queue = new Queue<ScanTarget>(targets);
            var qLock = new object();
            var spacing = TimeSpan.FromSeconds(Math.Max(0, ts.GapSeconds));
            var lastStart = DateTime.MinValue;
            var startLock = new SemaphoreSlim(1, 1);

            var workers = Enumerable.Range(0, slots).Select(async _ =>
            {
                while (true)
                {
                    ScanTarget target;
                    lock (qLock)
                    {
                        if (queue.Count == 0) return;
                        target = queue.Dequeue();
                    }

                    lock (_progLock) { if (_prog != null) { _prog.CurrentTunerName = t.Name; _prog.CurrentTunerHostId = t.Id; } }

                    // pause while playback is active
                    await WaitForIdleAsync(s, ct, progress, "health scan").ConfigureAwait(false);

                    // spacing between probe starts across all slots of this tuner
                    await startLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        var wait = spacing - (DateTime.UtcNow - lastStart);
                        if (lastStart != DateTime.MinValue && wait > TimeSpan.Zero)
                        {
                            await Task.Delay(wait, ct).ConfigureAwait(false);
                        }

                        lastStart = DateTime.UtcNow;
                    }
                    finally
                    {
                        startLock.Release();
                    }

                    var opt = new ProbeOptions
                    {
                        TimeoutSeconds = ts.TimeoutSeconds,
                        UserAgent = t.UserAgent,
                        Referer = t.Referer,
                        UseFfprobeFallback = s.FfprobeFallback,
                        FfprobePath = System.IO.Path.Combine(_config.ApplicationPaths.ProgramSystemPath, "ffprobe.exe")
                    };
                    ProbeResult pr;
                    try
                    {
                        pr = await _prober.ProbeAsync(target.Url, opt, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        pr = new ProbeResult { Verdict = ProbeVerdict.Offline, Reason = "probe error: " + ex.GetType().Name };
                    }

                    ApplyResult(state, t, target, pr, ts.FailureThreshold, s);
                    lock (_progLock)
                    {
                        if (_run != null) _runDone.Add(target.Key);
                        if (_prog != null)
                        {
                            var offline = pr.Verdict == ProbeVerdict.Offline;
                            _prog.Done++;
                            if (offline) _prog.Offline++; else if (pr.Verdict == ProbeVerdict.Online) _prog.Online++;
                            var tp = _prog.Tuners.FirstOrDefault(x => x.TunerHostId == t.Id);
                            if (tp != null)
                            {
                                tp.Done++;
                                if (offline) tp.Offline++; else if (pr.Verdict == ProbeVerdict.Online) tp.Online++;
                            }
                        }
                    }

                    Checkpoint(state, false);
                    ReportTaskProgress(progress);
                }
            }).ToArray();

            await Task.WhenAll(workers).ConfigureAwait(false);
        }

        private void ApplyResult(HealthState state, TunerDescriptor t, ScanTarget target, ProbeResult pr, int threshold, HealthSettings s)
        {
            ChannelHealthRecord rec;
            lock (state)
            {
                // 1.5.4: a renamed channel (new key, same stream id) keeps its record instead of starting a fresh one.
                rec = HealthLinking.FindRecordForTarget(state.Channels, t.Id, target.Key, target.StreamId, target.CurrentKeys);
                if (rec == null)
                {
                    rec = new ChannelHealthRecord { Key = target.Key };
                    state.Channels.Add(rec);
                }
                else if (rec.Key != target.Key)
                {
                    _logger.Info("IptvMapper.Health: health record followed a renamed channel (same stream id).");
                    rec.Key = target.Key;
                }

                if (!string.IsNullOrEmpty(target.StreamId)) rec.StreamId = target.StreamId;

                rec.TunerHostId = t.Id;
                rec.TunerName = t.Name;
                rec.ChannelName = target.Name;
                rec.LastCheckUtc = DateTime.UtcNow.ToString("o");
                rec.LastTtfbMs = pr.TtfbMs;
                var outcome = FailureRules.Apply(rec.ConsecutiveFails, rec.Offline, pr.Verdict, threshold);
                rec.ConsecutiveFails = outcome.ConsecutiveFails;
                rec.Offline = outcome.Offline;
                rec.Reason = pr.Reason;
                rec.Status = rec.Offline ? "Offline" : (pr.Verdict == ProbeVerdict.Online ? "Online" : (rec.ConsecutiveFails > 0 ? "Failing" : "Unknown"));
            }

            try
            {
                SyncItemTags(rec, s);
            }
            catch (Exception ex)
            {
                _logger.Error("IptvMapper.Health: tag sync failed for " + target.Key + ": " + ex.GetType().Name);
            }
        }

        // ---------------------------------------------------------------- library items / tags

        private Dictionary<string, LiveTvChannel> LibraryChannelsByExternalId()
        {
            var dict = new Dictionary<string, LiveTvChannel>(StringComparer.OrdinalIgnoreCase);
            var items = _library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { typeof(LiveTvChannel).Name }, Recursive = true });
            foreach (var item in items.OfType<LiveTvChannel>())
            {
                if (!string.IsNullOrEmpty(item.ExternalId) && !dict.ContainsKey(item.ExternalId)) dict[item.ExternalId] = item;
            }

            return dict;
        }

        /// <summary>Maps stable keys to library LiveTvChannel items using Emby's tuner channel cache (which has tvg-id, name and the ExternalId).</summary>
        public Dictionary<string, LiveTvChannel> LibraryChannelsByKey()
        {
            var result = new Dictionary<string, LiveTvChannel>(StringComparer.Ordinal);
            var byExt = LibraryChannelsByExternalId();
            foreach (var t in GetTuners())
            {
                var path = System.IO.Path.Combine(_config.ApplicationPaths.DataPath, "livetv", "tuner_" + t.Id + "_channels");
                if (!System.IO.File.Exists(path)) continue;
                List<Api.TunerCacheEntry> entries;
                try
                {
                    entries = System.Text.Json.JsonSerializer.Deserialize<List<Api.TunerCacheEntry>>(System.IO.File.ReadAllText(path)) ?? new List<Api.TunerCacheEntry>();
                }
                catch { continue; }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var e in entries)
                {
                    if (e == null || string.IsNullOrEmpty(e.Id) || !seen.Add(e.Id)) continue;
                    var tvg = !string.IsNullOrWhiteSpace(e.TvgId) ? e.TvgId.Trim() : (!string.IsNullOrWhiteSpace(e.TunerChannelId) ? e.TunerChannelId.Trim() : null);
                    var key = ChannelKeys.Build(t.Id, tvg, e.Name);
                    if (counts.TryGetValue(key, out var n)) { n++; counts[key] = n; key = key + "#" + n; } else counts[key] = 1;
                    if (byExt.TryGetValue(e.Id, out var item) && !result.ContainsKey(key)) result[key] = item;
                }
            }

            return result;
        }

        private void SyncItemTags(ChannelHealthRecord rec, HealthSettings s)
        {
            var map = LibraryChannelsByKey();
            if (!map.TryGetValue(rec.Key, out var item)) return;
            ApplyToItem(item, rec, s);
        }

        /// <summary>Makes the item's Offline tag (and optional name marker) match the health record. Returns true if the item was saved.</summary>
        public bool ApplyToItem(LiveTvChannel item, ChannelHealthRecord rec, HealthSettings s)
        {
            var changed = false;
            var tags = (item.Tags ?? Array.Empty<string>()).ToList();
            var desired = HealthTagRules.WithOffline(tags, rec.Offline);
            var locked = (item.LockedFields ?? Array.Empty<MetadataFields>()).ToList();
            if (!HealthTagRules.SameTags(tags, desired))
            {
                item.SetTags(desired);
                changed = true;
            }

            bool mapperTags, mapperName;
            MapperOwnedLocks(rec.Key, out mapperTags, out mapperName);

            // ---- Tags lock (keeps the Offline tag and the mapper's group through refreshes)
            var tagsLocked = locked.Contains(MetadataFields.Tags);
            if (HealthLockRules.ShouldAddTagsLock(rec.Offline, tagsLocked))
            {
                locked.Add(MetadataFields.Tags);
                rec.HealthAddedTagsLock = true;
                changed = true;
            }
            else if (HealthLockRules.ShouldReleaseTagsLock(rec.Offline, tagsLocked, rec.HealthAddedTagsLock, mapperTags))
            {
                locked.Remove(MetadataFields.Tags);
                rec.HealthAddedTagsLock = false;
                changed = true;
            }
            else if (!rec.Offline && rec.HealthAddedTagsLock)
            {
                // Online, but the mapper owns the Tags lock (custom group) or it is already gone: forget Health's claim.
                rec.HealthAddedTagsLock = false;
            }

            // ---- optional name marker + Name lock
            var markerWanted = s.AppendOfflineMarker && rec.Offline;
            if (s.AppendOfflineMarker)
            {
                var newName = NameMarker.Apply(item.Name, s.OfflineMarker, rec.Offline);
                if (!string.Equals(newName, item.Name, StringComparison.Ordinal))
                {
                    if (rec.Offline) rec.BaseName = NameMarker.Strip(item.Name, s.OfflineMarker);
                    item.Name = newName;
                    changed = true;
                }

                rec.MarkerApplied = rec.Offline;
            }
            else if (rec.MarkerApplied)
            {
                var stripped = NameMarker.Strip(item.Name, s.OfflineMarker);
                if (!string.Equals(stripped, item.Name, StringComparison.Ordinal))
                {
                    item.Name = stripped;
                    changed = true;
                }

                rec.MarkerApplied = false;
            }

            var nameLocked = locked.Contains(MetadataFields.Name);
            if (HealthLockRules.ShouldAddNameLock(markerWanted, nameLocked))
            {
                locked.Add(MetadataFields.Name);
                rec.HealthAddedNameLock = true;
                changed = true;
            }
            else if (HealthLockRules.ShouldReleaseNameLock(markerWanted, nameLocked, rec.HealthAddedNameLock, mapperName))
            {
                locked.Remove(MetadataFields.Name);
                rec.HealthAddedNameLock = false;
                changed = true;
            }
            else if (!markerWanted && rec.HealthAddedNameLock)
            {
                rec.HealthAddedNameLock = false;
            }

            if (changed)
            {
                item.LockedFields = locked.ToArray();
                _library.UpdateItem(item, item.GetParent(), ItemUpdateType.MetadataEdit);
            }

            return changed;
        }


        /// <summary>Whether the mapper's stored overrides hold a custom group (Tags lock) or a name (Name lock) for this channel key.</summary>
        private void MapperOwnedLocks(string key, out bool tags, out bool name)
        {
            tags = false;
            name = false;
            try
            {
                var overrides = Plugin.Instance?.Configuration?.Overrides;
                if (overrides == null || string.IsNullOrEmpty(key)) return;
                foreach (var o in overrides)
                {
                    if (o == null || !string.Equals(o.Key, key, StringComparison.Ordinal)) continue;
                    if (o.Group != null) tags = true;
                    if (o.Name != null) name = true;
                }
            }
            catch { }
        }

        /// <summary>Re-applies Offline tags after guide/tuner refreshes or when channels are re-created.</summary>
        public void ReapplyAll()
        {
            if (!PluginEnabled) return;
            var s = Settings;
            var state = _store.LoadState();
            if (state.Channels.Count == 0) return;
            Dictionary<string, LiveTvChannel> map;
            try { map = LibraryChannelsByKey(); } catch { return; }
            var n = 0;
            foreach (var rec in state.Channels)
            {
                if (!map.TryGetValue(rec.Key, out var item)) continue;
                try
                {
                    if (ApplyToItem(item, rec, s)) n++;
                }
                catch (Exception ex)
                {
                    _logger.Debug("IptvMapper.Health: reapply failed for " + rec.Key + ": " + ex.GetType().Name);
                }
            }

            _store.SaveState(state);
            if (n > 0)
            {
                _logger.Info("IptvMapper.Health: re-applied health tags/markers on " + n + " channel(s).");
            }
        }
    }
}
