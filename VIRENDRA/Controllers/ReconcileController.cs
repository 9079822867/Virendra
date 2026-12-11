using System;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Client change #7: vendor reconciliation. Upload the vendor's report (CSV) for a vendor and date
    /// range; the page lists status / amount mismatches and recharges missing on either side.
    /// Nothing is changed in the database.
    /// </summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
    public class ReconcileController : Controller
    {
        private const int MaxBytes = 20 * 1024 * 1024;

        [HttpGet]
        public ActionResult Index()
        {
            return View(new ReconcileViewModel
            {
                FromDate = DateTime.Today.AddDays(-1), ToDate = DateTime.Today.AddDays(-1),
                Vendors = new ApiWalletRepository().GetApis()
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(int? apiId, DateTime? fromDate, DateTime? toDate, HttpPostedFileBase file, string export)
        {
            var model = new ReconcileViewModel
            {
                ApiId = apiId, FromDate = (fromDate ?? DateTime.Today).Date, ToDate = (toDate ?? fromDate ?? DateTime.Today).Date,
                Vendors = new ApiWalletRepository().GetApis()
            };
            if (model.ToDate < model.FromDate) { var t = model.FromDate; model.FromDate = model.ToDate; model.ToDate = t; }

            if (!(apiId > 0)) ModelState.AddModelError("", "Choose the vendor.");
            else if (file == null || file.ContentLength == 0) ModelState.AddModelError("", "Choose the vendor's report file (CSV).");
            else if (file.ContentLength > MaxBytes) ModelState.AddModelError("", "The file is larger than 20 MB.");
            else if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && !file.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                ModelState.AddModelError("", "Upload a CSV file. In Excel use File > Save As > CSV (Comma delimited).");
            if (!ModelState.IsValid) return View(model);

            try
            {
                model.Result = ReconcileService.Run(apiId.Value, model.FromDate, model.ToDate, file.InputStream);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Reconcile/Index");
                ModelState.AddModelError("", "Could not compare: " + ex.GetBaseException().Message);
                return View(model);
            }

            if (export == "xlsx" && model.Result.Error == null)
            {
                string vendor = model.Vendors.FirstOrDefault(v => v.Id == apiId)?.Name ?? "Vendor";
                var headers = new[] { "Result", "Rec Id", "Date", "Number", "Vendor Txn Id", "Vendor Ref", "Our Amount", "Vendor Amount", "Our Status", "Vendor Status" };
                var rows = model.Result.Lines.Select(l => new object[]
                    { l.Result, l.RecId, l.Date, l.Number, l.VendorTxnId, l.VendorRef, l.OurAmount, l.VendorAmount, l.OurStatus, l.VendorStatusRaw ?? l.VendorStatus });
                return XlsxWriter.File("Reconcile_" + vendor + "_" + model.FromDate.ToString("yyyy-MM-dd") + "_to_" + model.ToDate.ToString("yyyy-MM-dd"),
                                       "Reconcile", headers, rows);
            }
            return View(model);
        }
    }
}
