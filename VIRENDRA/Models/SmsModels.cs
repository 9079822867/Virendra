using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>[SmsSetting] (single row, Id = 1): how to call the SMS provider's HTTP API.</summary>
    public class SmsSetting
    {
        public int Id { get; set; } = 1;

        [Display(Name = "Send OTP by SMS")]
        public bool IsEnabled { get; set; }

        [StringLength(30)]
        public string Provider { get; set; }

        [Display(Name = "Method"), StringLength(10)]
        public string HttpMethod { get; set; } = "GET";

        [Display(Name = "API URL"), StringLength(1000)]
        public string Url { get; set; }

        [Display(Name = "POST body"), StringLength(2000)]
        public string PostBody { get; set; }

        [Display(Name = "Content type"), StringLength(100)]
        public string ContentType { get; set; }

        [Display(Name = "Headers"), StringLength(1000)]
        public string Headers { get; set; }

        [Display(Name = "API key / auth key"), StringLength(300)]
        public string ApiKey { get; set; }

        [Display(Name = "Sender ID"), StringLength(20)]
        public string SenderId { get; set; }

        [Display(Name = "Template ID (DLT)"), StringLength(100)]
        public string TemplateId { get; set; }

        [Display(Name = "OTP message"), StringLength(500)]
        public string OtpMessage { get; set; }

        [Display(Name = "Success text in response"), StringLength(200)]
        public string SuccessText { get; set; }

        public int?      UpdatedById { get; set; }
        public DateTime? UpdatedDate { get; set; }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(Url);
    }

    /// <summary>One row of [SmsLog].</summary>
    public class SmsLogEntry
    {
        public long     Id         { get; set; }
        public int?     UserId     { get; set; }
        public string   Username   { get; set; }
        public string   Mobile     { get; set; }
        public string   Purpose    { get; set; }
        public string   Provider   { get; set; }
        public bool     IsSent     { get; set; }
        public int?     HttpStatus { get; set; }
        public string   Response   { get; set; }
        public int?     DurationMs { get; set; }
        public DateTime AddedDate  { get; set; }
    }

    public class SmsResult
    {
        public bool   Sent       { get; set; }
        public string Message    { get; set; }
        public int?   HttpStatus { get; set; }
        public string Response   { get; set; }
    }

    public class SmsSettingsViewModel
    {
        public SmsSetting        Setting       { get; set; } = new SmsSetting();
        public List<SmsLogEntry> Log           { get; set; } = new List<SmsLogEntry>();
        public bool              TablesMissing { get; set; }
        public bool              HasApiKey     { get; set; }
        public string            TestMobile    { get; set; }
    }
}
