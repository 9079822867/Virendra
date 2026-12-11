using System;
using System.Web.Mvc;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Reports a Retailer / API User sees about their own business only
    /// (the admin versions in ReportsController cover every user).
    /// </summary>
    [RoleAuthorize(RoleConstants.ApiUser, RoleConstants.Retailer)]
    public class MyReportsController : Controller
    {
        private int CurrentUserId => Session["UserId"] is int uid ? uid : 0;

        // Client change #10: users can see their own Operator Summary
        [HttpGet]
        public ActionResult OperatorSummary(DateTime? fromDate, DateTime? toDate, int? opId, decimal? minAmount, decimal? maxAmount)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? from).Date;

            // Always the signed-in user's own recharges; no user / vendor choice
            var model = ReportsController.BuildOperatorwise(from, to, CurrentUserId, null, opId, minAmount, maxAmount, false);
            model.OwnOnly = true;
            return View("~/Views/Reports/OperatorwiseReport.cshtml", model);
        }
    }
}
