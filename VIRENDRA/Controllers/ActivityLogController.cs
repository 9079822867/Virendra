using System;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class ActivityLogController : Controller
    {
        private const int PageSize = 100;

        [HttpGet]
        public ActionResult Index(DateTime? fromDate, DateTime? toDate, int? userId,
            string activity, string ipAddress, string search, int page = 1)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? from).Date;
            if (to < from) { var t = from; from = to; to = t; }
            if (page < 1) page = 1;

            var repo = new ActivityLogRepository();
            var (items, total) = repo.Search(from, to, userId, activity, ipAddress, search, page, PageSize);

            var model = new ActivityLogViewModel
            {
                FromDate = from, ToDate = to, UserId = userId,
                Activity = activity, IPAddress = ipAddress, Search = search,
                Page = page, PageSize = PageSize, TotalCount = total,
                Users = repo.GetUsers(),
                Items = items
            };
            return View(model);
        }

        // Activity Report: counts grouped by user, activity or date; rows link to the detail log.
        [HttpGet]
        public ActionResult Report(string groupBy, DateTime? fromDate, DateTime? toDate, int? userId, string activity)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? from).Date;
            if (to < from) { var t = from; from = to; to = t; }

            groupBy = (groupBy ?? "user").Trim().ToLowerInvariant();
            if (groupBy != "activity" && groupBy != "date") groupBy = "user";

            var repo = new ActivityLogRepository();
            var model = new ActivityReportViewModel
            {
                GroupBy = groupBy, FromDate = from, ToDate = to,
                UserId = userId, Activity = activity,
                Users = repo.GetUsers(),
                Items = repo.Summary(groupBy, from, to, userId, activity)
            };
            return View(model);
        }
    }
}
