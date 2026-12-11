using System;
using System.Diagnostics;
using System.Net;
using System.Net.Mail;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    /// <summary>
    /// Sends mail through the SMTP account in Setup > Email Settings and logs every attempt in [EmailLog].
    /// Use <see cref="Send(string, string, string, string, int?)"/> from any feature; it does nothing
    /// (returns Sent = false) while email is switched off or not set up.
    /// </summary>
    public static class EmailService
    {
        public static EmailResult Send(string to, string subject, string htmlBody, string purpose, int? userId = null)
        {
            var repo = new EmailRepository();
            EmailSetting s = repo.GetSetting();
            if (!s.IsEnabled) return new EmailResult { Sent = false, Message = "Email is switched off in Email Settings." };
            return Send(s, repo, to, subject, htmlBody, purpose, userId);
        }

        /// <summary>Sends with the given settings even if email is switched off (used by the Test button).</summary>
        public static EmailResult Send(EmailSetting s, EmailRepository repo, string to, string subject, string htmlBody, string purpose, int? userId)
        {
            if (!s.IsConfigured) return new EmailResult { Sent = false, Message = "Enter the SMTP host and from email first." };
            if (string.IsNullOrWhiteSpace(to)) return new EmailResult { Sent = false, Message = "No recipient." };

            var sw = Stopwatch.StartNew();
            var result = new EmailResult();
            try
            {
                using (var msg = new MailMessage())
                using (var smtp = new SmtpClient(s.SmtpHost, s.SmtpPort))
                {
                    msg.From = new MailAddress(s.FromEmail, string.IsNullOrWhiteSpace(s.FromName) ? SiteInfo.Name : s.FromName);
                    msg.To.Add(to.Trim());
                    if (!string.IsNullOrWhiteSpace(s.ReplyTo)) msg.ReplyToList.Add(s.ReplyTo.Trim());
                    msg.Subject = subject;
                    msg.Body = htmlBody;
                    msg.IsBodyHtml = true;

                    smtp.EnableSsl = s.UseSsl;
                    smtp.DeliveryMethod = SmtpDeliveryMethod.Network;
                    smtp.Timeout = 20000;
                    if (!string.IsNullOrWhiteSpace(s.Username))
                    {
                        smtp.UseDefaultCredentials = false;
                        smtp.Credentials = new NetworkCredential(s.Username, s.Password);
                    }
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    smtp.Send(msg);
                }
                result.Sent = true;
                result.Message = "Accepted by the mail server.";
            }
            catch (Exception ex)
            {
                result.Sent = false;
                result.Message = ex.GetBaseException().Message;
            }
            sw.Stop();

            try { repo.Log(userId, to, subject, purpose, result.Sent, result.Message, (int)sw.ElapsedMilliseconds); }
            catch (Exception ex) { ErrorLogger.Log(ex, ErrorLogger.Web, "EmailService/Log"); }
            return result;
        }
    }
}
