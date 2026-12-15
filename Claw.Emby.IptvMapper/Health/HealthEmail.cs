using System;
using System.Collections.Generic;
using System.Globalization;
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

    public class DiffTotals
    {
        public int New { get; set; }
        public int Deleted { get; set; }
        public int Changed { get; set; }
        public int Failed { get; set; }
        public int Ambiguous { get; set; }
        public bool Any => New + Deleted + Changed + Failed > 0;
    }

    public static class HealthEmail
    {
        public static DiffTotals Totals(DiffRun run)
        {
            var t = new DiffTotals();
            foreach (var x in run?.Tuners ?? new List<TunerDiff>())
            {
                if (x == null) continue;
                t.New += x.Added?.Count ?? 0;
                t.Deleted += x.Removed?.Count ?? 0;
                t.Changed += x.Changed?.Count ?? 0;
                t.Ambiguous += x.Ambiguous;
                if (x.FetchFailed) t.Failed++;
            }

            return t;
        }

        public static bool HasChanges(DiffRun run) { return Totals(run).Any; }

        public static string DiffSubject(DiffRun run)
        {
            var t = Totals(run);
            var s = "IPTV lineup: " + t.New + " new, " + t.Deleted + " deleted, " + t.Changed + " changed";
            if (t.Failed > 0) s += ", " + t.Failed + " M3U fetch failed";
            return s;
        }

        private static string Label(TunerDiff t, HealthSettings settings)
        {
            return ProviderNames.Resolve(settings, t.TunerHostId, t.TunerName);
        }

        private static string Version()
        {
            var v = typeof(HealthEmail).Assembly.GetName().Version;
            return v == null ? "" : v.Major + "." + v.Minor + "." + v.Build;
        }

        private static string CheckedText(DiffRun run)
        {
            DateTime d;
            if (run != null && DateTime.TryParse(run.DateUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
            {
                var local = d.ToUniversalTime().ToLocalTime();
                var off = TimeZoneInfo.Local.GetUtcOffset(local);
                return local.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) + " (UTC" + (off < TimeSpan.Zero ? "-" : "+") + off.ToString("hh\\:mm") + ")";
            }

            return run?.DateUtc ?? "";
        }

        private static string Num(string n)
        {
            return string.IsNullOrWhiteSpace(n) ? "-" : n.Trim();
        }

        private static string NumTag(string n)
        {
            return string.IsNullOrWhiteSpace(n) ? string.Empty : "#" + n.Trim() + "  ";
        }

        private static string NumChange(string oldN, string newN)
        {
            if (!string.IsNullOrWhiteSpace(oldN) && !string.IsNullOrWhiteSpace(newN) && !string.Equals(oldN.Trim(), newN.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return oldN.Trim() + " -> " + newN.Trim();
            }

            return Num(newN);
        }

        // ---------------------------------------------------------------- plain text

        public static string BuildDiffBody(DiffRun run, HealthSettings settings = null)
        {
            var tot = Totals(run);
            var sb = new StringBuilder();
            sb.AppendLine("IPTV Channel Mapper - daily M3U lineup diff");
            sb.AppendLine("Checked: " + CheckedText(run) + " (" + run.Trigger + ")");
            sb.AppendLine();
            sb.AppendLine("Summary: " + tot.New + " new, " + tot.Deleted + " deleted, " + tot.Changed + " changed");
            sb.AppendLine("  New = did not exist before; Deleted = was there, now gone; Changed = same channel, name changed.");
            sb.AppendLine();

            var tuners = run.Tuners.Where(t => t != null && !t.FetchFailed && !t.Baseline).ToList();
            sb.AppendLine("NEW (" + tot.New + ")");
            foreach (var t in tuners) foreach (var a in t.Added) sb.AppendLine("  + " + Label(t, settings) + "  " + NumTag(a.Number) + a.Name);
            if (tot.New == 0) sb.AppendLine("  none");
            sb.AppendLine();
            sb.AppendLine("DELETED (" + tot.Deleted + ")");
            foreach (var t in tuners) foreach (var r in t.Removed) sb.AppendLine("  - " + Label(t, settings) + "  " + NumTag(r.Number) + r.Name);
            if (tot.Deleted == 0) sb.AppendLine("  none");
            sb.AppendLine();
            sb.AppendLine("CHANGED (" + tot.Changed + ")");
            foreach (var t in tuners)
            {
                foreach (var c in t.Changed)
                {
                    sb.AppendLine("  ~ " + Label(t, settings) + (string.IsNullOrWhiteSpace(c.Number) && string.IsNullOrWhiteSpace(c.OldNumber) ? "" : "  #" + NumChange(c.OldNumber, c.Number)));
                    sb.AppendLine("      before: " + c.OldName);
                    sb.AppendLine("      after:  " + c.NewName);
                }
            }

            if (tot.Changed == 0) sb.AppendLine("  none");
            sb.AppendLine();
            sb.AppendLine("PROVIDERS");
            foreach (var t in run.Tuners)
            {
                if (t == null) continue;
                var label = Label(t, settings);
                if (t.FetchFailed)
                {
                    sb.AppendLine("  " + label + ": could not fetch the M3U: " + Redactor.Redact(t.Error));
                    continue;
                }

                if (t.Baseline)
                {
                    sb.AppendLine("  " + label + ": first snapshot saved (" + t.CurrentCount + " channels). Changes will be reported from the next run.");
                    continue;
                }

                var line = "  " + label + ": " + t.PreviousCount + " -> " + t.CurrentCount + " channels; " + t.Added.Count + " new, " + t.Removed.Count + " deleted, " + t.Changed.Count + " changed";
                if (t.Added.Count + t.Removed.Count + t.Changed.Count == 0) line += " (no changes)";
                if (t.Ambiguous > 0) line += "; " + t.Ambiguous + " ambiguous, not paired (listed as new/deleted)";
                sb.AppendLine(line);
            }

            sb.AppendLine();
            sb.AppendLine("IPTV Channel Mapper " + Version());
            return sb.ToString();
        }

        // ---------------------------------------------------------------- HTML (inline CSS, table layout: Gmail and Outlook)

        private static string E(string s) { return WebUtility.HtmlEncode(s ?? string.Empty); }

        private const string Font = "font-family:'Segoe UI',Helvetica,Arial,sans-serif;";

        private static string Th(string text, string color, bool right = false)
        {
            return "<th align=\"" + (right ? "right" : "left") + "\" style=\"padding:8px 12px;font-size:12px;text-transform:uppercase;letter-spacing:.04em;white-space:nowrap;color:" + color + ";border-bottom:2px solid " + color + ";\">" + E(text) + "</th>";
        }

        private static string Td(string html, int row, bool nowrap = false, bool bold = false, string color = "#111827", bool right = false)
        {
            return "<td" + (row % 2 == 1 ? " bgcolor=\"#f9fafb\"" : "") + (right ? " align=\"right\"" : "") + " style=\"padding:8px 12px;border-bottom:1px solid #e5e7eb;font-size:14px;line-height:20px;color:" + color + ";" + (nowrap ? "white-space:nowrap;" : "") + (bold ? "font-weight:600;" : "") + "\">" + html + "</td>";
        }

        private static string Section(string title, int count, string color, string bg, string[] heads, IEnumerable<string> rows)
        {
            var sb = new StringBuilder();
            sb.Append("<tr><td style=\"padding:24px 24px 0 24px;\">");
            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:collapse;\"><tr><td style=\"padding:0 0 8px 0;font-size:16px;font-weight:700;color:" + color + ";\">");
            sb.Append("<span style=\"display:inline-block;background:" + bg + ";color:" + color + ";border-radius:10px;padding:2px 10px;font-size:13px;margin-right:8px;\">" + count + "</span>" + E(title) + "</td></tr></table>");
            if (count == 0)
            {
                sb.Append("<div style=\"font-size:13px;color:#6b7280;padding:2px 0 0 2px;\">None.</div>");
            }
            else
            {
                sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:collapse;border:1px solid #e5e7eb;\">");
                sb.Append("<tr bgcolor=\"" + bg + "\">" + string.Concat(heads.Select(h => Th(h, color))) + "</tr>");
                foreach (var r in rows) sb.Append(r);
                sb.Append("</table>");
            }

            sb.Append("</td></tr>");
            return sb.ToString();
        }

        private static string Chip(int n, string label, string color, string bg, string border, string pad)
        {
            return "<td width=\"33%\" style=\"" + pad + "\"><div style=\"background:" + bg + ";border:1px solid " + border + ";border-radius:6px;padding:10px;text-align:center;\"><div style=\"font-size:26px;font-weight:700;color:" + color + ";\">" + n + "</div><div style=\"font-size:12px;color:" + color + ";\">" + E(label) + "</div></div></td>";
        }

        public static string BuildDiffHtml(DiffRun run, HealthSettings settings = null)
        {
            var tot = Totals(run);
            var tuners = run.Tuners.Where(t => t != null && !t.FetchFailed && !t.Baseline).ToList();
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + E(DiffSubject(run)) + "</title></head>");
            sb.Append("<body style=\"margin:0;padding:0;background:#f3f4f6;" + Font + "\">");
            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"#f3f4f6\"><tr><td align=\"center\" style=\"padding:24px 8px;\">");
            sb.Append("<table role=\"presentation\" width=\"640\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:640px;max-width:100%;background:#ffffff;border-radius:8px;border:1px solid #e5e7eb;border-collapse:separate;\">");
            sb.Append("<tr><td style=\"background:#1f2937;border-radius:8px 8px 0 0;padding:20px 24px;\"><div style=\"font-size:20px;font-weight:700;color:#ffffff;\">IPTV Channel Mapper &ndash; daily lineup diff</div>");
            sb.Append("<div style=\"font-size:13px;color:#d1d5db;padding-top:4px;\">Checked " + E(CheckedText(run)) + " &middot; " + E(run.Trigger) + " &middot; " + run.Tuners.Count + " provider" + (run.Tuners.Count == 1 ? "" : "s") + "</div></td></tr>");
            sb.Append("<tr><td style=\"padding:20px 24px 0 24px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" width=\"100%\"><tr>");
            sb.Append(Chip(tot.New, "New", "#047857", "#ecfdf5", "#a7f3d0", "padding-right:8px;"));
            sb.Append(Chip(tot.Deleted, "Deleted", "#b91c1c", "#fef2f2", "#fecaca", "padding:0 4px;"));
            sb.Append(Chip(tot.Changed, "Changed", "#b45309", "#fffbeb", "#fde68a", "padding-left:8px;"));
            sb.Append("</tr></table><div style=\"font-size:12px;color:#6b7280;padding-top:10px;\"><b>New</b> = did not exist before &nbsp;&middot;&nbsp; <b>Deleted</b> = was there, now gone &nbsp;&middot;&nbsp; <b>Changed</b> = same channel, name changed</div></td></tr>");

            var newRows = Alternate(tuners.SelectMany(t => t.Added.Select(a => new string[] { Label(t, settings), Num(a.Number), a.Group ?? "", a.Name })).ToList());
            sb.Append(Section("New", tot.New, "#047857", "#ecfdf5", new[] { "Provider", "Ch #", "Group", "Channel" }, newRows));

            var delRows = Alternate(tuners.SelectMany(t => t.Removed.Select(r => new string[] { Label(t, settings), Num(r.Number), r.Group ?? "", r.Name })).ToList());
            sb.Append(Section("Deleted", tot.Deleted, "#b91c1c", "#fef2f2", new[] { "Provider", "Ch #", "Group", "Channel" }, delRows));

            var chRows = new List<string>(); var i = 0;
            foreach (var t in tuners)
            {
                foreach (var c in t.Changed)
                {
                    var numHtml = E(NumChange(c.OldNumber, c.Number).Replace("->", "\u2192"));
                    if (!string.IsNullOrWhiteSpace(c.OldGroup) && !string.IsNullOrWhiteSpace(c.Group) && !string.Equals(c.OldGroup.Trim(), c.Group.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        numHtml += "<div style=\"font-size:11px;color:#6b7280;font-weight:400;\">Group: " + E(c.OldGroup) + " &rarr; " + E(c.Group) + "</div>";
                    }

                    chRows.Add("<tr>" + Td(E(Label(t, settings)), i, true, false, "#4b5563") + Td(numHtml, i, true)
                        + Td("<span style=\"color:#6b7280;text-decoration:line-through;\">" + E(c.OldName) + "</span>", i)
                        + Td(E(c.NewName), i, false, true) + "</tr>");
                    i++;
                }
            }

            sb.Append(Section("Changed", tot.Changed, "#b45309", "#fffbeb", new[] { "Provider", "Ch #", "Before", "After" }, chRows));

            // per-provider counts
            sb.Append("<tr><td style=\"padding:24px 24px 0 24px;\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:collapse;border:1px solid #e5e7eb;\">");
            sb.Append("<tr bgcolor=\"#f3f4f6\">" + Th("Provider", "#374151") + Th("Channels", "#374151", true) + Th("New", "#374151", true) + Th("Deleted", "#374151", true) + Th("Changed", "#374151", true) + "</tr>");
            var notes = new List<string>();
            foreach (var t in run.Tuners.Where(x => x != null))
            {
                var label = Label(t, settings);
                if (t.FetchFailed)
                {
                    sb.Append("<tr><td style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#111827;\">" + E(label) + "</td><td colspan=\"4\" align=\"right\" style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#b91c1c;\">M3U fetch failed</td></tr>");
                    notes.Add("<span style=\"color:#b91c1c;\">" + E(label) + ": could not fetch the M3U: " + E(Redactor.Redact(t.Error)) + "</span>");
                    continue;
                }

                if (t.Baseline)
                {
                    sb.Append("<tr><td style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#111827;\">" + E(label) + "</td><td align=\"right\" style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#111827;\">" + t.CurrentCount + "</td><td colspan=\"3\" align=\"right\" style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#6b7280;\">first snapshot</td></tr>");
                    notes.Add(E(label) + ": first snapshot saved. Changes will be reported from the next run.");
                    continue;
                }

                var cells = new[] { E(label), t.PreviousCount + " &rarr; " + t.CurrentCount, t.Added.Count.ToString(CultureInfo.InvariantCulture), t.Removed.Count.ToString(CultureInfo.InvariantCulture), t.Changed.Count.ToString(CultureInfo.InvariantCulture) };
                sb.Append("<tr>" + string.Concat(cells.Select((c, j) => "<td" + (j > 0 ? " align=\"right\"" : "") + " style=\"padding:7px 12px;border-bottom:1px solid #e5e7eb;font-size:13px;color:#111827;\">" + c + "</td>")) + "</tr>");
                if (t.Added.Count + t.Removed.Count + t.Changed.Count == 0) notes.Add(E(label) + ": no changes.");
                if (t.Ambiguous > 0) notes.Add(E(label) + ": " + t.Ambiguous + " ambiguous match" + (t.Ambiguous == 1 ? "" : "es") + " (duplicate channel numbers or stream ids) not paired; listed as New and Deleted.");
            }

            sb.Append("</table>");
            if (notes.Count > 0) sb.Append("<div style=\"font-size:12px;color:#6b7280;padding-top:8px;line-height:18px;\">" + string.Join("<br>", notes) + "</div>");
            sb.Append("</td></tr>");
            sb.Append("<tr><td style=\"padding:20px 24px 24px 24px;font-size:11px;color:#9ca3af;\">Sent by Emby &middot; IPTV Channel Mapper " + E(Version()) + "</td></tr>");
            sb.Append("</table></td></tr></table></body></html>");
            return sb.ToString();
        }

        private static List<string> Alternate(List<string[]> rows)
        {
            var res = new List<string>();
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                res.Add("<tr>" + Td(E(r[0]), i, true, false, "#4b5563") + Td(E(r[1]), i, true) + Td(E(r[2]), i, false, false, "#4b5563") + Td(E(r[3]), i, false, true) + "</tr>");
            }

            return res;
        }

        // ---------------------------------------------------------------- sending

        /// <summary>Builds the message. With an HTML body it is multipart/alternative (plain text first, then HTML).</summary>
        public static MailMessage BuildMessage(EmailSettings s, string subject, string text, string html)
        {
            var msg = new MailMessage();
            try
            {
                msg.From = new MailAddress(s.From.Trim());
                foreach (var to in s.To.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    msg.To.Add(new MailAddress(to.Trim()));
                }

                msg.Subject = subject;
                msg.SubjectEncoding = Encoding.UTF8;
                msg.BodyEncoding = Encoding.UTF8;
                if (string.IsNullOrEmpty(html))
                {
                    msg.Body = text;
                    msg.IsBodyHtml = false;
                }
                else
                {
                    msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(text ?? string.Empty, Encoding.UTF8, "text/plain"));
                    msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html"));
                }

                return msg;
            }
            catch
            {
                msg.Dispose();
                throw;
            }
        }

        public static async Task<EmailResult> SendAsync(EmailSettings s, string subject, string body, string html = null)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.SmtpHost) || string.IsNullOrWhiteSpace(s.From) || string.IsNullOrWhiteSpace(s.To))
            {
                return new EmailResult { Sent = false, Message = "SMTP host, From and To are required." };
            }

            try
            {
                using (var msg = BuildMessage(s, subject, body, html))
                {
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
