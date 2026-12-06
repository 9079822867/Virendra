using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web;
using System.Web.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VIRENDRA.Data;

namespace VIRENDRA.Infrastructure
{
    /// <summary>Put on a controller or action to keep it out of ActivityLog.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class SkipActivityLogAttribute : Attribute { }

    /// <summary>
    /// Global filter that writes portal activity to dbo.ActivityLog:
    ///  • every POST (create, edit, delete, add money, login attempts …), with its form
    ///    fields and outcome (validation errors, success/error message, redirect, exception);
    ///  • every full-page GET by a signed-in user (page opened, export, logout).
    /// AJAX GETs, JSON/partial results and child actions are not logged.
    /// Passwords, PINs, OTPs, tokens and similar fields are masked.
    /// Logging never breaks the request: failures are swallowed.
    /// </summary>
    public class ActivityLogAttribute : ActionFilterAttribute
    {
        private const string ItemUserId = "__ActivityLog.UserId";
        private const string ItemParams = "__ActivityLog.Params";

        private static readonly string[] SensitiveKeys =
        {
            "password", "passwd", "pass", "pwd", "pin", "otp", "token", "secret",
            "hkey", "cvv", "aadha", "apikey", "captcha"
        };

        private static readonly Lazy<ActivityLogRepository> Repo =
            new Lazy<ActivityLogRepository>(() => new ActivityLogRepository());

        public override void OnActionExecuting(ActionExecutingContext ctx)
        {
            if (ctx.IsChildAction) return;
            try
            {
                var items = ctx.HttpContext.Items;
                items[ItemUserId] = SessionUserId(ctx.HttpContext);

                // Bound parameters are only needed when the request has no form/query (JSON bodies).
                if (ctx.ActionParameters != null && ctx.ActionParameters.Count > 0)
                    items[ItemParams] = DescribeParameters(ctx.ActionParameters);
            }
            catch { /* never block the request */ }
        }

        public override void OnActionExecuted(ActionExecutedContext ctx)
        {
            if (ctx.IsChildAction) return;
            try
            {
                if (Skipped(ctx.ActionDescriptor)) return;

                var http    = ctx.HttpContext;
                var request = http.Request;
                bool isGet  = request.HttpMethod == "GET" || request.HttpMethod == "HEAD";

                int? userIdBefore = http.Items[ItemUserId] as int?;
                int? userId       = SessionUserId(http) ?? userIdBefore;   // logout clears the session

                string controller = ctx.ActionDescriptor.ControllerDescriptor.ControllerName;
                string action     = ctx.ActionDescriptor.ActionName;
                bool isLogin  = Is(controller, "Auth") && Is(action, "Login");
                bool isLogout = Is(controller, "Auth") && Is(action, "Logout");

                if (isGet)
                {
                    if (userId == null) return;                          // anonymous page views
                    if (request.IsAjaxRequest() && !isLogout) return;   // polling / lookups
                    if (!(ctx.Result is ViewResult || ctx.Result is RedirectResult ||
                          ctx.Result is RedirectToRouteResult || ctx.Result is FileResult)) return;
                }

                string name;
                if (isLogin && !isGet)
                    name = SessionUserId(http).HasValue ? "Login" : "Login Failed";
                else if (isLogout)
                    name = "Logout";
                else
                    name = (isGet ? "Open " : "") + Humanize(controller) + " - " + Humanize(action);

                string remark = BuildRemark(ctx, request, isGet);

                Repo.Value.Insert(userId, name, ClientIp(request), request.Url?.AbsolutePath, remark);
            }
            catch { /* never block the request */ }
        }

        // ── Remark ──────────────────────────────────────────────────────────

        private static string BuildRemark(ActionExecutedContext ctx, HttpRequestBase request, bool isGet)
        {
            var parts = new List<string> { request.HttpMethod };

            string input = DescribeRequest(request, isGet);
            if (string.IsNullOrEmpty(input) && !isGet)
                input = ctx.HttpContext.Items[ItemParams] as string;
            if (!string.IsNullOrEmpty(input)) parts.Add("Data: " + input);

            if (request.Files != null && request.Files.Count > 0)
            {
                var files = new List<string>();
                for (int i = 0; i < request.Files.Count; i++)
                {
                    var f = request.Files[i];
                    if (f != null && f.ContentLength > 0) files.Add(f.FileName + " (" + f.ContentLength / 1024 + " KB)");
                }
                if (files.Count > 0) parts.Add("Files: " + string.Join(", ", files));
            }

            // Outcome
            if (ctx.Exception != null && !ctx.ExceptionHandled)
                parts.Add("Error: " + ctx.Exception.GetBaseException().Message);

            var ms = ctx.Controller?.ViewData?.ModelState;
            if (ms != null && !ms.IsValid)
            {
                var errors = ms.Values.SelectMany(v => v.Errors)
                    .Select(e => !string.IsNullOrEmpty(e.ErrorMessage) ? e.ErrorMessage : e.Exception?.Message)
                    .Where(e => !string.IsNullOrEmpty(e)).Distinct().Take(5);
                parts.Add("Failed: " + string.Join("; ", errors));
            }

            var temp = ctx.Controller?.TempData;
            if (temp != null)
            {
                foreach (var key in new[] { "SuccessMessage", "Success", "ErrorMessage", "Error", "Message" })
                {
                    if (temp.ContainsKey(key) && temp.Peek(key) != null)
                        parts.Add(key.Replace("Message", "") + ": " + temp.Peek(key));
                }
            }

            if (ctx.Result is RedirectToRouteResult rr)
            {
                rr.RouteValues.TryGetValue("controller", out object c);
                rr.RouteValues.TryGetValue("action", out object a);
                parts.Add("Redirect: " + (c ?? ctx.ActionDescriptor.ControllerDescriptor.ControllerName) + "/" + a);
            }
            else if (ctx.Result is RedirectResult r)
            {
                parts.Add("Redirect: " + r.Url);
            }
            else if (ctx.Result is FileResult file)
            {
                parts.Add("Download: " + (file.FileDownloadName ?? file.ContentType));
            }

            return string.Join(" | ", parts);
        }

        private static string DescribeRequest(HttpRequestBase request, bool isGet)
        {
            var values = isGet ? request.Unvalidated.QueryString : request.Unvalidated.Form;
            if (values == null || values.Count == 0) return null;

            var sb = new StringBuilder();
            foreach (string key in values.AllKeys)
            {
                if (string.IsNullOrEmpty(key) || key.StartsWith("__", StringComparison.Ordinal)) continue;
                string value = IsSensitive(key) ? "****" : Short(values[key], 200);
                if (string.IsNullOrEmpty(value)) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(key).Append('=').Append(value);
            }
            return sb.ToString();
        }

        internal static string DescribeParameters(IDictionary<string, object> parameters)
        {
            var obj = new JObject();
            foreach (var p in parameters)
            {
                if (p.Value == null) continue;
                if (IsSensitive(p.Key)) { obj[p.Key] = "****"; continue; }
                if (p.Value is HttpPostedFileBase f) { obj[p.Key] = f.FileName; continue; }
                try
                {
                    var token = JToken.FromObject(p.Value, JsonSerializer.Create(new JsonSerializerSettings
                    {
                        NullValueHandling     = NullValueHandling.Ignore,
                        DefaultValueHandling  = DefaultValueHandling.Ignore,
                        ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                        MaxDepth              = 4
                    }));
                    Mask(token);
                    obj[p.Key] = token;
                }
                catch { obj[p.Key] = p.Value.GetType().Name; }
            }
            return obj.HasValues ? obj.ToString(Formatting.None) : null;
        }

        private static void Mask(JToken token)
        {
            if (token is JObject o)
            {
                foreach (var prop in o.Properties().ToList())
                {
                    if (IsSensitive(prop.Name)) prop.Value = "****";
                    else Mask(prop.Value);
                }
            }
            else if (token is JArray a)
            {
                foreach (var child in a) Mask(child);
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static bool Skipped(ActionDescriptor action) =>
            action.IsDefined(typeof(SkipActivityLogAttribute), true) ||
            action.ControllerDescriptor.IsDefined(typeof(SkipActivityLogAttribute), true);

        internal static bool IsSensitive(string key)
        {
            string k = key.ToLowerInvariant();
            return SensitiveKeys.Any(k.Contains);
        }

        private static int? SessionUserId(HttpContextBase http)
        {
            object v = http.Session?["UserId"];
            if (v == null) return null;
            try { return Convert.ToInt32(v); } catch { return null; }
        }

        public static string ClientIp(HttpRequestBase request)
        {
            string forwarded = request.Headers["X-Forwarded-For"];
            if (!string.IsNullOrWhiteSpace(forwarded))
                return forwarded.Split(',')[0].Trim();
            return request.UserHostAddress;
        }

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Short(string s, int max) =>
            string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s.Substring(0, max) + "…");

        /// <summary>"OutStandingReport" → "Out Standing Report", "ApiWallet" → "Api Wallet".</summary>
        internal static string Humanize(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var sb = new StringBuilder(name.Length + 8);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (i > 0 && char.IsUpper(ch) && !char.IsUpper(name[i - 1])) sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
