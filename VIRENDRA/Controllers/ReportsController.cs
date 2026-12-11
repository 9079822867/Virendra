using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class ReportsController : Controller
    {
        [HttpGet]
        public ActionResult OperatorwiseReport(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, DateTime? reportDate, int? opId,
                                               decimal? minAmount, decimal? maxAmount)
        {
            // reportDate kept so old single-day links still work.
            DateTime from = (fromDate ?? reportDate ?? DateTime.Today).Date;
            DateTime to   = (toDate ?? reportDate ?? from).Date;
            return View(BuildOperatorwise(from, to, userId > 0 ? userId : null, apiId > 0 ? apiId : null, opId, minAmount, maxAmount, true));
        }

        /// <summary>Operator Summary model; also used by MyReports/OperatorSummary with the user's own id (no user / vendor lists).</summary>
        public static OperatorwiseReportViewModel BuildOperatorwise(DateTime from, DateTime to, int? userId, int? apiId, int? opId,
                                                                    decimal? minAmount, decimal? maxAmount, bool adminLists)
        {
            if (to < from) { var t = from; from = to; to = t; }
            opId = opId > 0 ? opId : null;
            minAmount = minAmount > 0 ? minAmount : null;
            maxAmount = maxAmount > 0 ? maxAmount : null;
            List<OperatorwiseReportItem> rows = GetOperatorwiseReport(from, to, userId, apiId, opId, minAmount, maxAmount);
            var repo = new DaybookRepository();

            var model = new OperatorwiseReportViewModel
            {
                FromDate = from,
                ToDate = to,
                UserId = userId,
                ApiId = apiId,
                OpId = opId,
                MinAmount = minAmount,
                MaxAmount = maxAmount,
                Users = adminLists ? repo.GetUsers() : new List<LookupOption>(),
                Vendors = adminLists ? repo.GetVendors() : new List<LookupOption>(),
                Operators = repo.GetOperators(),
                Items = rows,
                Total = new OperatorwiseReportItem
                {
                    Operator = "Total",
                    Count = rows.Sum(i => i.Count),
                    Amount = rows.Sum(i => i.Amount),
                    SuccessCount = rows.Sum(i => i.SuccessCount),
                    SuccessAmount = rows.Sum(i => i.SuccessAmount),
                    FailedCount = rows.Sum(i => i.FailedCount),
                    FailedAmount = rows.Sum(i => i.FailedAmount),
                    ProcessingCount = rows.Sum(i => i.ProcessingCount),
                    ProcessingAmount = rows.Sum(i => i.ProcessingAmount),
                    HoldCount = rows.Sum(i => i.HoldCount),
                    HoldAmount = rows.Sum(i => i.HoldAmount),
                    Commission = rows.Sum(i => i.Commission),
                    Surcharge = rows.Sum(i => i.Surcharge)
                }
            };

            return model;
        }

        // ── User-wise operator package (client item #7) ──────────────────────

        [HttpGet]
        public ActionResult UserPackageReport(int? userId, int? opId, int? packageId)
        {
            int? uId = userId > 0 ? userId : null, oId = opId > 0 ? opId : null, pId = packageId > 0 ? packageId : null;
            var repo = new DaybookRepository();
            var model = new UserPackageReportViewModel
            {
                UserId = uId, OpId = oId, PackageId = pId,
                Users = repo.GetUsers(),
                Operators = repo.GetOperators()
            };

            string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
            using (var c = new SqlConnection(cs))
            {
                model.Packages = c.Query<LookupOption>("SELECT Id, PackageName AS Name FROM Package ORDER BY PackageName").ToList();

                // Retailer / API users only (the roles that recharge); one row per user x operator margin.
                // A user without a package (or a package without any margin) still shows one "-" row.
                model.Rows = c.Query<UserPackageRow>(@"
                    SELECT u.Id AS UserId,
                           " + UserDisplay.Sql("u", "up") + @" AS UserName,
                           r.RoleName,
                           p.Id AS PackageId, p.PackageName,
                           pc.OpId, o.Name AS Operator,
                           pc.CommAmt, pc.AmtTypeId, pc.CommTypeId, ISNULL(pc.IsCirclePack, 0) AS IsCirclePack,
                           (SELECT COUNT(*) FROM PackageCommRange pr
                             WHERE pr.PackId = p.Id
                               AND (ISNULL(pr.OpFilter, '') IN ('', 'All') OR pr.OpFilter = CAST(pc.OpId AS VARCHAR(20)))) AS RangeCount
                    FROM [User] u
                    " + UserDisplay.ProfileApply("u", "up") + @"
                    LEFT JOIN [Role] r       ON r.Id = u.RoleId
                    LEFT JOIN Package p      ON p.Id = u.PackageId
                    LEFT JOIN PackageComm pc ON pc.PackId = p.Id AND (@OpId IS NULL OR pc.OpId = @OpId)
                    LEFT JOIN [Operator] o   ON o.Id = pc.OpId
                    WHERE u.RoleId IN (@Api, @Retailer)
                      AND (@UserId    IS NULL OR u.Id = @UserId)
                      AND (@PackageId IS NULL OR u.PackageId = @PackageId)
                      AND (@OpId IS NULL OR pc.OpId IS NOT NULL)
                    ORDER BY UserName, o.Name",
                    new
                    {
                        UserId = uId, OpId = oId, PackageId = pId,
                        Api = (int)RoleConstants.ApiUser, Retailer = (int)RoleConstants.Retailer
                    }).ToList();
            }

            return View(model);
        }

        // ── Commission report: vendor commission, user commission, company profit ──

        [HttpGet]
        public ActionResult CommissionReport(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId, string groupBy)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? from).Date;
            if (to < from) { var t = from; from = to; to = t; }

            groupBy = CommissionReportViewModel.GroupOptions.Contains(groupBy) ? groupBy : "operator";
            int? uId = userId > 0 ? userId : null, aId = apiId > 0 ? apiId : null, oId = opId > 0 ? opId : null;

            var repo = new DaybookRepository();
            return View(new CommissionReportViewModel
            {
                GroupBy = groupBy, FromDate = from, ToDate = to,
                UserId = uId, ApiId = aId, OpId = oId,
                Users = repo.GetUsers(),
                Vendors = repo.GetVendors(),
                Operators = repo.GetOperators(),
                Items = repo.GetCommissionReport(groupBy, from, to, uId, aId, oId)
            });
        }

        // ── Daybooks ─────────────────────────────────────────────────────────

        [HttpGet]
        public ActionResult UserDaybook(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId)
            => Daybook(DaybookMode.User, "User Daybook", "UserDaybook", fromDate, toDate, userId, apiId, opId);

        [HttpGet]
        public ActionResult VendorDaybook(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId)
            => Daybook(DaybookMode.Vendor, "Vendor Daybook", "VendorDaybook", fromDate, toDate, userId, apiId, opId);

        [HttpGet]
        public ActionResult UserOperatorDaybook(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId)
            => Daybook(DaybookMode.UserOperator, "User Operator Daybook", "UserOperatorDaybook", fromDate, toDate, userId, apiId, opId);

        [HttpGet]
        public ActionResult VendorUserOperatorDaybook(DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId)
            => Daybook(DaybookMode.VendorUserOperator, "Vendor User Operator Daybook", "VendorUserOperatorDaybook", fromDate, toDate, userId, apiId, opId);

        private ActionResult Daybook(DaybookMode mode, string title, string action,
            DateTime? fromDate, DateTime? toDate, int? userId, int? apiId, int? opId)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate   ?? from).Date;
            if (to < from) { var t = from; from = to; to = t; }

            var repo = new DaybookRepository();
            var model = new DaybookViewModel
            {
                Mode = mode, Title = title, ActionName = action,
                FromDate = from, ToDate = to,
                UserId = userId, ApiId = apiId, OpId = opId,
                Users = repo.GetUsers(),
                Vendors = repo.GetVendors(),
                Operators = repo.GetOperators(),
                Items = repo.GetDaybook(mode, from, to, userId, apiId, opId)
            };

            return View("Daybook", model);
        }

        // All recharges in the range grouped by operator, split by status
        // (1 Success, 2 Failed + 4 Refund, 3 Processing, 5 Hold).
        // Commission/surcharge only from successful rows; a negative Recharge_Commision is a surcharge.
        private static List<OperatorwiseReportItem> GetOperatorwiseReport(DateTime from, DateTime to, int? userId, int? apiId, int? opId,
            decimal? minAmount = null, decimal? maxAmount = null)
        {
            const string sql = @"
                SELECT
                    ROW_NUMBER() OVER (ORDER BY SUM(r.Amount) DESC) AS SrNo,
                    ISNULL(o.Name, '-') AS Operator,
                    COUNT(*)                                                         AS Count,
                    ISNULL(SUM(r.Amount), 0)                                         AS Amount,
                    SUM(CASE WHEN r.StatusId = 1 THEN 1 ELSE 0 END)                  AS SuccessCount,
                    SUM(CASE WHEN r.StatusId = 1 THEN r.Amount ELSE 0 END)           AS SuccessAmount,
                    SUM(CASE WHEN r.StatusId IN (2, 4) THEN 1 ELSE 0 END)            AS FailedCount,
                    SUM(CASE WHEN r.StatusId IN (2, 4) THEN r.Amount ELSE 0 END)     AS FailedAmount,
                    SUM(CASE WHEN r.StatusId = 3 THEN 1 ELSE 0 END)                  AS ProcessingCount,
                    SUM(CASE WHEN r.StatusId = 3 THEN r.Amount ELSE 0 END)           AS ProcessingAmount,
                    SUM(CASE WHEN r.StatusId = 5 THEN 1 ELSE 0 END)                  AS HoldCount,
                    SUM(CASE WHEN r.StatusId = 5 THEN r.Amount ELSE 0 END)           AS HoldAmount,
                    SUM(CASE WHEN r.StatusId = 1 AND ISNULL(r.Recharge_Commision, 0) > 0 THEN r.Recharge_Commision ELSE 0 END)  AS Commission,
                    SUM(CASE WHEN r.StatusId = 1 AND ISNULL(r.Recharge_Commision, 0) < 0 THEN -r.Recharge_Commision ELSE 0 END) AS Surcharge
                FROM Recharge r WITH (NOLOCK)
                LEFT JOIN [Operator] o ON o.Id = r.OpId
                WHERE r.RequestTime >= @From AND r.RequestTime < DATEADD(DAY, 1, @To)
                  AND (@UserId IS NULL OR r.UserId = @UserId)
                  AND (@ApiId  IS NULL OR r.ApiId  = @ApiId)
                  AND (@OpId   IS NULL OR r.OpId   = @OpId)
                  AND (@MinAmt IS NULL OR r.Amount >= @MinAmt)
                  AND (@MaxAmt IS NULL OR r.Amount <= @MaxAmt)
                GROUP BY o.Name
                ORDER BY SUM(r.Amount) DESC";

            string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");

            using (var c = new SqlConnection(cs))
                return c.Query<OperatorwiseReportItem>(sql, new { From = from, To = to, UserId = userId, ApiId = apiId, OpId = opId, MinAmt = minAmount, MaxAmt = maxAmount }).ToList();
        }
    }
}
