using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web;
using System.Xml;
using Microsoft.Web.Infrastructure.DynamicModuleHelper;
using VIRENDRA.Models;

[assembly: PreApplicationStartMethod(typeof(VIRENDRA.Infrastructure.SeoFilesModule), "Register")]

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Serves /robots.txt and /sitemap.xml from Setup > SEO Settings. Registered from code (no
    /// Web.config change), and it runs for every request, so IIS doesn't look for real files.
    /// </summary>
    public class SeoFilesModule : IHttpModule
    {
        public static void Register() => DynamicModuleUtility.RegisterModule(typeof(SeoFilesModule));

        // Portal and machine endpoints that have no business in search results
        private static readonly string[] Disallow =
        {
            "/Auth/", "/Home/", "/api/", "/App/", "/Service/", "/transaction/", "/user/api/", "/report/api/"
        };

        public void Init(HttpApplication app) => app.BeginRequest += OnBeginRequest;

        public void Dispose() { }

        private static void OnBeginRequest(object sender, EventArgs e)
        {
            var app  = (HttpApplication)sender;
            string path = app.Request.Path;

            if (string.Equals(path, "/robots.txt", StringComparison.OrdinalIgnoreCase))
                Write(app, "text/plain", Robots(new HttpRequestWrapper(app.Request)));
            else if (string.Equals(path, "/sitemap.xml", StringComparison.OrdinalIgnoreCase))
                Write(app, "application/xml", Sitemap(new HttpRequestWrapper(app.Request)));
        }

        private static void Write(HttpApplication app, string type, string body)
        {
            HttpResponse res = app.Response;
            res.Clear();
            res.ContentType     = type;
            res.ContentEncoding = Encoding.UTF8;
            res.Cache.SetCacheability(HttpCacheability.Public);
            res.Cache.SetMaxAge(TimeSpan.FromHours(1));
            res.Write(body);
            app.CompleteRequest();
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
