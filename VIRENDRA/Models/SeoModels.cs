using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>[SeoSetting] (single row, Id = 1): site-wide SEO.</summary>
    public class SeoSetting
    {
        public int Id { get; set; } = 1;

        [Display(Name = "Website address"), StringLength(200), Url(ErrorMessage = "Enter the full address, e.g. https://www.example.com")]
        public string SiteUrl { get; set; }

        [Display(Name = "Allow search engines")]
        public bool AllowIndexing { get; set; } = true;

        [Display(Name = "Share image"), StringLength(500)]
        public string DefaultImage { get; set; }

        [Display(Name = "Default keywords"), StringLength(500)]
        public string DefaultKeywords { get; set; }

        [Display(Name = "Google verification code"), StringLength(200)]
        public string GoogleVerification { get; set; }

        [Display(Name = "Bing verification code"), StringLength(200)]
        public string BingVerification { get; set; }

        [Display(Name = "Google Analytics ID"), StringLength(30)]
        [RegularExpression(@"^(G|UA|AW)-[A-Za-z0-9-]{4,24}$", ErrorMessage = "Looks like G-XXXXXXXXXX")]
        public string GoogleAnalyticsId { get; set; }

        [StringLength(300), Url] public string FacebookUrl  { get; set; }
        [StringLength(300), Url] public string InstagramUrl { get; set; }
        [StringLength(300), Url] public string TwitterUrl   { get; set; }
        [StringLength(300), Url] public string LinkedInUrl  { get; set; }
        [StringLength(300), Url] public string YouTubeUrl   { get; set; }

        public int?      UpdatedById { get; set; }
        public DateTime? UpdatedDate { get; set; }
    }

    /// <summary>[SeoPage]: optional per-page overrides. Empty fields keep the page's own text.</summary>
    public class SeoPage
    {
        public string PageKey { get; set; }

        [StringLength(150)] public string Title       { get; set; }
        [StringLength(320)] public string Description { get; set; }
        [StringLength(500)] public string Keywords    { get; set; }
        [StringLength(500)] public string Image       { get; set; }

        public bool     NoIndex    { get; set; }
        public bool     InSitemap  { get; set; } = true;
        public string   ChangeFreq { get; set; }
        public decimal? Priority   { get; set; }

        public int?      UpdatedById { get; set; }
        public DateTime? UpdatedDate { get; set; }
    }

    /// <summary>A public page that can be tuned for search (Site controller action + its short URL).</summary>
    public class SeoPageInfo
    {
        public SeoPageInfo(string key, string name, string path, string changeFreq, decimal priority)
        {
            Key = key; Name = name; Path = path; ChangeFreq = changeFreq; Priority = priority;
        }

        public string  Key        { get; }   // Site action
        public string  Name       { get; }
        public string  Path       { get; }   // "/", "/about" …
        public string  ChangeFreq { get; }
        public decimal Priority   { get; }

        public static readonly IReadOnlyList<SeoPageInfo> All = new[]
        {
            new SeoPageInfo("Index",    "Home",                 "/",                     "weekly",  1.0m),
            new SeoPageInfo("Services", "Services",             "/our-services",         "monthly", 0.9m),
            new SeoPageInfo("About",    "About Us",             "/about",                "monthly", 0.7m),
            new SeoPageInfo("Contact",  "Contact Us",           "/contact",              "monthly", 0.8m),
            new SeoPageInfo("Privacy",  "Privacy Policy",       "/privacy-policy",       "yearly",  0.3m),
            new SeoPageInfo("Terms",    "Terms & Conditions",   "/terms-and-conditions", "yearly",  0.3m),
            new SeoPageInfo("Refund",   "Refund & Cancellation","/refund-policy",        "yearly",  0.3m)
        };

        public static readonly string[] ChangeFreqs = { "always", "hourly", "daily", "weekly", "monthly", "yearly", "never" };
    }

    public class SeoSettingsViewModel
    {
        public SeoSetting    Setting { get; set; } = new SeoSetting();
        public List<SeoPage> Pages   { get; set; } = new List<SeoPage>();
        public bool          TablesMissing { get; set; }
    }
}
