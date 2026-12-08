using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Runtime.Caching;
using System.Text.RegularExpressions;
using System.Web;
using VIRENDRA.Data;
using VIRENDRA.Models;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// SEO settings for the public website, cached for 10 minutes (cleared when an admin saves).
    /// When the SEO tables are missing or the database is down, built-in defaults are used, so the
    /// site never breaks because of SEO.
    /// </summary>
    public static class Seo
    {
        private const string CacheKey = "vr.seo";
        private static readonly Regex AnalyticsId = new Regex(@"^(G|UA|AW)-[A-Za-z0-9-]{4,24}$", RegexOptions.Compiled);

        private sealed class Snapshot
        {
            public SeoSetting                 Setting;
            public Dictionary<string, SeoPage> Pages;
        }

        public static SeoSetting Setting => Load().Setting;

        /// <summary>Overrides for a Site action (Index, About …), or null when none are saved.</summary>
        public static SeoPage Page(string key) =>
            key != null && Load().Pages.TryGetValue(key, out SeoPage p) ? p : null;

        public static void Invalidate()
        {
            MemoryCache.Default.Remove(CacheKey);
            SeoFiles.MarkDirty();
        }

        private static Snapshot Load()
        {
            if (MemoryCache.Default.Get(CacheKey) is Snapshot cached) return cached;

            var snap = new Snapshot { Setting = new SeoSetting(), Pages = new Dictionary<string, SeoPage>(StringComparer.OrdinalIgnoreCase) };
            try
            {
                var repo = new SeoRepository();
                snap.Setting = repo.GetSetting();
                foreach (SeoPage p in repo.GetPages()) snap.Pages[p.PageKey] = p;
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                // Tables not created yet (Database/AddSeoSettings.sql): defaults
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, "Seo/Load");
            }

            MemoryCache.Default.Set(CacheKey, snap, DateTimeOffset.Now.AddMinutes(10));
            return snap;
        }

        // ── URLs ────────────────────────────────────────────────────────────

        /// <summary>"https://www.example.com" — the saved website address, else this request's host.</summary>
        public static string BaseUrl(HttpRequestBase request)
        {
            string saved = (Setting.SiteUrl ?? string.Empty).Trim().TrimEnd('/');
            if (saved.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                saved.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return saved;

            if (request?.Url == null) return string.Empty;
            string scheme = string.Equals(request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase)
                ? "https" : request.Url.Scheme;
            return scheme + "://" + request.Url.Authority;
        }

        /// <summary>Absolute URL for a full URL, a "~/" path or a "/" path.</summary>
        public static string Absolute(HttpRequestBase request, string urlOrPath)
        {
            if (string.IsNullOrWhiteSpace(urlOrPath)) return null;
            string s = urlOrPath.Trim();
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return s;
            if (s.StartsWith("~")) s = s.Substring(1);
            if (!s.StartsWith("/")) s = "/" + s;
            return BaseUrl(request) + s;
        }

        /// <summary>The page's own address without query string (one URL per page for search engines).</summary>
        public static string Canonical(HttpRequestBase request, string siteAction)
        {
            var info = SeoPageInfo.All.FirstOrDefault(p => string.Equals(p.Key, siteAction, StringComparison.OrdinalIgnoreCase));
            return BaseUrl(request) + (info?.Path ?? request?.Url?.AbsolutePath ?? "/");
        }

        public static string ShareImage(HttpRequestBase request, SeoPage page) =>
            Absolute(request, FirstOf(page?.Image, Setting.DefaultImage, "~/Content/logo/png/skylerpe-logo.png"));

        /// <summary>Analytics ID only when it has the expected shape (it is written into a script).</summary>
        public static string AnalyticsIdOrNull()
        {
            string id = (Setting.GoogleAnalyticsId ?? string.Empty).Trim();
            return AnalyticsId.IsMatch(id) ? id : null;
        }

        public static IEnumerable<string> SocialLinks()
        {
            SeoSetting s = Setting;
            return new[] { s.FacebookUrl, s.InstagramUrl, s.TwitterUrl, s.LinkedInUrl, s.YouTubeUrl }
                .Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim());
        }

        public static string FirstOf(params string[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
    }
}
