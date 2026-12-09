using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>Shared engine instance so the API services, scheduled task and entry point use the same run lock.</summary>
    public static class HealthRuntime
    {
        private static readonly object Lock = new object();
        private static HealthEngine _engine;

        public static HealthEngine Get(MediaBrowser.Controller.Configuration.IServerConfigurationManager config, ILibraryManager library, ISessionManager sessions, ILogManager logs)
        {
            lock (Lock)
            {
                if (_engine == null)
                {
                    _engine = new HealthEngine(config, library, sessions, logs);
                }

                return _engine;
            }
        }
    }

    /// <summary>Checks every 15 minutes whether the configured daily diff / health scan time has passed today.</summary>
    public class HealthSchedulerTask : IScheduledTask
    {
        private readonly HealthEngine _engine;
        private readonly ILogger _logger;

        public HealthSchedulerTask(MediaBrowser.Controller.Configuration.IServerConfigurationManager config, ILibraryManager library, ISessionManager sessions, ILogManager logManager)
        {
            _engine = HealthRuntime.Get(config, library, sessions, logManager);
            _logger = logManager.GetLogger("IptvMapper.Health");
        }

        public string Name => "IPTV Channel Health: scheduled diff and scan";
        public string Key => "ClawIptvMapperHealthScheduler";
        public string Description => "Runs the daily M3U lineup diff and the channel health scan at the times set on the IPTV Channel Mapper > Health tab.";
        public string Category => "IPTV Channel Mapper";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo { Type = "IntervalTrigger", IntervalTicks = TimeSpan.FromMinutes(15).Ticks }
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var s = _engine.Settings;
            if (!_engine.PluginEnabled)
            {
                return; // General tab: plugin disabled -> no Health schedules
            }
            var now = DateTime.Now;
            var state = _engine.Store.LoadState();
            var today = now.ToString("yyyy-MM-dd");

            if (s.DiffEnabled && Due(now, s.DiffTime) && !RanToday(state.LastDiffRunLocal, today))
            {
                state.LastDiffRunLocal = now.ToString("o");
                _engine.Store.SaveState(state);
                try { await _engine.RunDiffAsync("scheduled", cancellationToken, progress).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _logger.Error("IptvMapper.Health: scheduled diff failed: " + ex.GetType().Name); }
            }

            state = _engine.Store.LoadState();
            if (s.ScanEnabled && Due(now, s.ScanTime) && !RanToday(state.LastScanRunLocal, today))
            {
                if (s.OnlyWhenIdle && !_engine.IsIdle())
                {
                    _logger.Info("IptvMapper.Health: scheduled health scan waiting - playback active.");
                    return; // try again on the next 15-minute tick
                }

                state.LastScanRunLocal = now.ToString("o");
                _engine.Store.SaveState(state);
                try { await _engine.RunScanAsync("scheduled", cancellationToken, progress).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _logger.Error("IptvMapper.Health: scheduled scan failed: " + ex.GetType().Name); }
            }
        }

        public static bool Due(DateTime now, string hhmm)
        {
            if (!HealthDefaults.IsTime(hhmm)) return false;
            return now.TimeOfDay >= HealthDefaults.ParseTime(hhmm);
        }

        public static bool RanToday(string lastLocalIso, string today)
        {
            if (string.IsNullOrEmpty(lastLocalIso)) return false;
            return DateTime.TryParse(lastLocalIso, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) && d.ToString("yyyy-MM-dd") == today;
        }
    }

    /// <summary>Tracks playback for idle pausing and re-applies Offline tags when Live TV channel items change or are re-created.</summary>
    public class HealthEntryPoint : IServerEntryPoint
    {
        private readonly HealthEngine _engine;
        private readonly ILibraryManager _library;
        private readonly ISessionManager _sessions;
        private readonly ILogger _logger;
        private Timer _reapplyTimer;
        private readonly object _timerLock = new object();

        public HealthEntryPoint(MediaBrowser.Controller.Configuration.IServerConfigurationManager config, ILibraryManager library, ISessionManager sessions, ILogManager logManager)
        {
            _engine = HealthRuntime.Get(config, library, sessions, logManager);
            _library = library;
            _sessions = sessions;
            _logger = logManager.GetLogger("IptvMapper.Health");
        }

        public void Run()
        {
            _sessions.PlaybackStart += OnPlaybackStart;
            _sessions.PlaybackStopped += OnPlaybackStopped;
            _library.ItemAdded += OnItemChanged;
            _library.ItemUpdated += OnItemChanged;
        }

        private void OnPlaybackStart(object sender, MediaBrowser.Controller.Library.PlaybackProgressEventArgs e) { _engine.NotifyPlaybackStart(); }
        private void OnPlaybackStopped(object sender, MediaBrowser.Controller.Library.PlaybackStopEventArgs e) { _engine.NotifyPlaybackStopped(); }

        private void OnItemChanged(object sender, ItemChangeEventArgs e)
        {
            if (e?.Item == null || !(e.Item is LiveTvChannel)) return;
            lock (_timerLock)
            {
                // Debounce: a refresh touches many channels; re-apply once, 60 s after the last change.
                _reapplyTimer?.Dispose();
                _reapplyTimer = new Timer(_ =>
                {
                    try { _engine.ReapplyAll(); }
                    catch (Exception ex) { _logger.Debug("IptvMapper.Health: reapply error " + ex.GetType().Name); }
                }, null, TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan);
            }
        }

        public void Dispose()
        {
            _sessions.PlaybackStart -= OnPlaybackStart;
            _sessions.PlaybackStopped -= OnPlaybackStopped;
            _library.ItemAdded -= OnItemChanged;
            _library.ItemUpdated -= OnItemChanged;
            lock (_timerLock) { _reapplyTimer?.Dispose(); }
        }
    }
}
