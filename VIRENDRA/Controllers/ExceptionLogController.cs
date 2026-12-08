using System;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>Setup > Exception Log: application errors saved by ErrorLogger. Admin only.</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class ExceptionLogController : Controller
    {
        private const int MaxRows = 500;
        private readonly ExceptionLogRepository _repo = new ExceptionLogRepository();

        private int CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);

        [HttpGet]
        public ActionResult Index(string status, string source, string searchText, int? userId,
            DateTime? fromDate, DateTime? toDate)
        {
            var vm = new ExceptionLogPageViewModel
            {
                MaxRows = MaxRows,
                Filter  = new ExceptionLogFilter
                {
                    Status   = string.IsNullOrWhiteSpace(status) ? "open" : status,
                    Source   = source,
                    Search   = searchText,
                    UserId   = userId,
                    FromDate = fromDate,
                    ToDate   = toDate
                }
            };

            try
            {
                vm.Users = UserDisplay.GetUsers();
                vm.Rows  = _repo.Search(vm.Filter, MaxRows);
                var counts = _repo.Counts();
                vm.OpenCount  = counts.Open;
                vm.TodayCount = counts.Today;
            }
            catch (Exception ex)
            {
                string msg = ex.GetBaseException().Message;
                TempData["ErrorMessage"] = msg.IndexOf("ExceptionLog", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "ExceptionLog table is missing: run Database/AddExceptionLog.sql on the database."
                    : "Failed to load: " + msg;
            }
            return View(vm);
        }

        [HttpGet]
        public ActionResult Details(long id)
        {
            var row = _repo.Get(id);
            if (row == null) return HttpNotFound();
            return View(row);
        }

        /// <summary>Marks the ticked errors (or one, from Details) resolved / open again.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Resolve(long[] ids, bool resolved = true, string returnUrl = null)
        {
            int n = _repo.SetResolved(ids, resolved, CurrentUserId);
            TempData["SuccessMessage"] = n == 0
                ? "Nothing selected."
                : $"{n} error{(n == 1 ? "" : "s")} marked {(resolved ? "resolved" : "open")}.";

            return LastPageAttribute.IsSafe(returnUrl, Url) ? (ActionResult)Redirect(returnUrl) : RedirectToAction("Index");
        }

        /// <summary>Deletes resolved errors not seen in the last N days.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Purge(int days = 30)
        {
            days = Math.Max(1, days);
            int n = _repo.PurgeResolved(days);
            TempData["SuccessMessage"] = $"Deleted {n} resolved error{(n == 1 ? "" : "s")} older than {days} days.";
            return RedirectToAction("Index", new { status = "resolved" });
        }
    }
}
