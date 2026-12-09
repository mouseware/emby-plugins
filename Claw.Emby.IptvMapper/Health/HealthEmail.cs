using System;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Tasks;

namespace Claw.Emby.IptvMapper.Health
{
    public class EmailResult
    {
        public bool Sent { get; set; }
        public string Message { get; set; }
    }

    public static class HealthEmail
    {
        public static string BuildDiffBody(DiffRun run)
        {
            var sb = new StringBuilder();
            sb.AppendLine("IPTV Channel Mapper - daily M3U lineup diff");
            sb.AppendLine("Checked: " + run.DateUtc + " UTC (" + run.Trigger + ")");
            sb.AppendLine();
            foreach (var t in run.Tuners)
            {
                var label = string.IsNullOrWhiteSpace(t.TunerName) ? "M3U" : t.TunerName;
                sb.AppendLine("== " + label + " (" + Short(t.TunerHostId) + ")");
                if (t.FetchFailed)
                {
                    sb.AppendLine("  Could not fetch the M3U: " + Redactor.Redact(t.Error));
                    sb.AppendLine();
                    continue;
                }

                if (t.Baseline)
                {
                    sb.AppendLine("  First snapshot saved (" + t.CurrentCount + " channels). Changes will be reported from the next run.");
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine("  Channels: " + t.PreviousCount + " -> " + t.CurrentCount + "   added: " + t.Added.Count + "   removed: " + t.Removed.Count);
                if (t.Added.Count > 0)
                {
                    sb.AppendLine("  Added:");
                    foreach (var a in t.Added) sb.AppendLine("    + " + a.Name);
                }

                if (t.Removed.Count > 0)
                {
                    sb.AppendLine("  Removed:");
                    foreach (var r in t.Removed) sb.AppendLine("    - " + r.Name);
                }

                if (t.Added.Count == 0 && t.Removed.Count == 0)
                {
                    sb.AppendLine("  No changes.");
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }

        public static string DiffSubject(DiffRun run)
        {
            var added = run.Tuners.Sum(t => t.Added.Count);
            var removed = run.Tuners.Sum(t => t.Removed.Count);
            var failed = run.Tuners.Count(t => t.FetchFailed);
            var s = "IPTV lineup: " + added + " added, " + removed + " removed";
            if (failed > 0) s += ", " + failed + " M3U fetch failed";
            return s;
        }

        private static string Short(string id)
        {
            return string.IsNullOrEmpty(id) ? "?" : id.Substring(0, Math.Min(8, id.Length));
        }

        public static async Task<EmailResult> SendAsync(EmailSettings s, string subject, string body)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.SmtpHost) || string.IsNullOrWhiteSpace(s.From) || string.IsNullOrWhiteSpace(s.To))
            {
                return new EmailResult { Sent = false, Message = "SMTP host, From and To are required." };
            }

            try
            {
                using (var msg = new MailMessage())
                {
                    msg.From = new MailAddress(s.From.Trim());
                    foreach (var to in s.To.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        msg.To.Add(new MailAddress(to.Trim()));
                    }

                    msg.Subject = subject;
                    msg.Body = body;
                    msg.IsBodyHtml = false;
                    using (var client = new SmtpClient(s.SmtpHost.Trim(), s.SmtpPort <= 0 ? 587 : s.SmtpPort))
                    {
                        client.EnableSsl = s.StartTls;
                        client.DeliveryMethod = SmtpDeliveryMethod.Network;
                        client.Timeout = 30000;
                        if (!string.IsNullOrWhiteSpace(s.Username))
                        {
                            client.UseDefaultCredentials = false;
                            client.Credentials = new NetworkCredential(s.Username, s.Password ?? string.Empty);
                        }
                        else
                        {
                            client.UseDefaultCredentials = false;
                        }

                        await client.SendMailAsync(msg).ConfigureAwait(false);
                    }
                }

                return new EmailResult { Sent = true, Message = "Sent to " + s.To };
            }
            catch (Exception ex)
            {
                var e = ex;
                while (e.InnerException != null) e = e.InnerException;
                return new EmailResult { Sent = false, Message = e.GetType().Name + ": " + Redactor.Redact(e.Message) };
            }
        }
    }
}
