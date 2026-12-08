using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    /// <summary>
    /// Sends OTP SMS through the provider set in Setup > SMS Settings. The provider's HTTP API is
    /// described by templates (URL, body, headers) with placeholders, so any Indian SMS provider
    /// works: {mobile} {mobile91} {otp} {message} {minutes} {apikey} {sender} {template}.
    /// Every attempt goes to [SmsLog] with the OTP and API key masked. Never throws.
    /// </summary>
    public static class SmsService
    {
        private const int TimeoutMs = 15000;

        /// <summary>Sends an OTP when SMS is switched on. Result.Sent = false (with a reason) otherwise.</summary>
        public static SmsResult SendOtp(int? userId, string mobile, string otp, int validMinutes, string purpose)
        {
            SmsSetting s;
            try { s = new SmsRepository().GetSetting(); }
            catch (SqlException ex) when (ex.Number == 208) { return Fail("SMS tables not created (Database/AddSmsGateway.sql)"); }
            catch (Exception ex) { ErrorLogger.Log(ex, "Sms/LoadSetting"); return Fail("Could not read SMS settings"); }

            if (!s.IsEnabled)    return Fail("SMS sending is switched off");
            if (!s.IsConfigured) return Fail("SMS provider URL is not set");
            return Send(s, userId, mobile, otp, validMinutes, purpose);
        }

        /// <summary>Calls the provider with these settings (also used by "Send test SMS", even when off).</summary>
        public static SmsResult Send(SmsSetting s, int? userId, string mobile, string otp, int validMinutes, string purpose)
        {
            string number = NormalizeMobile(mobile);
            if (number == null)
                return Log(s, userId, mobile, purpose, Fail("Not a valid 10-digit Indian mobile number"), null, otp);

            var values = new Dictionary<string, string>
            {
                ["mobile"]   = number,
                ["mobile91"] = "91" + number,
                ["otp"]      = otp ?? string.Empty,
                ["minutes"]  = validMinutes.ToString(),
                ["apikey"]   = s.ApiKey ?? string.Empty,
                ["sender"]   = s.SenderId ?? string.Empty,
                ["template"] = s.TemplateId ?? string.Empty
            };
            values["message"] = Fill(s.OtpMessage ?? "{otp} is your OTP. Valid for {minutes} minutes.", values, Raw);

            var watch = Stopwatch.StartNew();
            SmsResult result;
            try
            {
                result = Call(s, values);
            }
            catch (Exception ex)
            {
                result = Fail("SMS provider call failed: " + ex.GetBaseException().Message);
            }
            watch.Stop();

            return Log(s, userId, number, purpose, result, (int)watch.ElapsedMilliseconds, otp);
        }

        private static SmsResult Call(SmsSetting s, Dictionary<string, string> values)
        {
            string method = string.Equals(s.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) ? "POST" : "GET";
            string url    = Fill(s.Url, values, Uri.EscapeDataString);

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method           = method;
            req.Timeout          = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            req.UserAgent        = "SmsGateway/1.0";

            foreach (string line in (s.Headers ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string name  = line.Substring(0, colon).Trim();
                string value = Fill(line.Substring(colon + 1).Trim(), values, Raw).Replace("\r", "").Replace("\n", "");
                if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase)) { req.ContentType = value; continue; }
                if (string.Equals(name, "Accept", StringComparison.OrdinalIgnoreCase))       { req.Accept = value;      continue; }
                req.Headers[name] = value;
            }

            if (method == "POST")
            {
                string type = Blank(s.ContentType) ?? req.ContentType ?? "application/json";
                req.ContentType = type;

                Func<string, string> encode =
                    type.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0 ? JsonEscape
                  : type.IndexOf("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) >= 0 ? (Func<string, string>)Uri.EscapeDataString
                  : Raw;
                byte[] body = Encoding.UTF8.GetBytes(Fill(s.PostBody ?? string.Empty, values, encode));
                req.ContentLength = body.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
            }

            HttpWebResponse res;
            try { res = (HttpWebResponse)req.GetResponse(); }
            catch (WebException wex) when (wex.Response is HttpWebResponse errorRes) { res = errorRes; }

            using (res)
            using (var reader = new StreamReader(res.GetResponseStream() ?? Stream.Null))
            {
                string text = reader.ReadToEnd();
                int code    = (int)res.StatusCode;
                bool ok     = code >= 200 && code < 300 &&
                              (string.IsNullOrWhiteSpace(s.SuccessText) ||
                               text.IndexOf(s.SuccessText.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
                return new SmsResult
                {
                    Sent       = ok,
                    HttpStatus = code,
                    Response   = text,
                    Message    = ok ? "SMS sent" : "Provider did not confirm the SMS (HTTP " + code + ")"
                };
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>"+91 98290-12345" / "09829012345" → "9829012345"; null when not a valid Indian mobile.</summary>
        public static string NormalizeMobile(string raw)
        {
            string d = new string((raw ?? string.Empty).Where(char.IsDigit).ToArray());
            if (d.Length == 12 && d.StartsWith("91")) d = d.Substring(2);
            if (d.Length == 11 && d.StartsWith("0"))  d = d.Substring(1);
            return d.Length == 10 && d[0] >= '6' ? d : null;
        }

        private static string Fill(string template, Dictionary<string, string> values, Func<string, string> encode)
        {
            if (string.IsNullOrEmpty(template)) return string.Empty;
            var sb = new StringBuilder(template);
            foreach (var kv in values) sb.Replace("{" + kv.Key + "}", encode(kv.Value ?? string.Empty));
            return sb.ToString();
        }

        private static string Raw(string s) => s;

        private static string JsonEscape(string s)
        {
            string quoted = JsonConvert.ToString(s);
            return quoted.Substring(1, quoted.Length - 2);
        }

        private static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static SmsResult Fail(string message) => new SmsResult { Sent = false, Message = message };

        private static SmsResult Log(SmsSetting s, int? userId, string mobile, string purpose, SmsResult r, int? ms, string otp)
        {
            try
            {
                // The provider may echo the OTP or key back: never store them
                string response = Mask(r.Response ?? r.Message, otp, s.ApiKey);
                new SmsRepository().AddLog(new SmsLogEntry
                {
                    UserId     = userId,
                    Mobile     = Cut(new string((mobile ?? "").Where(char.IsDigit).ToArray()), 15),
                    Purpose    = Cut(purpose ?? "OTP", 30),
                    Provider   = Cut(s.Provider ?? "Custom", 30),
                    IsSent     = r.Sent,
                    HttpStatus = r.HttpStatus,
                    Response   = Cut(r.Sent ? response : (r.Message + (r.Response != null ? " | " + response : "")), 1000),
                    DurationMs = ms
                });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, "Sms/Log");
            }
            r.Response = Mask(r.Response, otp, s.ApiKey);
            return r;
        }

        private static string Mask(string text, string otp, string apiKey)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (!string.IsNullOrEmpty(otp))                         text = text.Replace(otp, "******");
            if (!string.IsNullOrEmpty(apiKey) && apiKey.Length > 3) text = text.Replace(apiKey, "***");
            return text;
        }

        private static string Cut(string s, int max) =>
            string.IsNullOrEmpty(s) ? (s ?? string.Empty) : (s.Length <= max ? s : s.Substring(0, max));
    }
}
