using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>[EmailSetting] (Id = 1): the SMTP account the portal sends mail from.</summary>
    public class EmailSetting
    {
        public bool IsEnabled { get; set; }
        public string Provider { get; set; }

        [Display(Name = "SMTP host"), StringLength(200)]
        public string SmtpHost { get; set; }

        [Display(Name = "Port"), Range(1, 65535, ErrorMessage = "Port must be 1–65535")]
        public int SmtpPort { get; set; } = 587;

        [Display(Name = "Use SSL / TLS")]
        public bool UseSsl { get; set; } = true;

        [Display(Name = "Username"), StringLength(200)]
        public string Username { get; set; }

        [Display(Name = "Password / API key"), StringLength(300)]
        public string Password { get; set; }

        [Display(Name = "From email"), StringLength(200), EmailAddress(ErrorMessage = "Enter a valid from email")]
        public string FromEmail { get; set; }

        [Display(Name = "From name"), StringLength(100)]
        public string FromName { get; set; }

        [Display(Name = "Reply-to"), StringLength(200), EmailAddress(ErrorMessage = "Enter a valid reply-to email")]
        public string ReplyTo { get; set; }

        public DateTime? UpdatedDate { get; set; }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(FromEmail);
    }

    public class EmailLogRow
    {
        public long Id { get; set; }
        public string ToEmail { get; set; }
        public string Subject { get; set; }
        public string Purpose { get; set; }
        public bool IsSent { get; set; }
        public string Response { get; set; }
        public int? DurationMs { get; set; }
        public DateTime AddedDate { get; set; }
    }

    public class EmailSettingsViewModel
    {
        public EmailSetting Setting { get; set; } = new EmailSetting();
        public bool HasPassword { get; set; }
        public bool TablesMissing { get; set; }
        public string TestEmail { get; set; }
        public List<EmailLogRow> Log { get; set; } = new List<EmailLogRow>();
    }

    public class EmailResult
    {
        public bool Sent { get; set; }
        public string Message { get; set; }
    }
}
