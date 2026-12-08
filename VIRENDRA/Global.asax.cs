using System;
using System.Web;
using System.Web.Http;
using System.Web.Mvc;
using System.Web.Optimization;
using System.Web.Routing;
using System.Web.Security;
using VIRENDRA.App_Start;

namespace VIRENDRA
{
    public class MvcApplication : System.Web.HttpApplication
    {
        protected void Application_Start()
        {
            // No "X-AspNetMvc-Version" header (tells attackers what we run)
            MvcHandler.DisableMvcResponseHeader = true;

            TlsConfig.Register();
            AreaRegistration.RegisterAllAreas();
            FilterConfig.RegisterGlobalFilters(GlobalFilters.Filters);

            // Web API routes MUST be registered before MVC routes so that
            // the default MVC catch-all {controller}/{action}/{id} does not
            // intercept /api/* requests first.
            GlobalConfiguration.Configure(WebApiConfig.Register);

            RouteConfig.RegisterRoutes(RouteTable.Routes);
            BundleConfig.RegisterBundles(BundleTable.Bundles);
            DependencyInjectionConfig.RegisterDependencies();
        }

        protected void Application_BeginRequest(object sender, EventArgs e)
        {
            // /robots.txt and /sitemap.xml are written from Setup > SEO Settings (only when they changed)
            VIRENDRA.Infrastructure.SeoFiles.EnsureWritten(Request);
        }

        /// <summary>Anything not caught by MVC or Web API (modules, handlers, static pipeline).</summary>
        protected void Application_Error(object sender, EventArgs e)
        {
            Exception ex = Server.GetLastError();
            if (ex != null) VIRENDRA.Infrastructure.ErrorLogger.Log(ex, VIRENDRA.Infrastructure.ErrorLogger.Web, "Application_Error");
        }

        /// <summary>
        /// The session must belong to the signed-in user. A session id planted before sign-in, or
        /// one paired with someone else's sign-in cookie, would otherwise act as that other user.
        /// </summary>
        protected void Application_PostAcquireRequestState(object sender, EventArgs e)
        {
            HttpContext ctx = Context;
            if (ctx?.Session == null || !Request.IsAuthenticated) return;

            string owner = ctx.Session["Username"] as string;
            if (owner == null || string.Equals(owner, ctx.User.Identity.Name, StringComparison.OrdinalIgnoreCase))
                return;

            ctx.Session.Clear();
            FormsAuthentication.SignOut();
            Response.Redirect(FormsAuthentication.LoginUrl, endResponse: false);
            CompleteRequest();
        }

        protected void Application_PreSendRequestHeaders(object sender, EventArgs e)
        {
            HttpResponse res = Response;
            if (res == null) return;

            try
            {
                // Don't advertise the server / framework versions
                res.Headers.Remove("Server");
                res.Headers.Remove("X-Powered-By");
                res.Headers.Remove("X-AspNet-Version");
                res.Headers.Remove("X-AspNetMvc-Version");

                res.Headers["X-Content-Type-Options"] = "nosniff";
                res.Headers["Referrer-Policy"]        = "strict-origin-when-cross-origin";
                if (res.Headers["X-Frame-Options"] == null)
                    res.Headers["X-Frame-Options"] = "SAMEORIGIN";

                // Browser came in over HTTPS (directly or through Cloudflare / a proxy): stay on HTTPS
                if (IsHttps(Request))
                    res.Headers["Strict-Transport-Security"] = "max-age=31536000";
            }
            catch (PlatformNotSupportedException) { /* classic pipeline: headers can't be edited */ }
            catch (HttpException) { /* headers already sent */ }
        }

        protected void Application_EndRequest(object sender, EventArgs e)
        {
            // Over HTTPS, sign-in / session cookies are never sent back over plain HTTP
            if (!IsHttps(Request)) return;
            foreach (string name in Response.Cookies.AllKeys)
                Response.Cookies[name].Secure = true;
        }

        private static bool IsHttps(HttpRequest req)
        {
            if (req == null) return false;
            if (req.IsSecureConnection) return true;
            string proto = req.Headers["X-Forwarded-Proto"];
            return proto != null && proto.Trim().Equals("https", StringComparison.OrdinalIgnoreCase);
        }
    }
}
