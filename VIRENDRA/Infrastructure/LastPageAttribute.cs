using System;
using System.Web;
using System.Web.Mvc;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Global filter: remembers the last full portal page each user opened (cookie "vr_lastpage" =
    /// "userId|url"), so after Sign out / session expiry the next login of the same user lands back
    /// on that page (AuthController.Login). Only plain GET pages count — no AJAX, child actions,
    /// partials, files or JSON — and never the Auth or public Site pages.
    /// </summary>
    public class LastPageAttribute : ActionFilterAttribute
    {
        public const string CookieName = "vr_lastpage";

        public override void OnResultExecuting(ResultExecutingContext ctx)
        {
            if (ctx.IsChildAction || ctx.Cancel) return;
            if (!(ctx.Result is ViewResult)) return;   // PartialViewResult is a different type

            var http    = ctx.HttpContext;
            var request = http.Request;
            if (!string.Equals(request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase) || request.IsAjaxRequest())
                return;
            if (http.Session == null || http.Session["UserId"] == null) return;

            string controller = (ctx.RouteData.Values["controller"] ?? "").ToString();
            if (controller.Equals("Auth", StringComparison.OrdinalIgnoreCase) ||
                controller.Equals("Site", StringComparison.OrdinalIgnoreCase))
                return;

            // Stand-alone print pages (no menu) are not a place to land after login
            string action = (ctx.RouteData.Values["action"] ?? "").ToString();
            if (action.Equals("Print", StringComparison.OrdinalIgnoreCase)) return;

            string url = request.RawUrl;
            if (string.IsNullOrEmpty(url) || url.Length > 1500) return;

            var cookie = new HttpCookie(CookieName, http.Session["UserId"] + "|" + HttpUtility.UrlEncode(url))
            {
                HttpOnly = true,
                Secure   = request.IsSecureConnection,
                Expires  = DateTime.Now.AddDays(30)
            };
            http.Response.Cookies.Set(cookie);
        }

        /// <summary>The remembered page for this user, or null (other user, missing, or not a local URL).</summary>
        public static string GetFor(HttpRequestBase request, int userId, UrlHelper url)
        {
            var c = request.Cookies[CookieName];
            if (c == null || string.IsNullOrEmpty(c.Value)) return null;

            int bar = c.Value.IndexOf('|');
            if (bar <= 0 || c.Value.Substring(0, bar) != userId.ToString()) return null;

            string target = HttpUtility.UrlDecode(c.Value.Substring(bar + 1));
            return IsSafe(target, url) ? target : null;
        }

        /// <summary>Local, and not a sign-in/out page (avoids loops).</summary>
        public static bool IsSafe(string target, UrlHelper url) =>
            !string.IsNullOrEmpty(target) && url.IsLocalUrl(target) &&
            target.IndexOf("/Auth/", StringComparison.OrdinalIgnoreCase) < 0;
    }
}
