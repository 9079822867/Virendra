using System;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Hosting;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Invoices.
    ///  - Customers with a GST number: monthly GST invoice of their wallet billing (Index / Download / Print).
    ///  - Admin: all customer invoices per month (Customers, Issue, IssueAll, Cancel), seller details
    ///    (Settings), and vendor purchase invoices uploaded month by month (Vendor, Upload, VendorFile, DeleteVendor).
    /// </summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class InvoiceController : Controller
    {
        private const int MaxVendorFileBytes = 4 * 1024 * 1024;   // stays under the default 4 MB request limit
        private static readonly string[] VendorExts = { ".pdf", ".jpg", ".jpeg", ".png" };

        private readonly InvoiceRepository _repo = new InvoiceRepository();

        private int  CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);
        private bool IsAdmin
        {
            get
            {
                byte r = Session["RoleId"] is byte b ? b : (byte)0;
                return r == RoleConstants.SuperAdmin || r == RoleConstants.Admin;
            }
        }

        // ── Customer ─────────────────────────────────────────────────────────

        /// <summary>My GST invoices: billing of the last 12 months with download buttons.</summary>
        [HttpGet]
        public ActionResult Index()
        {
            var vm = new CustomerInvoicePageViewModel();
            try
            {
                vm.GSTNumber = _repo.GetUserGst(CurrentUserId);
                if (vm.GSTNumber != null) vm.Months = _repo.GetUserBilling(CurrentUserId);
            }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); }
            return View(vm);
        }

        /// <summary>Issues the month's invoice the first time (numbers are assigned once) and opens it for printing.</summary>
        [HttpGet]
        public ActionResult Download(string month)
        {
            if (!TryMonth(month, out DateTime m)) return RedirectToAction("Index");

            var inv = _repo.Issue(CurrentUserId, m, CurrentUserId, out string error);
            if (inv == null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction("Index");
            }
            return RedirectToAction("Print", new { id = inv.Id, print = 1 });
        }

        /// <summary>Printable tax invoice (Save as PDF from the print dialog). Owner or admin only.</summary>
        [HttpGet]
        public ActionResult Print(int id, int? print)
        {
            var inv = _repo.GetInvoice(id);
            if (inv == null) return HttpNotFound();
            if (!IsAdmin && inv.UserId != CurrentUserId) return new HttpStatusCodeResult(403);

            return View(new InvoicePrintViewModel
            {
                Invoice       = inv,
                Seller        = _repo.GetSetting(),
                AmountInWords = AmountInWords.Rupees(inv.TotalAmount),
                AutoPrint     = print == 1
            });
        }

        // ── Admin: customer invoices ─────────────────────────────────────────

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Customers(string month, int? userId)
        {
            DateTime m = TryMonth(month, out DateTime parsed) ? parsed
                       : InvoiceRepository.MonthStart(DateTime.Today).AddMonths(-1);   // default: last month
            int? uId = userId > 0 ? userId : null;

            var vm = new AdminCustomerInvoiceViewModel { Month = m, UserId = uId };
            try
            {
                vm.Rows = _repo.GetMonthBilling(m, uId);
                vm.SettingsComplete = _repo.GetSetting().IsComplete;
            }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); }

            ViewBag.UserList = UserDisplay.GetUsers()
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Name, Selected = x.Id == uId }).ToList();
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Issue(int userId, string month)
        {
            if (TryMonth(month, out DateTime m))
            {
                var inv = _repo.Issue(userId, m, CurrentUserId, out string error);
                if (inv == null) TempData["ErrorMessage"] = error;
                else TempData["SuccessMessage"] = "Invoice " + inv.InvoiceNo + " issued.";
            }
            return RedirectToAction("Customers", new { month });
        }

        /// <summary>Issues every missing invoice of the month (GST customers with billing).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult IssueAll(string month)
        {
            if (!TryMonth(month, out DateTime m)) return RedirectToAction("Customers");

            int done = 0; string lastError = null;
            foreach (var r in _repo.GetMonthBilling(m, null).Where(r => r.InvoiceId == null && r.Billing > 0 && r.GSTNumber != null))
            {
                if (_repo.Issue(r.UserId, m, CurrentUserId, out string error) != null) done++;
                else lastError = error;
            }
            TempData["SuccessMessage"] = done + " invoice(s) issued for " + m.ToString("MMM yyyy") + "." +
                                         (lastError != null ? " Some were skipped: " + lastError : "");
            return RedirectToAction("Customers", new { month });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Cancel(int id, string month)
        {
            var inv = _repo.GetInvoice(id);
            if (inv == null) return HttpNotFound();
            _repo.Cancel(id, CurrentUserId);
            TempData["SuccessMessage"] = "Invoice " + inv.InvoiceNo + " cancelled. The month can be issued again (new number).";
            return RedirectToAction("Customers", new { month = month ?? inv.InvMonth.ToString("yyyy-MM") });
        }

        // ── Admin: seller settings ───────────────────────────────────────────

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Settings()
        {
            InvoiceSetting s;
            try { s = _repo.GetSetting(); }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); s = new InvoiceSetting(); }
            return View(s);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Settings(InvoiceSetting model)
        {
            if (!ModelState.IsValid) return View(model);
            _repo.SaveSetting(model, CurrentUserId);
            TempData["SuccessMessage"] = "Invoice settings saved. New invoices use them; issued invoices keep their amounts.";
            return RedirectToAction("Settings");
        }

        // ── Admin: vendor invoices ───────────────────────────────────────────

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Vendor(string month, int? apiId)
        {
            DateTime m = TryMonth(month, out DateTime parsed) ? parsed
                       : InvoiceRepository.MonthStart(DateTime.Today).AddMonths(-1);
            int? aId = apiId > 0 ? apiId : null;

            var vm = new VendorInvoicePageViewModel { Month = m, ApiId = aId };
            try
            {
                vm.Items   = _repo.GetVendorInvoices(m, aId);
                vm.Vendors = _repo.GetVendorMonthStatus(m);
            }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); }
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Upload(VendorInvoice model, string month, HttpPostedFileBase file)
        {
            string back = month;
            if (!TryMonth(month, out DateTime m)) { TempData["ErrorMessage"] = "Pick the month."; return RedirectToAction("Vendor"); }
            if (model.ApiId <= 0) { TempData["ErrorMessage"] = "Pick the vendor."; return RedirectToAction("Vendor", new { month = back }); }

            string err = CheckFile(file, out byte[] data, out string ext);
            if (err != null) { TempData["ErrorMessage"] = err; return RedirectToAction("Vendor", new { month = back }); }

            string fileName = Guid.NewGuid().ToString("N") + ext;
            try
            {
                Directory.CreateDirectory(VendorFolder);
                System.IO.File.WriteAllBytes(Path.Combine(VendorFolder, fileName), data);

                model.InvMonth     = m;
                model.FileName     = fileName;
                model.OriginalName = Path.GetFileName(file.FileName);
                model.AddedById    = CurrentUserId;
                if (model.TotalAmount == null && model.TaxableAmount.HasValue)
                    model.TotalAmount = model.TaxableAmount + (model.GstAmount ?? 0);
                _repo.AddVendorInvoice(model);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.Web, "Invoice/Upload");
                TryDelete(Path.Combine(VendorFolder, fileName));
                TempData["ErrorMessage"] = "Upload failed: " + ex.GetBaseException().Message;
                return RedirectToAction("Vendor", new { month = back });
            }

            TempData["SuccessMessage"] = "Vendor invoice uploaded for " + m.ToString("MMM yyyy") + ".";
            return RedirectToAction("Vendor", new { month = back });
        }

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult VendorFile(int id, int? download)
        {
            var v = _repo.GetVendorInvoice(id);
            if (v == null || string.IsNullOrEmpty(v.FileName) || v.FileName.IndexOfAny(new[] { '/', '\\' }) >= 0)
                return HttpNotFound();

            string path = Path.Combine(VendorFolder, v.FileName);
            if (!System.IO.File.Exists(path)) return HttpNotFound();

            Response.Cache.SetCacheability(HttpCacheability.Private);
            Response.Cache.SetNoStore();
            string name = v.OriginalName ?? v.FileName;
            return download == 1 ? File(path, KycService.MimeType(path), name) : File(path, KycService.MimeType(path));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult DeleteVendor(int id, string month)
        {
            var v = _repo.GetVendorInvoice(id);
            if (v == null) return HttpNotFound();
            _repo.DeleteVendorInvoice(id);
            if (!string.IsNullOrEmpty(v.FileName) && v.FileName.IndexOfAny(new[] { '/', '\\' }) < 0)
                TryDelete(Path.Combine(VendorFolder, v.FileName));
            TempData["SuccessMessage"] = "Vendor invoice deleted.";
            return RedirectToAction("Vendor", new { month = month ?? v.InvMonth.ToString("yyyy-MM") });
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static string VendorFolder => HostingEnvironment.MapPath("~/App_Data/VendorInvoices");

        /// <summary>"yyyy-MM" (input type=month) → first day of that month.</summary>
        private static bool TryMonth(string s, out DateTime month)
        {
            month = default(DateTime);
            if (string.IsNullOrWhiteSpace(s)) return false;
            if (!DateTime.TryParseExact(s.Trim(), "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out DateTime d))
                return false;
            month = new DateTime(d.Year, d.Month, 1);
            return true;
        }

        private static string CheckFile(HttpPostedFileBase file, out byte[] data, out string ext)
        {
            data = null;
            ext  = Path.GetExtension(file?.FileName ?? "").ToLowerInvariant();
            if (file == null || file.ContentLength == 0) return "Choose the invoice file.";
            if (file.ContentLength > MaxVendorFileBytes) return "File must be 4 MB or smaller.";
            if (!VendorExts.Contains(ext)) return "Only PDF, JPG or PNG files are allowed.";

            using (var ms = new MemoryStream())
            {
                file.InputStream.CopyTo(ms);
                data = ms.ToArray();
            }
            // Magic bytes, so a renamed file can't pass as a document
            bool ok = data.Length > 4 && (
                ext == ".pdf" ? data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46 :
                ext == ".png" ? data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 :
                                data[0] == 0xFF && data[1] == 0xD8);
            return ok ? null : "The file content does not match its type.";
        }

        private static void TryDelete(string path)
        {
            try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { }
        }

        private static string LoadError(Exception ex)
        {
            string msg = ex.GetBaseException().Message;
            return msg.IndexOf("Invoice", StringComparison.OrdinalIgnoreCase) >= 0
                ? "Invoice tables are missing: run Database/AddInvoiceTables.sql on the database."
                : "Failed to load: " + msg;
        }
    }
}
