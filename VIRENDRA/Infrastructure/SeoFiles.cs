using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web;
using System.Web.Hosting;
using System.Xml;
using VIRENDRA.Models;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Keeps /robots.txt and /sitemap.xml (real files in the site root, which IIS serves as static
    /// files) in step with Setup > SEO Settings. Written on the first page request after start-up and
    /// again after every SEO save; a file is only rewritten when its content changed.
    /// Both files are generated: they are in .gitignore and must not be edited by hand.
    /// </summary>
    public static class SeoFiles
    {
        // Portal and machine endpoints that have no business in search results
        private static readonly string[] Disallow =
        {
            "/Auth/", "/Home/", "/api/", "/App/", "/Service/", "/transaction/", "/user/api/", "/report/api/"
        };

        private static readonly object Gate = new object();
        private static volatile bool _dirty = true;

        /// <summary>Settings changed: write the files again on the next page request.</summary>
        public static void MarkDirty() => _dirty = true;

        /// <summary>Called from Global.asax for every page request; does work only when needed.</summary>
        public static void EnsureWritten(HttpRequest request)
        {
            if (!_dirty || request == null) return;
            lock (Gate)
            {
                if (!_dirty) return;
                _dirty = false;
                try
                {
                    var req = new HttpRequestWrapper(request);
                    WriteIfChanged(HostingEnvironment.MapPath("~/robots.txt"), Robots(req));
                    WriteIfChanged(HostingEnvironment.MapPath("~/sitemap.xml"), Sitemap(req));
                }
                catch (Exception ex)
                {
                    // e.g. the app pool may not write to the site folder: log once, try again after the next save
                    ErrorLogger.Log(ex, "SeoFiles/Write robots.txt + sitemap.xml");
                }
            }
        }

        private static void WriteIfChanged(string path, string content)
        {
            if (path == null) return;
            if (File.Exists(path) && File.ReadAllText(path) == content) return;
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        public static string Robots(HttpRequestBase request)
        {
            var sb = new StringBuilder().AppendLine("User-agent: *");
            if (!Seo.Setting.AllowIndexing)
                return sb.AppendLine("Disallow: /").ToString();

            sb.AppendLine("Allow: /");
            foreach (string d in Disallow) sb.AppendLine("Disallow: " + d);
            sb.AppendLine().AppendLine("Sitemap: " + Seo.BaseUrl(request) + "/sitemap.xml");
            return sb.ToString();
        }

        public static string Sitemap(HttpRequestBase request)
        {
            const string ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
            string baseUrl = Seo.BaseUrl(request);

            var sb = new StringBuilder();
            using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
            {
                w.WriteStartDocument();
                w.WriteStartElement("urlset", ns);

                if (Seo.Setting.AllowIndexing)
                {
                    foreach (SeoPageInfo info in SeoPageInfo.All)
                    {
                        SeoPage page = Seo.Page(info.Key);
                        if (page != null && (page.NoIndex || !page.InSitemap)) continue;

                        w.WriteStartElement("url", ns);
                        w.WriteElementString("loc", ns, baseUrl + info.Path);
                        if (page?.UpdatedDate != null)
                            w.WriteElementString("lastmod", ns, page.UpdatedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                        w.WriteElementString("changefreq", ns,
                            SeoPageInfo.ChangeFreqs.Contains(page?.ChangeFreq) ? page.ChangeFreq : info.ChangeFreq);
                        w.WriteElementString("priority", ns,
                            (page?.Priority ?? info.Priority).ToString("0.0", CultureInfo.InvariantCulture));
                        w.WriteEndElement();
                    }
                }

                w.WriteEndElement();
                w.WriteEndDocument();
            }

            // StringBuilder makes the declaration say utf-16; the response is UTF-8
            return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        }
    }
}
