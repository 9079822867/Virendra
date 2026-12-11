using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Mvc;
using Newtonsoft.Json;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class VendorController : Controller
    {
        private readonly IVendorRepository _vendorRepo;
        private readonly Services.VendorBalanceService _balanceSvc;

        public VendorController(IVendorRepository vendorRepo, Services.VendorBalanceService balanceSvc)
        {
            _vendorRepo = vendorRepo;
            _balanceSvc = balanceSvc;
        }

        // Calls the vendor's BalanceCheck URL and saves the reported balance as ActualBal (vBal).
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult RefreshBalance(int id)
        {
            try
            {
                int userId = Session["UserId"] is int u ? u : 0;
                var r = _balanceSvc.Refresh(id, userId);
                return Json(new { success = r.Ok, message = r.Message, balance = r.Balance });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.GetBaseException().Message });
            }
        }

        public ActionResult Index()
        {
            return View(_vendorRepo.GetAllVendors());
        }

        [HttpGet]
        public ActionResult Create()
        {
            var model = new ApiSource { IsActive = true, StatusCheckTime = 0 };
            model.ApiUrls = _vendorRepo.GetVendorUrls(0);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(ApiSource model, string[] urlType, string[] url,
            string[] method, string[] responseType, string[] postParameter)
        {
            CleanCallbackIps(model);
            if (!ModelState.IsValid)
                return View(model);

            int newId = _vendorRepo.CreateVendor(model);

            var urls = BuildApiUrls(newId, urlType, url, method, responseType, postParameter);
            _vendorRepo.SaveVendorUrls(newId, urls);

            TempData["SuccessMessage"] = "API source created successfully.";
            return RedirectToAction("Index");
        }

        [HttpGet]
        public ActionResult Edit(int id)
        {
            var vendor = _vendorRepo.GetVendorById(id);
            if (vendor == null) return HttpNotFound();
            return View(vendor);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(ApiSource model, string[] urlType, string[] url,
            string[] method, string[] responseType, string[] postParameter)
        {
            CleanCallbackIps(model);
            if (!ModelState.IsValid)
            {
                model.ApiUrls = _vendorRepo.GetVendorUrls(model.Id);
                return View(model);
            }

            _vendorRepo.UpdateVendor(model);

            var urls = BuildApiUrls(model.Id, urlType, url, method, responseType, postParameter);
            _vendorRepo.SaveVendorUrls(model.Id, urls);

            TempData["SuccessMessage"] = "API source updated successfully.";
            return RedirectToAction("Index");
        }

        // "1.2.3.4, 10.0.0.0/24" → "1.2.3.4,10.0.0.0/24"; a bad entry becomes a form error
        private void CleanCallbackIps(ApiSource model)
        {
            string error = Infrastructure.IpWhitelist.NormalizeRanges(model.CallbackIPs, 500, out string clean);
            if (error != null) ModelState.AddModelError(nameof(ApiSource.CallbackIPs), error);
            else
            {
                model.CallbackIPs = clean;
                ModelState.Remove(nameof(ApiSource.CallbackIPs));
            }
        }

        // ── Response setting: how to read status / txn ids out of one URL's response ──

        [HttpGet]
        public ActionResult ResponseSetting(int id)
        {
            var vm = _vendorRepo.GetResponseSetting(id);
            if (vm == null) return HttpNotFound();
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ResponseSetting(int urlId, string rowsJson)
        {
            var vm = _vendorRepo.GetResponseSetting(urlId);
            if (vm == null) return HttpNotFound();

            List<TagValueRow> rows;
            try { rows = JsonConvert.DeserializeObject<List<TagValueRow>>(rowsJson ?? "[]") ?? new List<TagValueRow>(); }
            catch (JsonException)
            {
                TempData["ErrorMessage"] = "Could not read the rows. Please try again.";
                return RedirectToAction("ResponseSetting", new { id = urlId });
            }

            var validTags = new HashSet<int>(vm.Tags.Select(t => t.Id));
            if (rows.Any(r => !validTags.Contains(r.TagId)))
            {
                TempData["ErrorMessage"] = "Every row needs a TagName.";
                return RedirectToAction("ResponseSetting", new { id = urlId });
            }

            _vendorRepo.SaveTagValues(urlId, vm.ApiId, rows, Session["UserId"] as int? ?? 0);

            TempData["SuccessMessage"] = "Response setting saved (" + rows.Count + " rows).";
            return RedirectToAction("ResponseSetting", new { id = urlId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int id)
        {
            _vendorRepo.DeleteVendor(id);
            TempData["SuccessMessage"] = "API source deleted.";
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ToggleActive(int id, bool isActive)
        {
            try
            {
                _vendorRepo.ToggleActive(id, isActive);
                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        // ── Operator-code margin (vendor op-codes + commission) ──────────────

        [HttpGet]
        public ActionResult ApiOpcode(int id)
        {
            var model = _vendorRepo.GetVendorMargins(id);
            if (model == null) return HttpNotFound();

            ViewBag.AmtTypes  = AmtTypeOptions();
            ViewBag.CommTypes = CommTypeOptions();
            return View(model);
        }

        // Posted form-encoded ({ json: "[...]" }) so the page's anti-forgery token goes with it.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ApiOpcode(string json)
        {
            try
            {
                var data = string.IsNullOrWhiteSpace(json)
                    ? null
                    : Newtonsoft.Json.JsonConvert.DeserializeObject<List<OperatorMarginDto>>(json);
                if (data == null || data.Count == 0)
                    return Json(new { success = false, message = "No data received." });

                int apiId  = data[0].ApiId;
                int userId = Session["UserId"] is int uid ? uid : 0;

                _vendorRepo.SaveVendorMargins(apiId, userId, data);
                return Json(new { success = true, message = "Operator codes and commission saved." });
            }
            catch (Exception ex)
            {
                string msg = ex.GetBaseException().Message;
                return Json(new { success = false, message = msg });
            }
        }

        // ── Circle codes (vendor-wise; read by usp_RechargeCreate as @CircleCode) ──

        [HttpGet]
        public ActionResult CircleCode(int id)
        {
            var repo = new VendorExtraRepository();
            string name = repo.GetVendorName(id);
            if (name == null) return HttpNotFound();
            return View(new VendorCircleCodeViewModel { ApiId = id, ApiName = name, Rows = repo.GetCircleCodes(id) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult CircleCode(int id, List<VendorCircleCodeRow> rows)
        {
            var repo = new VendorExtraRepository();
            if (repo.GetVendorName(id) == null) return HttpNotFound();
            try
            {
                repo.SaveCircleCodes(id, rows ?? new List<VendorCircleCodeRow>(), Session["UserId"] is int u ? u : 0);
                TempData["SuccessMessage"] = "Circle codes saved.";
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = "Save failed: " + ex.GetBaseException().Message;
            }
            return RedirectToAction("CircleCode", new { id });
        }

        // ── Vendor KYC documents (files under App_Data, served only through DocumentFile) ──

        [HttpGet]
        public ActionResult Documents(int id)
        {
            var repo = new VendorExtraRepository();
            string name = repo.GetVendorName(id);
            if (name == null) return HttpNotFound();
            return View(new VendorDocumentsViewModel { ApiId = id, ApiName = name, Items = repo.GetDocuments(id) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult UploadDocument(int id, string docType, string remark, System.Web.HttpPostedFileBase file)
        {
            var repo = new VendorExtraRepository();
            if (repo.GetVendorName(id) == null) return HttpNotFound();

            if (!VendorDocument.Types.Contains(docType ?? ""))
            {
                TempData["ErrorMessage"] = "Pick a document type.";
                return RedirectToAction("Documents", new { id });
            }

            string folder = VendorDocument.Folder + "/" + id;
            // Images only; PDF only for the GST certificate (client rule)
            string[] allowed = docType == VendorDocument.GstDocType ? FileStore.DocumentExtensions : FileStore.PhotoExtensions;
            string saved = FileStore.Save(file, folder, allowed, out string error);
            if (saved == null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction("Documents", new { id });
            }

            string original = System.IO.Path.GetFileName(file.FileName ?? "");
            repo.AddDocument(new VendorDocument
            {
                ApiId = id,
                DocType = docType,
                FilePath = saved,
                FileName = original.Length > 200 ? original.Substring(0, 200) : original,
                Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim(),
                AddedById = Session["UserId"] is int u ? u : (int?)null
            });
            TempData["SuccessMessage"] = docType + " uploaded.";
            return RedirectToAction("Documents", new { id });
        }

        [HttpGet]
        public ActionResult DocumentFile(int docId)
        {
            var d = new VendorExtraRepository().GetDocument(docId);
            string path = d == null ? null : FileStore.PathOf(VendorDocument.Folder + "/" + d.ApiId, d.FilePath);
            if (path == null) return HttpNotFound();
            return File(path, FileStore.MimeType(d.FilePath));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult DeleteDocument(int docId)
        {
            var repo = new VendorExtraRepository();
            var d = repo.GetDocument(docId);
            if (d == null) return HttpNotFound();
            repo.DeleteDocument(docId);
            FileStore.TryDelete(VendorDocument.Folder + "/" + d.ApiId, d.FilePath);
            TempData["SuccessMessage"] = d.DocType + " deleted.";
            return RedirectToAction("Documents", new { id = d.ApiId });
        }

        // Commission-relevant amount types (see AmtType table: 5=Discount, 4=Surcharge)
        private static List<SelectListItem> AmtTypeOptions() => new List<SelectListItem>
        {
            new SelectListItem { Value = "5", Text = "Discount"  },
            new SelectListItem { Value = "4", Text = "Surcharge" }
        };

        // Commission types (see CommType table: 1=Flat, 2=Percent, 3=Range)
        private static List<SelectListItem> CommTypeOptions() => new List<SelectListItem>
        {
            new SelectListItem { Value = "2", Text = "Percentage" },
            new SelectListItem { Value = "1", Text = "Flat"       },
            new SelectListItem { Value = "3", Text = "Range"      }
        };

        private List<ApiUrl> BuildApiUrls(int apiSourceId, string[] urlType,
            string[] url, string[] method, string[] responseType, string[] postParameter)
        {
            var list = new List<ApiUrl>();
            if (urlType == null) return list;

            for (int i = 0; i < urlType.Length; i++)
            {
                var apiUrl = new ApiUrl
                {
                    ApiId    = apiSourceId,
                    UrlType  = urlType[i],
                    URL      = url     != null && i < url.Length     ? url[i]          : null,
                    Method   = method  != null && i < method.Length   ? method[i]       : "GET",
                    ResType  = responseType != null && i < responseType.Length ? responseType[i] : "JSON (application/json)",
                    PostData = postParameter != null && i < postParameter.Length ? postParameter[i] : null,
                };

                // CallBack URL (ApiUrlType 4) left blank → auto-generate our own callback endpoint
                if (urlType[i] == "CallBack" && string.IsNullOrWhiteSpace(apiUrl.URL))
                {
                    string callbackId = _vendorRepo.GetCallbackId(apiSourceId);
                    if (string.IsNullOrWhiteSpace(callbackId))
                    {
                        callbackId = GetUniqueAlphaNumeric(12);
                        _vendorRepo.SetCallbackId(apiSourceId, callbackId);
                    }
                    apiUrl.URL = GetApiDomainName() + "service/reccallback/" + callbackId;
                }

                list.Add(apiUrl);
            }
            return list;
        }

        /// <summary>Site root ending in "/" — appSetting "ApiDomainName" if set, else the current request host.</summary>
        private string GetApiDomainName()
        {
            string domain = ConfigurationManager.AppSettings["ApiDomainName"];
            if (string.IsNullOrWhiteSpace(domain))
                domain = Request.Url.GetLeftPart(UriPartial.Authority) + Url.Content("~/");
            return domain.EndsWith("/") ? domain : domain + "/";
        }

        private static string GetUniqueAlphaNumeric(int length)
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var bytes = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);

            var sb = new StringBuilder(length);
            foreach (byte b in bytes)
                sb.Append(chars[b % chars.Length]);
            return sb.ToString();
        }
    }
}
