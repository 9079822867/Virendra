using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web;
using System.Web.Hosting;
using VIRENDRA.Data;
using VIRENDRA.Models;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Saves exceptions to [ExceptionLog] (Setup > Exception Log). Never throws: if the database
    /// can't be reached the error goes to App_Data/Logs/errors-yyyyMMdd.log instead.
    /// Usage in a catch block: ErrorLogger.Log(ex, "Recharge: vendor call");
    /// </summary>
    public static class ErrorLogger
    {
        public const string Web = "Web", Api = "Api", App = "App", Code = "Code";

        private const string LoggedKey = "vr.logged";

        // Query-string values that must never be stored
        private static readonly Regex SecretParam = new Regex(
            @"([?&](?:token|tokenid|key|apikey|api_key|password|pass|pwd|oldpassword|pin|userpin|otp|passcode)=)[^&#]*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Numbers = new Regex(@"\d+", RegexOptions.Compiled);

        private static readonly object FileLock = new object();

        [ThreadStatic] private static bool _busy;

        /// <summary>Logs an exception caught in our own code (source "Code").</summary>
        public static void Log(Exception ex, string context) => Log(ex, Code, context);

        public static void Log(Exception ex, string source, string context)
        {
            if (ex == null || _busy || Ignore(ex)) return;
            try
            {
                // The same exception can reach several handlers (MVC filter, then Application_Error)
                if (ex.Data.Contains(LoggedKey)) return;
                ex.Data[LoggedKey] = true;
            }
            catch { /* read-only Data on some exception types */ }

            _busy = true;
            ExceptionLogEntry entry = null;
            try
            {
                entry = Build(ex, source, context);
                new ExceptionLogRepository().Write(entry);
            }
            catch (Exception logFailure)
            {
                WriteFile(entry, ex, logFailure);
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>Not worth an entry: 404s and other client errors, aborted threads from Response.Redirect.</summary>
        private static bool Ignore(Exception ex)
        {
            if (ex is ThreadAbortException) return true;
            if (ex is HttpException http && !(ex is HttpUnhandledException) && http.GetHttpCode() < 500) return true;
            if (ex is HttpRequestValidationException) return true;   // "potentially dangerous Request" probes
            return false;
        }

        private static ExceptionLogEntry Build(Exception ex, string source, string context)
        {
            // HttpUnhandledException / TargetInvocationException etc. only wrap the real error
            Exception root = ex.GetBaseException() ?? ex;

            var e = new ExceptionLogEntry
            {
                Source        = Cut(source ?? Code, 20),
                ExceptionType = Cut(root.GetType().FullName, 300),
                Message       = Cut(root.Message, 2000),
                StackTrace    = ex.ToString(),
                Context       = Cut(context, 300)
            };
            e.Hash = Hash(e.ExceptionType, root);

            HttpContext http = HttpContext.Current;
            if (http == null) return e;
            try
            {
                HttpRequest req = http.Request;
                e.Url        = Cut(Mask(req.Url?.PathAndQuery), 1000);
                e.HttpMethod = Cut(req.HttpMethod, 10);
                e.IpAddress  = Cut(ClientAddress.Get(req), 64);
                e.UserAgent  = Cut(req.UserAgent, 500);
            }
            catch { /* no request (background work) */ }

            try
            {
                if (http.Session?["UserId"] != null) e.UserId = Convert.ToInt32(http.Session["UserId"]);
                e.Username = Cut(http.Session?["Username"] as string
                              ?? (http.User?.Identity?.IsAuthenticated == true ? http.User.Identity.Name : null), 100);
            }
            catch { /* session not available at this stage */ }

            return e;
        }

        /// <summary>Same error = same type, same message (numbers ignored) and same top of our stack.</summary>
        private static string Hash(string type, Exception root)
        {
            string frames = string.Join("|", (root.StackTrace ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Contains("VIRENDRA."))
                .Take(3)
                .Select(l => Regex.Replace(l, @" in .*$", "")));     // file paths / line numbers differ per build

            string key = type + "|" + Numbers.Replace(root.Message ?? "", "#") + "|" + frames;
            using (var sha = SHA1.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(key)).Select(b => b.ToString("x2")));
        }

        public static string Mask(string url) =>
            string.IsNullOrEmpty(url) ? url : SecretParam.Replace(url, "$1***");

        private static string Cut(string s, int max) =>
            string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s.Substring(0, max));

        private static void WriteFile(ExceptionLogEntry entry, Exception ex, Exception logFailure)
        {
            try
            {
                string dir = HostingEnvironment.MapPath("~/App_Data/Logs")
                          ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "App_Data", "Logs");
                Directory.CreateDirectory(dir);

                var sb = new StringBuilder()
                    .AppendLine(new string('-', 80))
                    .AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + entry?.Source + "  " + entry?.Context)
                    .AppendLine("URL: " + entry?.Url + "  User: " + entry?.Username + "  IP: " + entry?.IpAddress)
                    .AppendLine(ex.ToString())
                    .AppendLine("(could not save to ExceptionLog: " + logFailure.Message + ")");

                lock (FileLock)
                    File.AppendAllText(Path.Combine(dir, "errors-" + DateTime.Now.ToString("yyyyMMdd") + ".log"), sb.ToString());
            }
            catch { /* nothing more we can do */ }
        }
    }
}
