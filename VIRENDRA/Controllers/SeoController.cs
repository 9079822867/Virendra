using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>Setup > SEO Settings: site-wide search settings and per-page title / description.</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class SeoController : Controller
    {
        private readonly SeoRepository _repo = new SeoRepository();

        private int CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);

        [HttpGet]
        public ActionResult Index()
        {
            var vm = new SeoSettingsViewModel();
            try
            {
                vm.Setting = _repo.GetSetting();
                vm.Pages   = Merge(_repo.GetPages());
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                vm.TablesMissing = true;
                vm.Pages = Merge(new List<SeoPage>());
            }
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(SeoSettingsViewModel model)
        {
            model.Setting = model.Setting ?? new SeoSetting();
            model.Pages   = Merge(model.Pages ?? new List<SeoPage>());

            foreach (SeoPage p in model.Pages)
            {
                if (p.ChangeFreq != null && !SeoPageInfo.ChangeFreqs.Contains(p.ChangeFreq)) p.ChangeFreq = null;
                if (p.Priority.HasValue) p.Priority = Math.Min(1m, Math.Max(0m, Math.Round(p.Priority.Value, 1)));
            }

            if (!ModelState.IsValid) return View(model);

            try
            {
                SeoSetting s = model.Setting;
                s.SiteUrl            = Clean(s.SiteUrl)?.TrimEnd('/');
                s.DefaultImage       = Clean(s.DefaultImage);
                s.DefaultKeywords    = Clean(s.DefaultKeywords);
                s.GoogleVerification = Clean(s.GoogleVerification);
                s.BingVerification   = Clean(s.BingVerification);
                s.GoogleAnalyticsId  = Clean(s.GoogleAnalyticsId);
                s.FacebookUrl  = Clean(s.FacebookUrl);  s.InstagramUrl = Clean(s.InstagramUrl);
                s.TwitterUrl   = Clean(s.TwitterUrl);   s.LinkedInUrl  = Clean(s.LinkedInUrl);
                s.YouTubeUrl   = Clean(s.YouTubeUrl);
                _repo.Save(model.Setting, model.Pages.Select(Trimmed), CurrentUserId);
                Seo.Invalidate();
                TempData["SuccessMessage"] = "SEO settings saved. Search engines pick up changes on their next visit.";
                return RedirectToAction("Index");
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                model.TablesMissing = true;
                ModelState.AddModelError("", "SEO tables are missing: run Database/AddSeoSettings.sql on the database first.");
                return View(model);
            }
        }

        /// <summary>One row per public page, in menu order, with saved values where there are any.</summary>
        private static List<SeoPage> Merge(IEnumerable<SeoPage> saved)
        {
            var byKey = saved.Where(p => p?.PageKey != null)
                             .GroupBy(p => p.PageKey, StringComparer.OrdinalIgnoreCase)
                             .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            return SeoPageInfo.All
                .Select(i => byKey.TryGetValue(i.Key, out SeoPage p) ? Fix(p, i.Key) : new SeoPage { PageKey = i.Key })
                .ToList();
        }

        private static SeoPage Fix(SeoPage p, string key) { p.PageKey = key; return p; }

        private static SeoPage Trimmed(SeoPage p)
        {
            p.Title = Clean(p.Title); p.Description = Clean(p.Description);
            p.Keywords = Clean(p.Keywords); p.Image = Clean(p.Image);
            return p;
        }

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
