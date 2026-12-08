using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Balance Sheet (client item #17): vendor / user / bank closing balances, total difference,
    /// vendor billing, user wallet amount, commission, company profit and extra expenses.
    /// Money figures only, so Super Admin and Admin (not Support).
    /// </summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class BalanceSheetController : Controller
    {
        private readonly BalanceSheetRepository _repo = new BalanceSheetRepository();

        private int CurrentUserId => Session["UserId"] as int? ?? 0;

        [HttpGet]
        public ActionResult Index(DateTime? fromDate, DateTime? toDate)
        {
            DateTime from = (fromDate ?? DateTime.Today).Date;
            DateTime to   = (toDate ?? from).Date;
            if (to < from) { var t = from; from = to; to = t; }
            if ((to - from).TotalDays > 366)
            {
                TempData["ErrorMessage"] = "Choose a period of one year or less.";
                from = to.AddDays(-366);
            }

            try
            {
                return View(_repo.Build(from, to));
            }
            catch (SqlException ex) when (ex.Number == 208)   // invalid object name
            {
                TempData["ErrorMessage"] = "Balance Sheet tables are missing: run Database/AddBalanceSheet.sql on the database.";
                return View(new BalanceSheetViewModel { FromDate = from, ToDate = to });
            }
        }

        /// <summary>Bank closing balances for one day. Form fields: bal_{bankAccountId}; blank = not changed.</summary>
        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult SaveBankBalances(DateTime balDate, DateTime? fromDate, FormCollection form)
        {
            var back = new { fromDate = (fromDate ?? balDate).ToString("yyyy-MM-dd"), toDate = balDate.ToString("yyyy-MM-dd") };
            if (balDate.Date > DateTime.Today)
            {
                TempData["ErrorMessage"] = "Bank balance cannot be entered for a future date.";
                return RedirectToAction("Index", back);
            }

            var balances = new Dictionary<int, decimal>();
            foreach (string key in form.AllKeys)
            {
                if (key == null || !key.StartsWith("bal_", StringComparison.Ordinal)) continue;
                string raw = (form[key] ?? "").Trim();
                if (raw.Length == 0) continue;

                if (!int.TryParse(key.Substring(4), out int bankId) ||
                    !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal bal) ||
                    Math.Abs(bal) > 10000000000m)
                {
                    TempData["ErrorMessage"] = "Enter a valid amount for every bank (" + raw + ").";
                    return RedirectToAction("Index", back);
                }
                balances[bankId] = Math.Round(bal, 2);
            }

            if (balances.Count == 0)
            {
                TempData["ErrorMessage"] = "Enter at least one bank balance.";
                return RedirectToAction("Index", back);
            }

            int n = _repo.SaveBankBalances(balDate, balances, CurrentUserId);
            TempData["SuccessMessage"] = $"Bank closing balance saved for {n} account(s) on {balDate:dd MMM yyyy}.";
            return RedirectToAction("Index", back);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult AddExpense(ExtraExpense model, DateTime? fromDate, DateTime? toDate)
        {
            var back = new
            {
                fromDate = (fromDate ?? model.ExpDate).ToString("yyyy-MM-dd"),
                toDate   = (toDate ?? model.ExpDate).ToString("yyyy-MM-dd")
            };

            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Category))
            {
                TempData["ErrorMessage"] = "Enter the expense date, type and an amount above 0.";
                return RedirectToAction("Index", back);
            }
            if (model.ExpDate.Date > DateTime.Today)
            {
                TempData["ErrorMessage"] = "Expense date cannot be in the future.";
                return RedirectToAction("Index", back);
            }

            _repo.AddExpense(model, CurrentUserId);
            TempData["SuccessMessage"] = $"Expense '{model.Category.Trim()}' of ₹{model.Amount:N2} added.";
            return RedirectToAction("Index", back);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult DeleteExpense(int id, DateTime? fromDate, DateTime? toDate)
        {
            bool ok = _repo.DeleteExpense(id, CurrentUserId);
            if (ok) TempData["SuccessMessage"] = "Expense removed.";
            else    TempData["ErrorMessage"]   = "Expense not found.";
            return RedirectToAction("Index", new { fromDate = fromDate?.ToString("yyyy-MM-dd"), toDate = toDate?.ToString("yyyy-MM-dd") });
        }
    }
}
