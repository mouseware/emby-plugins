using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;
using Claw.Emby.IptvMapper.Health;

namespace Claw.Emby.IptvMapper.Api
{
    [Route("/IptvMapper/Health", "GET", Summary = "IPTV Channel Mapper: Channel Health status, settings, results and diff history")]
    [Authenticated(Roles = "Admin")]
    public class GetIptvHealth : IReturn<HealthDto> { }

    [Route("/IptvMapper/Health/Settings", "POST", Summary = "IPTV Channel Mapper: save Channel Health settings")]
    [Authenticated(Roles = "Admin")]
    public class SaveIptvHealthSettings : IReturn<HealthDto>
    {
        // Emby binds the JSON body to this DTO itself (and the raw InputStream can then be empty), so every field is
        // nullable: null = not in the body = keep the stored value. The flat Email* names are what the page posts.
        public bool? DiffEnabled { get; set; }
        public string DiffTime { get; set; }
        public bool? ScanEnabled { get; set; }
        public string ScanTime { get; set; }
        public bool? OnlyWhenIdle { get; set; }
        public bool? AppendOfflineMarker { get; set; }
        public string OfflineMarker { get; set; }
        public bool? FfprobeFallback { get; set; }
        public bool? EmailEnabled { get; set; }
        public bool? SendWhenNoChanges { get; set; }
        public string SmtpHost { get; set; }
        public int? SmtpPort { get; set; }
        public bool? StartTls { get; set; }
        public string SmtpUsername { get; set; }
        public string SmtpPassword { get; set; }
        public string EmailFrom { get; set; }
        public string EmailTo { get; set; }
        public List<TunerHealthSettings> Tuners { get; set; }
    }

    [Route("/IptvMapper/Health/RunDiff", "POST", Summary = "IPTV Channel Mapper: run the M3U lineup diff now")]
    [Authenticated(Roles = "Admin")]
    public class RunIptvDiff : IReturn<HealthActionResult> { }

    [Route("/IptvMapper/Health/RunScan", "POST", Summary = "IPTV Channel Mapper: run the channel health scan now")]
    [Authenticated(Roles = "Admin")]
    public class RunIptvScan : IReturn<HealthActionResult> { public bool StartOver { get; set; } }

    [Route("/IptvMapper/Health/Progress", "GET", Summary = "IPTV Channel Mapper: live progress of the running health scan / lineup diff")]
    [Authenticated(Roles = "Admin")]
    public class GetIptvHealthProgress : IReturn<HealthProgressDto> { }

    public class HealthProgressDto
    {
        public HealthProgress Progress { get; set; }
        public string CurrentJob { get; set; }
        public bool Idle { get; set; }
        public List<ChannelHealthRecord> Results { get; set; } = new List<ChannelHealthRecord>();
        public string LastScanSummary { get; set; }
        public string LastDiffSummary { get; set; }
        public List<DiffRun> History { get; set; } = new List<DiffRun>();
        public JobCompletion LastCompleted { get; set; }
    }

    [Route("/IptvMapper/Health/TestEmail", "POST", Summary = "IPTV Channel Mapper: send a test email with the saved email settings")]
    [Authenticated(Roles = "Admin")]
    public class SendIptvTestEmail : IReturn<HealthActionResult> { }

    public class HealthActionResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; }
    }

    public class TunerInfoDto
    {
        public string TunerHostId { get; set; }
        public string Name { get; set; }
        public string SourceHost { get; set; }
        public bool Enabled { get; set; }
        public int Slots { get; set; }
        public int GapSeconds { get; set; }
        public int TimeoutSeconds { get; set; }
        public int FailureThreshold { get; set; }
    }

    /// <summary>Settings as sent to the page: password is never included.</summary>
    public class HealthSettingsDto
    {
        public bool DiffEnabled { get; set; }
        public string DiffTime { get; set; }
        public bool ScanEnabled { get; set; }
        public string ScanTime { get; set; }
        public bool OnlyWhenIdle { get; set; }
        public bool AppendOfflineMarker { get; set; }
        public string OfflineMarker { get; set; }
        public bool FfprobeFallback { get; set; }
        public bool EmailEnabled { get; set; }
        public bool SendWhenNoChanges { get; set; }
        public string SmtpHost { get; set; }
        public int SmtpPort { get; set; }
        public bool StartTls { get; set; }
        public string SmtpUsername { get; set; }
        public bool HasSmtpPassword { get; set; }
        public string EmailFrom { get; set; }
        public string EmailTo { get; set; }
    }

    public class HealthDto
    {
        public HealthSettingsDto Settings { get; set; }
        public List<TunerInfoDto> Tuners { get; set; } = new List<TunerInfoDto>();
        public List<ChannelHealthRecord> Results { get; set; } = new List<ChannelHealthRecord>();
        public List<DiffRun> History { get; set; } = new List<DiffRun>();
        public string LastDiffSummary { get; set; }
        public string LastScanSummary { get; set; }
        public string CurrentJob { get; set; }
        public HealthProgress Progress { get; set; }
        public bool Idle { get; set; }
    }

    /// <summary>Posted settings. SmtpPassword: null/absent = keep stored password; "" = clear.</summary>

    public class IptvMapperHealthService : IService, IRequiresRequest
    {
        private readonly HealthEngine _engine;
        private readonly ILogger _logger;

        public IptvMapperHealthService(IServerConfigurationManager config, ILibraryManager library, ISessionManager sessions, ILogManager logManager)
        {
            _engine = HealthRuntime.Get(config, library, sessions, logManager);
            _logger = logManager.GetLogger("IptvMapper.Health");
        }

        public IRequest Request { get; set; }

        public object Get(GetIptvHealth request)
        {
            return BuildDto();
        }

        public object Get(GetIptvHealthProgress request)
        {
            var state = _engine.Store.LoadState();
            return new HealthProgressDto
            {
                Progress = _engine.GetProgress(),
                CurrentJob = _engine.CurrentJob,
                Idle = _engine.IsIdle(),
                Results = state.Channels.OrderBy(c => c.TunerName).ThenBy(c => c.ChannelName).ToList(),
                LastScanSummary = state.LastScanSummary,
                LastDiffSummary = state.LastDiffSummary,
                History = _engine.Store.LoadHistory(),
                LastCompleted = _engine.LastCompleted,
            };
        }

        private HealthDto BuildDto()
        {
            var s = _engine.Settings;
            var state = _engine.Store.LoadState();
            var dto = new HealthDto
            {
                Settings = new HealthSettingsDto
                {
                    DiffEnabled = s.DiffEnabled,
                    DiffTime = s.DiffTime,
                    ScanEnabled = s.ScanEnabled,
                    ScanTime = s.ScanTime,
                    OnlyWhenIdle = s.OnlyWhenIdle,
                    AppendOfflineMarker = s.AppendOfflineMarker,
                    OfflineMarker = s.OfflineMarker,
                    FfprobeFallback = s.FfprobeFallback,
                    EmailEnabled = s.Email.Enabled,
                    SendWhenNoChanges = s.Email.SendWhenNoChanges,
                    SmtpHost = s.Email.SmtpHost,
                    SmtpPort = s.Email.SmtpPort,
                    StartTls = s.Email.StartTls,
                    SmtpUsername = s.Email.Username,
                    HasSmtpPassword = !string.IsNullOrEmpty(s.Email.Password),
                    EmailFrom = s.Email.From,
                    EmailTo = s.Email.To
                },
                Results = state.Channels.OrderBy(c => c.TunerName).ThenBy(c => c.ChannelName).ToList(),
                History = _engine.Store.LoadHistory(),
                LastDiffSummary = state.LastDiffSummary,
                LastScanSummary = state.LastScanSummary,
                CurrentJob = _engine.CurrentJob,
                Progress = _engine.GetProgress(),
                Idle = _engine.IsIdle()
            };

            foreach (var t in _engine.GetTuners())
            {
                var ts = HealthDefaults.ForTuner(s, t.Id);
                string host = null;
                try { if (Uri.TryCreate(t.Url, UriKind.Absolute, out var u)) host = u.Host; } catch { }
                dto.Tuners.Add(new TunerInfoDto
                {
                    TunerHostId = t.Id,
                    Name = t.Name,
                    SourceHost = host,
                    Enabled = ts.Enabled,
                    Slots = ts.Slots,
                    GapSeconds = ts.GapSeconds,
                    TimeoutSeconds = ts.TimeoutSeconds,
                    FailureThreshold = ts.FailureThreshold
                });
            }

            return dto;
        }

        public async Task<object> Post(SaveIptvHealthSettings request)
        {
            // Read the raw body asynchronously: Emby's Kestrel host disallows synchronous reads of the request body
            // (StreamReader.ReadToEnd threw InvalidOperationException "Synchronous operations are disallowed").
            HealthSettingsPost post;
            try
            {
                string body = null;
                long contentLength = -1;
                if (Request != null)
                {
                    try { contentLength = Request.ContentLength; } catch { }
                    var stream = Request.InputStream;
                    if (stream != null)
                    {
                        try { if (stream.CanSeek) stream.Position = 0; } catch { }
                        using (var reader = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8, true, 4096, true))
                        {
                            body = await reader.ReadToEndAsync().ConfigureAwait(false);
                        }
                    }
                }

                post = HealthSettingsParser.Parse(body);
                if (string.IsNullOrWhiteSpace(body))
                {
                    // 1.5.3: Emby's host deserializes the JSON body into the request DTO before the service runs, so the raw
                    // stream is already consumed and empty here. 1.5.2 then saved the unchanged stored settings ("Settings
                    // saved." but nothing persisted). Fall back to the bound DTO.
                    post = HealthSettingsParser.FromBound(request);
                    _logger.Info("IptvMapper.Health: settings save - raw body empty (ContentLength " + contentLength + "), using the bound request DTO: " + HealthSettingsParser.Describe(post));
                }
                else
                {
                    _logger.Info("IptvMapper.Health: settings save - raw body " + body.Length + " chars: " + HealthSettingsParser.Describe(post));
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("IptvMapper.Health: settings body could not be parsed: " + ex.GetType().Name + ": " + ex.Message);
                return new HealthActionResult { Ok = false, Message = "Invalid settings: " + ex.GetType().Name };
            }

            var plugin = Plugin.Instance;
            var cfg = plugin.Configuration;
            var s = HealthDefaults.Normalize(cfg.Health);
            if (post.DiffEnabled.HasValue) s.DiffEnabled = post.DiffEnabled.Value;
            if (post.DiffTime != null) s.DiffTime = post.DiffTime;
            if (post.ScanEnabled.HasValue) s.ScanEnabled = post.ScanEnabled.Value;
            if (post.ScanTime != null) s.ScanTime = post.ScanTime;
            if (post.OnlyWhenIdle.HasValue) s.OnlyWhenIdle = post.OnlyWhenIdle.Value;
            if (post.AppendOfflineMarker.HasValue) s.AppendOfflineMarker = post.AppendOfflineMarker.Value;
            if (!string.IsNullOrEmpty(post.OfflineMarker)) s.OfflineMarker = post.OfflineMarker;
            if (post.FfprobeFallback.HasValue) s.FfprobeFallback = post.FfprobeFallback.Value;
            if (post.EmailEnabled.HasValue) s.Email.Enabled = post.EmailEnabled.Value;
            if (post.SendWhenNoChanges.HasValue) s.Email.SendWhenNoChanges = post.SendWhenNoChanges.Value;
            if (post.SmtpHost != null) s.Email.SmtpHost = post.SmtpHost;
            if (post.SmtpPort.HasValue) s.Email.SmtpPort = post.SmtpPort.Value;
            if (post.StartTls.HasValue) s.Email.StartTls = post.StartTls.Value;
            if (post.SmtpUsername != null) s.Email.Username = post.SmtpUsername;
            if (post.SmtpPassword != null) s.Email.Password = post.SmtpPassword;
            if (post.EmailFrom != null) s.Email.From = post.EmailFrom;
            if (post.EmailTo != null) s.Email.To = post.EmailTo;
            if (post.Tuners != null)
            {
                var merged = new List<TunerHealthSettings>(s.Tuners ?? new TunerHealthSettings[0]);
                foreach (var t in post.Tuners)
                {
                    if (t == null || string.IsNullOrEmpty(t.TunerHostId)) continue;
                    var cur = merged.FirstOrDefault(x => string.Equals(x.TunerHostId, t.TunerHostId, StringComparison.OrdinalIgnoreCase));
                    if (cur == null)
                    {
                        cur = new TunerHealthSettings { TunerHostId = t.TunerHostId };
                        merged.Add(cur);
                    }

                    if (t.Enabled.HasValue) cur.Enabled = t.Enabled.Value;
                    if (t.Slots.HasValue) cur.Slots = t.Slots.Value;
                    if (t.GapSeconds.HasValue) cur.GapSeconds = t.GapSeconds.Value;
                    if (t.TimeoutSeconds.HasValue) cur.TimeoutSeconds = t.TimeoutSeconds.Value;
                    if (t.FailureThreshold.HasValue) cur.FailureThreshold = t.FailureThreshold.Value;
                }

                s.Tuners = merged.ToArray();
            }

            cfg.Health = HealthDefaults.Normalize(s);
            plugin.UpdateConfiguration(cfg);
            return BuildDto();
        }

        public Task<object> Post(RunIptvDiff request)
        {
            if (!_engine.PluginEnabled) return Task.FromResult<object>(new HealthActionResult { Ok = false, Message = "IPTV Channel Mapper is disabled on the General tab." });
            if (_engine.CurrentJob != null) return Task.FromResult<object>(new HealthActionResult { Ok = false, Message = "A " + _engine.CurrentJob + " job is already running." });
            _ = Task.Run(async () =>
            {
                try { await _engine.RunDiffAsync("manual", CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) { _logger.Error("IptvMapper.Health: manual diff failed: " + ex.GetType().Name);  _engine.RecordCompletion("diff", "manual", false, "Lineup diff failed: " + ex.GetType().Name, null); }
            });
            return Task.FromResult<object>(new HealthActionResult { Ok = true, Message = "Lineup diff started." });
        }

        public Task<object> Post(RunIptvScan request)
        {
            if (!_engine.PluginEnabled) return Task.FromResult<object>(new HealthActionResult { Ok = false, Message = "IPTV Channel Mapper is disabled on the General tab." });
            if (_engine.CurrentJob != null) return Task.FromResult<object>(new HealthActionResult { Ok = false, Message = "A " + _engine.CurrentJob + " job is already running." });
            var unfinished = _engine.GetUnfinishedScan();
            var resume = unfinished != null && !request.StartOver;
            var left = resume ? ScanResumeRules.Remaining(unfinished) : 0;
            var startOver = request.StartOver;
            _ = Task.Run(async () =>
            {
                try { await _engine.RunScanAsync("manual", CancellationToken.None, null, startOver).ConfigureAwait(false); }
                catch (Exception ex) { _logger.Error("IptvMapper.Health: manual scan failed: " + ex.GetType().Name);  _engine.RecordCompletion("scan", "manual", false, "Health scan failed: " + ex.GetType().Name, null); }
            });
            var msg = resume ? "Resuming the unfinished health scan (" + left + " channels left)." : "Health scan started.";
            if (!_engine.IsIdle() && _engine.Settings.OnlyWhenIdle) msg += " Playback is active - it will pause and continue when idle.";
            return Task.FromResult<object>(new HealthActionResult { Ok = true, Message = msg });
        }

        public async Task<object> Post(SendIptvTestEmail request)
        {
            if (!_engine.PluginEnabled) return new HealthActionResult { Ok = false, Message = "IPTV Channel Mapper is disabled on the General tab." };
            var s = _engine.Settings;
            var r = await HealthEmail.SendAsync(s.Email, "IPTV Channel Mapper - test email", "This is a test email from the IPTV Channel Mapper Channel Health feature.\r\nSent " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " (server local time).").ConfigureAwait(false);
            return new HealthActionResult { Ok = r.Sent, Message = r.Message };
        }
    }
}
