using System;
using System.Data.SqlClient;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Public website (no login): Home, About, Services, Contact and the policy pages a payment
    /// gateway asks for (Privacy, Terms, Refund &amp; Cancellation). Business details come from
    /// Web.config "Site:*" keys (Infrastructure\SiteInfo).
    /// </summary>
    [AllowAnonymous]
    public class SiteController : Controller
    {
        private const int MaxEnquiriesPerHour = 5;

        public ActionResult Index()    { LoadOperators(); return View(); }
        public ActionResult About()    => View();
        public ActionResult Services() { LoadOperators(); return View(); }
        public ActionResult Privacy()  => View();
        public ActionResult Terms()    => View();
        public ActionResult Refund()   => View();

        [HttpGet]
        public ActionResult Contact(string topic)
        {
            var model = new ContactEnquiryModel();
            if (ContactEnquiryModel.Subjects.Contains(topic)) model.Subject = topic;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Contact(ContactEnquiryModel model)
        {
            // Bots fill the hidden field: thank them and save nothing
            if (!string.IsNullOrEmpty(model.Website))
            {
                TempData["ContactSent"] = true;
                return RedirectToAction("Contact");
            }

            if (!string.IsNullOrEmpty(model.Subject) && !ContactEnquiryModel.Subjects.Contains(model.Subject))
                ModelState.AddModelError("Subject", "Please choose a topic");

            if (!ModelState.IsValid) return View(model);

            string ip = ActivityLogAttribute.ClientIp(Request);
            try
            {
                var repo = new ContactEnquiryRepository();
                if (repo.RecentCount(ip) >= MaxEnquiriesPerHour)
                {
                    ModelState.AddModelError("", "We have already received several messages from you. We will get back to you soon.");
                    return View(model);
                }

                repo.Insert(model, ip);
            }
            catch (SqlException)
            {
                ModelState.AddModelError("", "Sorry, your message could not be sent right now. Please call or email us instead.");
                return View(model);
            }

            TempData["ContactSent"] = true;
            return RedirectToAction("Contact");
        }

        /// <summary>Active operators grouped by type (Prepaid, Postpaid, DTH …) for the services lists.</summary>
        private void LoadOperators()
        {
            try
            {
                ViewBag.OperatorGroups = new MobileAppRepository().GetOperators(null)
                    .GroupBy(o => string.IsNullOrWhiteSpace(o.OperatorType) ? "Other" : o.OperatorType)
                    .OrderBy(g => g.Min(o => o.OpTypeId ?? 99))
                    .ToDictionary(g => g.Key, g => g.Select(o => o.OperatorName).ToList());
            }
            catch
            {
                ViewBag.OperatorGroups = null;   // page still renders without the list
            }
        }
    }
}
