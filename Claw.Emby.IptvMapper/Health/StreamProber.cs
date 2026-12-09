using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Claw.Emby.IptvMapper.Health
{
    public class ProbeOptions
    {
        public int TimeoutSeconds { get; set; } = 10;
        public int MaxBytes { get; set; } = 188 * 100;
        public int MaxRedirects { get; set; } = 5;
        public string UserAgent { get; set; }
        public string Referer { get; set; }
        public bool UseFfprobeFallback { get; set; } = true;
        public string FfprobePath { get; set; }
    }

    public class ProbeResult
    {
        public ProbeVerdict Verdict { get; set; }
        public string Reason { get; set; }
        public int StatusCode { get; set; }
        public long TtfbMs { get; set; }
        public long TotalMs { get; set; }
        public int BytesRead { get; set; }
        public int Redirects { get; set; }
        public string Kind { get; set; }
        public bool UsedFfprobe { get; set; }
        public string FfprobeSummary { get; set; }
    }

    internal class FetchResult
    {
        public int Status;
        public byte[] Body = Array.Empty<byte>();
        public int Length;
        public long TtfbMs;
        public Uri FinalUri;
        public int Redirects;
        public bool TimedOut;
        public string Error;
    }

    /// <summary>Lightweight stream probe: GET with manual redirects (incl. https to http), reads at most ~18.8 KB, then closes.</summary>
    public class StreamProber
    {
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None
            };
            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        public async Task<ProbeResult> ProbeAsync(string url, ProbeOptions opt, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var result = new ProbeResult();
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "no valid stream URL";
                return result;
            }

            var f = await FetchAsync(uri, opt, ct).ConfigureAwait(false);
            result.StatusCode = f.Status;
            result.TtfbMs = f.TtfbMs;
            result.Redirects = f.Redirects;

            if (f.TimedOut)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = f.Length > 0 ? "timeout while reading" : "timeout (no response)";
                result.TotalMs = sw.ElapsedMilliseconds;
                return result;
            }

            if (f.Error != null)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "connection error: " + f.Error;
                result.TotalMs = sw.ElapsedMilliseconds;
                return result;
            }

            var cls = StreamClassifier.Classify(f.Body, f.Length, f.Status);
            result.Kind = cls.Kind;
            result.BytesRead = f.Length;

            if (cls.Kind == "hls-master" || cls.Kind == "hls-media")
            {
                await CheckHlsAsync(f, cls.Kind == "hls-master", opt, result, ct).ConfigureAwait(false);
            }
            else if (cls.Kind == "dash")
            {
                result.Verdict = ProbeVerdict.Unclear;
                result.Reason = "DASH manifest (not checked)";
            }
            else
            {
                result.Verdict = cls.Verdict;
                result.Reason = cls.Detail;
            }

            if (result.Verdict == ProbeVerdict.Unclear && opt.UseFfprobeFallback && !string.IsNullOrEmpty(opt.FfprobePath) && File.Exists(opt.FfprobePath))
            {
                var ff = await FfprobeAsync(url, opt, ct).ConfigureAwait(false);
                result.UsedFfprobe = true;
                result.FfprobeSummary = ff.summary;
                result.Verdict = ff.online ? ProbeVerdict.Online : ProbeVerdict.Offline;
                result.Reason = (result.Reason ?? cls.Detail) + "; ffprobe: " + ff.summary;
            }
            else if (result.Verdict == ProbeVerdict.Unclear)
            {
                // No ffprobe available: treat unclear as offline-candidate but mark reason.
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = (result.Reason ?? cls.Detail) + " (unclear)";
            }

            result.TotalMs = sw.ElapsedMilliseconds;
            return result;
        }

        private async Task CheckHlsAsync(FetchResult playlist, bool isMaster, ProbeOptions opt, ProbeResult result, CancellationToken ct)
        {
            var text = StreamClassifier.TextHead(playlist.Body, playlist.Length);
            var uris = StreamClassifier.PlaylistUris(text, out var masterFlag);
            var baseUri = playlist.FinalUri;
            if (uris.Count == 0)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS playlist has no entries";
                return;
            }

            if (isMaster || masterFlag)
            {
                if (!TryResolve(baseUri, uris[0], out var variant))
                {
                    result.Verdict = ProbeVerdict.Offline;
                    result.Reason = "HLS master: bad variant URL";
                    return;
                }

                var v = await FetchAsync(variant, opt, ct).ConfigureAwait(false);
                if (v.TimedOut)
                {
                    result.Verdict = ProbeVerdict.Offline;
                    result.Reason = "HLS variant playlist timeout";
                    return;
                }

                if (v.Error != null)
                {
                    result.Verdict = ProbeVerdict.Offline;
                    result.Reason = "HLS variant playlist error: " + v.Error;
                    return;
                }

                if (v.Status >= 400)
                {
                    result.Verdict = ProbeVerdict.Offline;
                    result.Reason = "HLS master OK, variant playlist HTTP " + v.Status;
                    return;
                }

                var vtext = StreamClassifier.TextHead(v.Body, v.Length);
                if (!vtext.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("#EXTM3U", StringComparison.Ordinal))
                {
                    var vc = StreamClassifier.Classify(v.Body, v.Length, v.Status);
                    result.Verdict = vc.Verdict == ProbeVerdict.Online ? ProbeVerdict.Online : ProbeVerdict.Offline;
                    result.Reason = "HLS variant is not a playlist: " + vc.Detail;
                    return;
                }

                playlist = v;
                text = vtext;
                uris = StreamClassifier.PlaylistUris(text, out _);
                baseUri = v.FinalUri;
                if (uris.Count == 0)
                {
                    result.Verdict = ProbeVerdict.Offline;
                    result.Reason = "HLS media playlist has no segments";
                    return;
                }
            }

            if (!TryResolve(baseUri, uris[uris.Count - 1], out var seg))
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS: bad segment URL";
                return;
            }

            var s = await FetchAsync(seg, opt, ct).ConfigureAwait(false);
            if (s.TimedOut && s.Length == 0)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS segment timeout";
                return;
            }

            if (s.Error != null)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS segment error: " + s.Error;
                return;
            }

            if (s.Status >= 400)
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS segment HTTP " + s.Status;
                return;
            }

            var sc = StreamClassifier.Classify(s.Body, s.Length, s.Status);
            if (sc.Verdict == ProbeVerdict.Online)
            {
                result.Verdict = ProbeVerdict.Online;
                result.Reason = "HLS OK, segment: " + sc.Detail;
            }
            else if (s.Length > 0 && sc.Kind != "html")
            {
                // Segment bytes arrived but format unknown (e.g. encrypted or audio-only container).
                result.Verdict = ProbeVerdict.Unclear;
                result.Reason = "HLS segment received, format unclear (" + sc.Kind + ")";
            }
            else
            {
                result.Verdict = ProbeVerdict.Offline;
                result.Reason = "HLS segment: " + sc.Detail;
            }
        }

        internal static bool TryResolve(Uri baseUri, string reference, out Uri result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(reference)) return false;
            if (!Uri.TryCreate(baseUri, reference.Trim(), out var u)) return false;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
            result = u;
            return true;
        }

        internal async Task<FetchResult> FetchAsync(Uri uri, ProbeOptions opt, CancellationToken ct)
        {
            var r = new FetchResult { FinalUri = uri };
            var sw = Stopwatch.StartNew();
            var current = uri;
            for (var hop = 0; hop <= opt.MaxRedirects; hop++)
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, opt.TimeoutSeconds)));
                    HttpResponseMessage resp = null;
                    try
                    {
                        using (var req = new HttpRequestMessage(HttpMethod.Get, current))
                        {
                            if (!string.IsNullOrWhiteSpace(opt.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", opt.UserAgent);
                            if (!string.IsNullOrWhiteSpace(opt.Referer)) req.Headers.TryAddWithoutValidation("Referer", opt.Referer);
                            resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                        }

                        r.TtfbMs = sw.ElapsedMilliseconds;
                        r.Status = (int)resp.StatusCode;
                        if (r.Status >= 300 && r.Status < 400 && resp.Headers.Location != null)
                        {
                            var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(current, resp.Headers.Location);
                            resp.Dispose();
                            if (next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps)
                            {
                                r.Error = "redirect to unsupported scheme";
                                return r;
                            }

                            current = next;
                            r.FinalUri = next;
                            r.Redirects++;
                            continue;
                        }

                        using (var stream = await resp.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
                        {
                            var buf = new byte[Math.Max(1024, opt.MaxBytes)];
                            var total = 0;
                            while (total < opt.MaxBytes)
                            {
                                var n = await stream.ReadAsync(buf, total, opt.MaxBytes - total, timeout.Token).ConfigureAwait(false);
                                if (n <= 0) break;
                                total += n;
                            }

                            r.Body = buf;
                            r.Length = total;
                        }

                        return r;
                    }
                    catch (OperationCanceledException)
                    {
                        if (ct.IsCancellationRequested) throw;
                        r.TimedOut = true;
                        return r;
                    }
                    catch (Exception ex)
                    {
                        var e = ex;
                        while (e.InnerException != null) e = e.InnerException;
                        r.Error = e.GetType().Name;
                        return r;
                    }
                    finally
                    {
                        resp?.Dispose();
                    }
                }
            }

            r.Error = "too many redirects";
            return r;
        }

        private static async Task<(bool online, string summary)> FfprobeAsync(string url, ProbeOptions opt, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = opt.FfprobePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-rw_timeout");
            psi.ArgumentList.Add((Math.Max(1, opt.TimeoutSeconds) * 1000000L).ToString());
            if (!string.IsNullOrWhiteSpace(opt.UserAgent))
            {
                psi.ArgumentList.Add("-user_agent");
                psi.ArgumentList.Add(opt.UserAgent);
            }
            psi.ArgumentList.Add("-show_entries");
            psi.ArgumentList.Add("stream=codec_type");
            psi.ArgumentList.Add("-of");
            psi.ArgumentList.Add("compact");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(url);

            try
            {
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    var finished = await Task.Run(() => p.WaitForExit((Math.Max(1, opt.TimeoutSeconds) + 5) * 1000), ct).ConfigureAwait(false);
                    if (!finished)
                    {
                        try { p.Kill(); } catch { }
                        return (false, "timed out");
                    }

                    var stdout = await outTask.ConfigureAwait(false);
                    var stderr = await errTask.ConfigureAwait(false);
                    var hasStreams = stdout.IndexOf("codec_type=video", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     stdout.IndexOf("codec_type=audio", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (hasStreams)
                    {
                        return (true, "streams found");
                    }

                    var firstErr = (stderr ?? string.Empty).Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "no streams found";
                    return (false, "no streams (" + Redactor.Redact(firstErr) + ")");
                }
            }
            catch (Exception ex)
            {
                return (false, "ffprobe failed: " + ex.GetType().Name);
            }
        }
    }

    public static class Redactor
    {
        private static readonly System.Text.RegularExpressions.Regex UrlRx =
            new System.Text.RegularExpressions.Regex(@"(https?://[^/\s""']+)(/[^\s""']*)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        private static string StripUserInfo(string schemeHost)
        {
            var at = schemeHost.LastIndexOf('@');
            if (at < 0) return schemeHost;
            var sep = schemeHost.IndexOf("://", StringComparison.Ordinal);
            return schemeHost.Substring(0, sep + 3) + schemeHost.Substring(at + 1);
        }

        /// <summary>Keeps scheme://host, removes path and query (which can carry credentials/tokens).</summary>
        public static string Redact(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return UrlRx.Replace(s, m => StripUserInfo(m.Groups[1].Value) + (m.Groups[2].Success ? "/<redacted>" : string.Empty));
        }
    }
}
