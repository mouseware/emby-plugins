
using System;
using System.Collections.Generic;

namespace Claw.Emby.IptvMapper.Health
{
    /// <summary>One channel of an in-progress scan. No stream URLs are stored; URLs are re-fetched from the fresh M3U on resume.</summary>
    public class ScanRunTarget
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
    }

    /// <summary>Persisted record of an unfinished health scan (scan-run.json). Deleted when the scan completes.</summary>
    public class ScanRunRecord
    {
        public string RunId { get; set; }
        public string Trigger { get; set; }
        public string StartedUtc { get; set; }
        public string UpdatedUtc { get; set; }
        public List<ScanRunTarget> Targets { get; set; } = new List<ScanRunTarget>();
        public List<string> DoneKeys { get; set; } = new List<string>();
    }

    public class TunerProgress
    {
        public string TunerHostId { get; set; }
        public string TunerName { get; set; }
        public int Done { get; set; }
        public int Total { get; set; }
        public int Online { get; set; }
        public int Offline { get; set; }
    }

    /// <summary>Live progress of the running job (scan or diff), or of an unfinished scan waiting to resume.</summary>
    public class HealthProgress
    {
        /// <summary>scan | diff | null</summary>
        public string JobType { get; set; }
        public string Trigger { get; set; }
        public string RunId { get; set; }
        public string StartedUtc { get; set; }
        public int Total { get; set; }
        public int Done { get; set; }
        public string CurrentTunerName { get; set; }
        /// <summary>1.5.4: lets the server show the provider's current display name.</summary>
        public string CurrentTunerHostId { get; set; }
        public bool PausedForPlayback { get; set; }
        public string PausedSinceUtc { get; set; }
        public int Online { get; set; }
        public int Offline { get; set; }
        public bool Running { get; set; }
        /// <summary>An unfinished scan is saved and will resume when idle.</summary>
        public bool Resumable { get; set; }
        public int Remaining { get; set; }
        public List<TunerProgress> Tuners { get; set; } = new List<TunerProgress>();
    }

    /// <summary>Pure rules for resuming and for the once-per-day scheduled start.</summary>
    public static class ScanResumeRules
    {
        public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(20);

        public static bool IsStale(ScanRunRecord run, DateTime utcNow)
        {
            if (run == null) return false;
            DateTime started;
            if (!DateTime.TryParse(run.StartedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out started)) return true;
            return utcNow - started.ToUniversalTime() > StaleAfter;
        }

        public static int Remaining(ScanRunRecord run)
        {
            if (run == null) return 0;
            var done = new HashSet<string>(run.DoneKeys ?? new List<string>(), StringComparer.Ordinal);
            var n = 0;
            foreach (var t in run.Targets ?? new List<ScanRunTarget>())
            {
                if (t != null && !done.Contains(t.Key)) n++;
            }

            return n;
        }

        /// <summary>
        /// Should the scheduled task start a NEW scheduled scan now? Not if one already completed today, not while a job runs,
        /// not while an unfinished scan exists (that one is resumed instead), and not before the configured time.
        /// </summary>
        public static bool ShouldStartScheduledScan(bool scanEnabled, bool due, bool completedToday, bool jobRunning, bool unfinishedExists)
        {
            return scanEnabled && due && !completedToday && !jobRunning && !unfinishedExists;
        }

        public static bool ShouldStartScheduledDiff(bool diffEnabled, bool due, bool completedToday, bool jobRunning)
        {
            return diffEnabled && due && !completedToday && !jobRunning;
        }
    }
    /// <summary>Outcome of the most recently finished job, so the Health tab can show "Done: ..." without a page reload.</summary>
    public class JobCompletion
    {
        public string JobType { get; set; }
        public string Trigger { get; set; }
        public bool Ok { get; set; }
        public string Message { get; set; }
        public string FinishedUtc { get; set; }
        /// <summary>sent | failed: ... | not sent (disabled) | not sent (no changes) | null</summary>
        public string EmailStatus { get; set; }
    }
}
