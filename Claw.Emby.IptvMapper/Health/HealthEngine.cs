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
                }

                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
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
            try
            {
                var s = Settings;
                var run = new DiffRun { Id = DateTime.UtcNow.Ticks.ToString(), DateUtc = DateTime.UtcNow.ToString("o"), Trigger = trigger };
                foreach (var t in GetTuners())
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
                    td = LineupDiff.Compare(t.Id, t.Name, previous, current);
                    run.Tuners.Add(td);
                    _store.SaveSnapshot(new TunerSnapshot { TunerHostId = t.Id, TunerName = t.Name, SavedUtc = DateTime.UtcNow.ToString("o"), Channels = current });
                }

                _store.AddHistory(run);
                var state = _store.LoadState();
                state.LastDiffSummary = HealthEmail.DiffSubject(run);
                _store.SaveState(state);

                var anyChange = run.Tuners.Any(t => t.Added.Count > 0 || t.Removed.Count > 0 || t.FetchFailed);
                if (s.Email.Enabled && (anyChange || s.Email.SendWhenNoChanges))
                {
                    var r = await HealthEmail.SendAsync(s.Email, HealthEmail.DiffSubject(run), HealthEmail.BuildDiffBody(run)).ConfigureAwait(false);
                    _logger.Info("IptvMapper.Health: diff email " + (r.Sent ? "sent" : "failed: " + r.Message));
                }

                _logger.Info("IptvMapper.Health: diff done (" + trigger + "): " + HealthEmail.DiffSubject(run));
                return run;
            }
            finally
            {
                _currentJob = null;
                _runLock.Release();
            }
        }

        // ---------------------------------------------------------------- health scan

        private class ScanTarget
        {
            public string Key;
            public string Name;
            public string Url;
        }

        public async Task<string> RunScanAsync(string trigger, CancellationToken ct, IProgress<double> progress = null)
        {
            if (!PluginEnabled) { return "Health scan skipped - plugin disabled on the General tab."; }
            await _runLock.WaitAsync(ct).ConfigureAwait(false);
            _currentJob = "scan";
            try
            {
                var s = Settings;
                var disabled = DisabledManagementIds();
                var state = _store.LoadState();
                var totals = new Dictionary<string, int>();
                var tuners = GetTuners();
                var done = 0;
                var totalAll = 0;

                foreach (var t in tuners)
                {
                    var ts = HealthDefaults.ForTuner(s, t.Id);
                    if (!ts.Enabled) continue;
                    await WaitForIdleAsync(s, ct, progress, "health scan").ConfigureAwait(false);
                    var (channels, error) = await FetchM3uAsync(t, ct).ConfigureAwait(false);
                    if (channels == null)
                    {
                        _logger.Warn("IptvMapper.Health: scan skipped tuner " + t.Id.Substring(0, 8) + ": " + error);
                        continue;
                    }

                    var keys = ChannelKeys.UniqueKeys(t.Id, channels);
                    var disabledKeys = DisabledKeysForTuner(t.Id, disabled);
                    var targets = new List<ScanTarget>();
                    var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < channels.Count; i++)
                    {
                        var c = channels[i];
                        if (!seenKeys.Add(keys[i])) continue; // duplicate entries collapse into one channel
                        if (disabledKeys.Contains(keys[i])) continue; // disabled in Emby channel management: skipped
                        targets.Add(new ScanTarget { Key = keys[i], Name = c.Name, Url = c.StreamUrl });
                    }

                    totalAll += targets.Count;
                    await ScanTunerAsync(t, ts, targets, s, state, ct, progress, () => { done++; if (totalAll > 0) progress?.Report(100.0 * done / Math.Max(totalAll, done)); }).ConfigureAwait(false);
                }

                state.LastScanSummary = "Health scan (" + trigger + ") finished " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                _store.SaveState(state);
                _logger.Info("IptvMapper.Health: " + state.LastScanSummary);
                return state.LastScanSummary;
            }
            finally
            {
                _currentJob = null;
                _runLock.Release();
            }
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
        private async Task ScanTunerAsync(TunerDescriptor t, TunerHealthSettings ts, List<ScanTarget> targets, HealthSettings s, HealthState state, CancellationToken ct, IProgress<double> progress, Action onOne)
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
                    onOne();
                }
            }).ToArray();

            await Task.WhenAll(workers).ConfigureAwait(false);
        }

        private void ApplyResult(HealthState state, TunerDescriptor t, ScanTarget target, ProbeResult pr, int threshold, HealthSettings s)
        {
            ChannelHealthRecord rec;
            lock (state)
            {
                rec = state.Channels.FirstOrDefault(c => c.Key == target.Key);
                if (rec == null)
                {
                    rec = new ChannelHealthRecord { Key = target.Key };
                    state.Channels.Add(rec);
                }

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
