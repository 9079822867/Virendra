using System;
using System.Web.Http.ExceptionHandling;
using System.Web.Mvc;

namespace VIRENDRA.Infrastructure
{
    /// <summary>MVC: logs every unhandled controller / view exception (before HandleError shows the error page).</summary>
    public class LogExceptionAttribute : FilterAttribute, IExceptionFilter
    {
        public void OnException(System.Web.Mvc.ExceptionContext filterContext)
        {
            if (filterContext?.Exception == null) return;
            var rd = filterContext.RouteData?.Values;
            string where = rd == null ? null : rd["controller"] + "/" + rd["action"];

            // AuthController.OnException handles a stale / double-posted sign-in form itself (runs after us)
            if (filterContext.Exception is HttpAntiForgeryException &&
                string.Equals(rd?["controller"] as string, "Auth", StringComparison.OrdinalIgnoreCase))
                return;
            ErrorLogger.Log(filterContext.Exception, ErrorLogger.Web, where);
        }
    }

    /// <summary>Web API (reseller /api, V3 and the mobile app webservice): logs unhandled exceptions.</summary>
    public class ApiExceptionLogger : ExceptionLogger
    {
        public override void Log(ExceptionLoggerContext context)
        {
            if (context?.Exception == null) return;

            string path   = context.Request?.RequestUri?.AbsolutePath ?? string.Empty;
            string source = path.IndexOf("/App/webservice", StringComparison.OrdinalIgnoreCase) >= 0
                ? ErrorLogger.App : ErrorLogger.Api;

            var ad = context.ExceptionContext?.ActionContext?.ActionDescriptor;
            string where = ad == null ? null : ad.ControllerDescriptor?.ControllerName + "/" + ad.ActionName;
            ErrorLogger.Log(context.Exception, source, where);
        }
    }
}
