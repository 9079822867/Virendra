using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class HomeController : Controller
    {
        private readonly ITransactionRepository _txnRepo;

        public HomeController(ITransactionRepository txnRepo)
        {
            _txnRepo = txnRepo;
        }

        // The old template landing page is not part of the app
        public ActionResult Index()
        {
            return RedirectToAction("Dashboard");
        }

        // Old template pages: the public website lives in SiteController now
        public ActionResult About()   => RedirectToAction("About", "Site");
        public ActionResult Contact() => RedirectToAction("Contact", "Site");

        public ActionResult Dashboard()
        {
            int userId = (int)(Session["UserId"] ?? 0);
            byte roleId = (byte)(Session["RoleId"] ?? (byte)0);
            bool isAdmin = roleId == RoleConstants.SuperAdmin || roleId == RoleConstants.Admin;

            // Admins see recharge figures for all users; balances stay their own
            ViewBag.Stats           = _txnRepo.GetDashboardStats(userId, allUsers: isAdmin);
            // API User / Retailer see only their own recharges
            ViewBag.RecentRecharges = _txnRepo.GetRecentRecharges(isAdmin ? (int?)null : userId, 10);
            // Members see how much of their profile + KYC is still pending
            ViewBag.Progress = isAdmin ? null : Services.ProfileProgressService.Get(userId);
            return View();
        }
    }
}