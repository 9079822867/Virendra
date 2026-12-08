using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Portal notifications. Admins manage them (Index / Create / Edit / Toggle / Delete);
    /// every logged-in user sees theirs in the top-menu bell (Bell child action), on the
    /// "My notifications" page (Mine) and as a pop-up when IsPopup is set.
    /// </summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class NotificationController : Controller
    {
        private readonly NotificationRepository _repo = new NotificationRepository();

        private int  CurrentUserId => Convert.ToInt32(Session["UserId"] ?? 0);
        private byte CurrentRoleId => Session["RoleId"] is byte r ? r : (byte)0;

        // ── Admin: manage ────────────────────────────────────────────────────

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Index(string searchText, string status)
        {
            ViewBag.SearchText = searchText;
            ViewBag.Status     = status;

            var rows = new System.Collections.Generic.List<PortalNotification>();
            try { rows = _repo.GetAll(searchText, status); }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); }
            return View(rows);
        }

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Create()
        {
            PopulateLists();
            return View("Form", new PortalNotification());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Create(PortalNotification model, HttpPostedFileBase image)
        {
            model.ImagePath = null;
            Validate(model);
            string saved = SaveImage(image);
            CheckContent(model, saved != null);
            if (!ModelState.IsValid)
            {
                FileStore.TryDelete(PortalNotification.ImageFolder, saved);
                PopulateLists();
                return View("Form", model);
            }

            model.ImagePath = saved;
            _repo.Create(Clean(model), CurrentUserId);
            TempData["SuccessMessage"] = "Notification \"" + model.Title + "\" published.";
            return RedirectToAction("Index");
        }

        [HttpGet]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Edit(int id)
        {
            var n = _repo.GetById(id);
            if (n == null) return HttpNotFound();
            PopulateLists();
            return View("Form", n);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Edit(int id, PortalNotification model, HttpPostedFileBase image,
            bool resetReads = false, bool removeImage = false)
        {
            var existing = _repo.GetById(id);
            if (existing == null) return HttpNotFound();
            model.Id = id;
            model.ImagePath = existing.ImagePath;   // never taken from the form

            Validate(model);
            string saved = SaveImage(image);
            CheckContent(model, saved != null || (!removeImage && !string.IsNullOrEmpty(existing.ImagePath)));
            if (!ModelState.IsValid)
            {
                FileStore.TryDelete(PortalNotification.ImageFolder, saved);
                PopulateLists();
                return View("Form", model);
            }

            if (saved != null || removeImage)
            {
                FileStore.TryDelete(PortalNotification.ImageFolder, existing.ImagePath);
                model.ImagePath = saved;
            }
            _repo.Update(Clean(model), CurrentUserId, resetReads);
            TempData["SuccessMessage"] = "Notification \"" + model.Title + "\" updated.";
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Toggle(int id)
        {
            var n = _repo.GetById(id);
            if (n == null) return HttpNotFound();
            _repo.SetActive(id, !n.IsActive, CurrentUserId);
            TempData["SuccessMessage"] = "\"" + n.Title + "\" " + (n.IsActive ? "deactivated." : "activated.");
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Delete(int id)
        {
            var n = _repo.GetById(id);
            if (n == null) return HttpNotFound();
            _repo.Delete(id);
            FileStore.TryDelete(PortalNotification.ImageFolder, n.ImagePath);
            TempData["SuccessMessage"] = "\"" + n.Title + "\" deleted.";
            return RedirectToAction("Index");
        }

        // ── Portal: every logged-in user ─────────────────────────────────────

        /// <summary>Top-menu bell + pop-ups; rendered by the dashboard layout on every page.</summary>
        [ChildActionOnly]
        public ActionResult Bell()
        {
            var vm = new NotificationBellViewModel();
            try
            {
                var all   = _repo.GetForUser(CurrentUserId, CurrentRoleId);
                vm.Unread = all.Count(n => !n.IsRead);
                vm.Items  = all.Take(6).ToList();
                // Unread pop-ups show until closed; "every login" ones also show once per login session.
                var shown = Session["NotifPopupsShown"] as HashSet<int> ?? new HashSet<int>();
                vm.Popups = all.Where(n => n.IsPopup && (!n.IsRead || (n.ShowEveryLogin && !shown.Contains(n.Id))))
                               .Take(3).ToList();
                foreach (var n in vm.Popups.Where(p => p.ShowEveryLogin)) shown.Add(n.Id);
                Session["NotifPopupsShown"] = shown;
            }
            catch
            {
                // Table not created yet, or DB hiccup: the bell must never break the page.
            }
            return PartialView("_Bell", vm);
        }

        /// <summary>Scrolling ticker bar (IsMarquee) above the page content; nothing when none is live.</summary>
        [ChildActionOnly]
        public ActionResult Marquee()
        {
            var items = new System.Collections.Generic.List<PortalNotification>();
            try { items = _repo.GetForUser(CurrentUserId, CurrentRoleId).Where(n => n.IsMarquee).ToList(); }
            catch { /* the ticker must never break the page */ }
            return PartialView("_Marquee", items);
        }

        /// <summary>Photo banners (IsBanner) as a slider at the top of the dashboard; nothing when none is live.</summary>
        [ChildActionOnly]
        public ActionResult Banners()
        {
            var items = new System.Collections.Generic.List<PortalNotification>();
            try { items = _repo.GetForUser(CurrentUserId, CurrentRoleId).Where(n => n.IsBanner && n.ImageUrl != null).ToList(); }
            catch { /* the banner must never break the dashboard */ }
            return PartialView("_Banners", items);
        }

        [HttpGet]
        public ActionResult Mine()
        {
            var rows = new System.Collections.Generic.List<PortalNotification>();
            try { rows = _repo.GetForUser(CurrentUserId, CurrentRoleId); }
            catch (Exception ex) { TempData["ErrorMessage"] = LoadError(ex); }
            return View(rows);
        }

        /// <summary>Marks one (id) or all visible notifications as read for the current user.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult MarkRead(int? id)
        {
            try
            {
                _repo.MarkRead(CurrentUserId, CurrentRoleId, id);
                return Json(new { ok = true, unread = _repo.CountUnread(CurrentUserId, CurrentRoleId) });
            }
            catch (Exception ex)
            {
                return Json(new { ok = false, message = ex.GetBaseException().Message });
            }
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private void Validate(PortalNotification m)
        {
            if (!PortalNotification.Types.Contains(m.NotifyType ?? ""))
                ModelState.AddModelError("NotifyType", "Pick a type.");
            if (m.StartDate.HasValue && m.EndDate.HasValue && m.EndDate < m.StartDate)
                ModelState.AddModelError("EndDate", "\"Show until\" must be after \"Show from\".");
        }

        // A text notification needs a message; a pamphlet / banner can be just the photo.
        private void CheckContent(PortalNotification m, bool hasPhoto)
        {
            if (!hasPhoto && string.IsNullOrWhiteSpace(m.Message))
                ModelState.AddModelError("Message", "Write a message, or upload a pamphlet / banner photo.");
            if (m.IsBanner && !hasPhoto)
                ModelState.AddModelError("ImagePath", "A dashboard banner needs a photo.");
        }

        // Optional banner/photo; a bad file adds a model error and returns null.
        private string SaveImage(HttpPostedFileBase image)
        {
            if (image == null || image.ContentLength == 0) return null;
            string name = FileStore.Save(image, PortalNotification.ImageFolder, FileStore.ImageExtensions, out string error);
            if (name == null) ModelState.AddModelError("ImagePath", "Photo: " + error);
            return name;
        }

        private static PortalNotification Clean(PortalNotification m)
        {
            m.Title        = m.Title.Trim();
            m.Message      = (m.Message ?? "").Trim();
            m.TargetRoleId = m.TargetRoleId > 0 ? m.TargetRoleId : null;
            m.TargetUserId = m.TargetUserId > 0 ? m.TargetUserId : null;
            return m;
        }

        private void PopulateLists()
        {
            ViewBag.Roles = _repo.GetRoles();
            ViewBag.Users = UserDisplay.GetUsers();
        }

        private static string LoadError(Exception ex)
        {
            string msg = ex.GetBaseException().Message;
            return msg.IndexOf("PortalNotification", StringComparison.OrdinalIgnoreCase) >= 0
                ? "Notification table is missing: run Database/AddPortalNotification.sql on the database."
                : "Failed to load: " + msg;
        }
    }
}
