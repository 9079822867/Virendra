using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Web;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;
using VIRENDRA.Data;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Web API counterpart of <see cref="ActivityLogAttribute"/> for the mobile app API
    /// (MobileAppController). Writes one dbo.ActivityLog row per call:
    ///  • user  — from the request's Tokenid/TokenID (User.AppToken); for Login / ForgetPass /
    ///            ResendOTP from the username (Name / Mobileno), and USERID of a successful login;
    ///  • name  — "App Login", "App Login Failed" or "App " + action (e.g. "App Recharge Call");
    ///  • remark — request body (passwords, PIN, OTP, tokens masked) + reply ERROR / MESSAGE.
    /// Actions marked [SkipActivityLog] are not logged. Logging never breaks the call.
    /// </summary>
    public class ApiActivityLogAttribute : ActionFilterAttribute
    {
        private const string PropUserId = "__ApiActivityLog.UserId";
        private const string PropData   = "__ApiActivityLog.Data";
        private const string PropName   = "__ApiActivityLog.Username";

        private static readonly Lazy<ActivityLogRepository> Repo =
            new Lazy<ActivityLogRepository>(() => new ActivityLogRepository());

        public override void OnActionExecuting(HttpActionContext ctx)
        {
            try
            {
                if (Skipped(ctx.ActionDescriptor)) return;

                var args = ctx.ActionArguments ?? new Dictionary<string, object>();
                string token    = FindString(args.Values, "Tokenid", "TokenID", "Token");
                string username = FindString(args.Values, "Name", "Mobileno", "Username");

                int? userId = null;
                try
                {
                    userId = !string.IsNullOrWhiteSpace(token)
                        ? Repo.Value.GetUserIdByAppToken(token)
                        : Repo.Value.GetUserIdByUsername(username);
                }
                catch { /* user stays unknown */ }

                ctx.Request.Properties[PropUserId] = userId;
                ctx.Request.Properties[PropName]   = username;
                if (args.Count > 0)
                    ctx.Request.Properties[PropData] = ActivityLogAttribute.DescribeParameters(args);
            }
            catch { /* never block the call */ }
        }

        public override void OnActionExecuted(HttpActionExecutedContext ctx)
        {
            try
            {
                var actionCtx = ctx.ActionContext;
                if (Skipped(actionCtx.ActionDescriptor)) return;

                var request = ctx.Request;
                string action = actionCtx.ActionDescriptor.ActionName;

                int? userId = Prop(request, PropUserId) as int?;
                string data = Prop(request, PropData) as string;
                string name = Prop(request, PropName) as string;

                // Reply body: every MobileAppController reply has ERROR / MESSAGE (and USERID on login)
                object body = (ctx.Response?.Content as ObjectContent)?.Value;
                string error   = ReadString(body, "ERROR");
                string message = ReadString(body, "MESSAGE");

                bool isLogin = string.Equals(action, "Login", StringComparison.OrdinalIgnoreCase);
                if (isLogin && int.TryParse(ReadString(body, "USERID"), out int loginId)) userId = loginId;

                string activity = isLogin
                    ? (error == "0" ? "App Login" : "App Login Failed")
                    : "App " + ActivityLogAttribute.Humanize(action);

                var parts = new List<string> { request.Method.Method };
                if (!string.IsNullOrEmpty(data)) parts.Add("Data: " + data);
                else if (userId == null && !string.IsNullOrEmpty(name)) parts.Add("User: " + name);

                if (ctx.Exception != null)
                    parts.Add("Error: " + ctx.Exception.GetBaseException().Message);
                else if (error != null || message != null)
                    parts.Add("Result: ERROR=" + error + (string.IsNullOrEmpty(message) ? "" : ", " + message));
                else if (ctx.Response != null)
                    parts.Add("Result: HTTP " + (int)ctx.Response.StatusCode);

                Repo.Value.Insert(userId, activity, ClientIp(request),
                    request.RequestUri?.AbsolutePath, string.Join(" | ", parts));
            }
            catch { /* never block the call */ }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static bool Skipped(HttpActionDescriptor action) =>
            action.GetCustomAttributes<SkipActivityLogAttribute>().Any() ||
            action.ControllerDescriptor.GetCustomAttributes<SkipActivityLogAttribute>().Any();

        private static object Prop(HttpRequestMessage request, string key) =>
            request.Properties.TryGetValue(key, out object v) ? v : null;

        /// <summary>First non-empty string property with one of these names on any argument.</summary>
        private static string FindString(IEnumerable<object> args, params string[] names)
        {
            foreach (var arg in args)
            {
                if (arg == null) continue;
                if (arg is string) continue;
                foreach (var n in names)
                {
                    string v = ReadString(arg, n);
                    if (!string.IsNullOrWhiteSpace(v)) return v;
                }
            }
            return null;
        }

        private static string ReadString(object obj, string property)
        {
            if (obj == null) return null;
            var p = obj.GetType().GetProperty(property,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            return p?.GetValue(obj)?.ToString();
        }

        private static string ClientIp(HttpRequestMessage request)
        {
            if (request.Headers.TryGetValues("X-Forwarded-For", out var values))
            {
                string first = values.FirstOrDefault()?.Split(',')[0].Trim();
                if (!string.IsNullOrEmpty(first)) return first;
            }
            if (request.Properties.TryGetValue("MS_HttpContext", out object ctx) && ctx is HttpContextWrapper http)
                return http.Request.UserHostAddress;
            return HttpContext.Current?.Request?.UserHostAddress;
        }
    }
}
