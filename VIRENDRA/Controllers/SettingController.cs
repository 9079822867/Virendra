using System;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>The logged-in user's own settings: profile and password (all roles).</summary>
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser, RoleConstants.Retailer, RoleConstants.Support)]
    public class SettingController : Controller
    {
        private readonly ProfileRepository _profileRepo = new ProfileRepository();
        private readonly UserRepository    _userRepo    = new UserRepository();

        private int CurrentUserId => (int)Session["UserId"];

        // ── User Profile ────────────────────────────────────────────────────

        [HttpGet]
        public ActionResult UserProfile()
        {
            var model = _profileRepo.GetProfile(CurrentUserId);
            if (model == null) return RedirectToAction("Logout", "Auth");

            LoadStates(model.StateID);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UserProfile(UserProfileViewModel model)
        {
            // Account fields are read-only on this page: always the logged-in user
            var current = _profileRepo.GetProfile(CurrentUserId);
            if (current == null) return RedirectToAction("Logout", "Auth");

            model.Id          = current.Id;
            model.Username    = current.Username;
            model.RoleName    = current.RoleName;
            model.PackageName = current.PackageName;
            model.Balance     = current.Balance;

            if (!ModelState.IsValid)
            {
                LoadStates(model.StateID);
                return View(model);
            }

            try
            {
                _profileRepo.SaveProfile(CurrentUserId, model);
                TempData["SuccessMessage"] = "Profile has been updated.";
                return RedirectToAction("UserProfile");
            }
            catch (Exception)
            {
                ModelState.AddModelError("", "Profile could not be saved. Please try again.");
                LoadStates(model.StateID);
                return View(model);
            }
        }

        // ── Menu layout (per user, overrides Web.config MenuLayout) ─────────

        [HttpGet]
        public ActionResult MenuLayout(string mode, string returnUrl)
        {
            if (mode == "side" || mode == "top")
            {
                Response.Cookies.Add(new HttpCookie("menu_layout", mode)
                {
                    Expires  = DateTime.Now.AddYears(1),
                    HttpOnly = true
                });
            }
            return Url.IsLocalUrl(returnUrl) ? (ActionResult)Redirect(returnUrl) : RedirectToAction("Dashboard", "Home");
        }

        // ── Support contact (profile menu > Support) ────────────────────────
        // Everyone sees the contact card; SuperAdmin/Admin also get the edit form on the same page.

        [HttpGet]
        public ActionResult Support()
        {
            var repo = new SupportRepository();
            bool canEdit = IsAdminRole();
            ViewBag.Display = repo.GetForDisplay();
            ViewBag.CanEdit = canEdit;
            return View(canEdit ? SafeRaw(repo) : new SupportSetting());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin)]
        public ActionResult Support(SupportSetting model, string[] mobileNumbers, string[] whatsAppNumbers)
        {
            var repo = new SupportRepository();

            // The form sends one box per number; store them comma separated.
            model.Mobile   = SupportSetting.Join(mobileNumbers);
            model.WhatsApp = SupportSetting.Join(whatsAppNumbers);
            ModelState.Remove(nameof(SupportSetting.Mobile));
            ModelState.Remove(nameof(SupportSetting.WhatsApp));
            TryValidateModel(model);

            if (ModelState.IsValid)
            {
                try
                {
                    repo.Save(model, CurrentUserId);
                    TempData["SuccessMessage"] = "Support contact saved.";
                    return RedirectToAction("Support");
                }
                catch (Exception ex)
                {
                    ErrorLogger.Log(ex, ErrorLogger.Code, "Setting/Support");
                    ModelState.AddModelError("", "Could not save. Has the SupportSetting table been created (Database/AddSupportSetting.sql)?");
                }
            }
            ViewBag.Display = repo.GetForDisplay();
            ViewBag.CanEdit = true;
            model.TableReady = SafeRaw(repo).TableReady;
            return View(model);
        }

        private static SupportSetting SafeRaw(SupportRepository repo)
        {
            try { return repo.GetRaw(); }
            catch (Exception ex) { ErrorLogger.Log(ex, ErrorLogger.Code, "Setting/Support"); return new SupportSetting { TableReady = false }; }
        }

        private bool IsAdminRole()
        {
            byte role = Session["RoleId"] is byte r ? r : (byte)0;
            return role == RoleConstants.SuperAdmin || role == RoleConstants.Admin;
        }

        // ── Change Password ─────────────────────────────────────────────────

        [HttpGet]
        public ActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string stored = _profileRepo.GetPassword(CurrentUserId);
            if (stored == null)
                return RedirectToAction("Logout", "Auth");

            if (stored != model.CurrentPassword)
            {
                ModelState.AddModelError("CurrentPassword", "Current password doesn't match.");
                return View(new ChangePasswordViewModel());
            }
            if (model.NewPassword == model.CurrentPassword)
            {
                ModelState.AddModelError("NewPassword", "New password must be different from the current one.");
                return View(new ChangePasswordViewModel());
            }

            _profileRepo.UpdatePassword(CurrentUserId, model.NewPassword);
            TempData["SuccessMessage"] = "Password has been changed successfully.";
            return RedirectToAction("ChangePassword");
        }

        // States list = Circle table (same as STC)
        private void LoadStates(int? selected)
        {
            ViewBag.States = _userRepo.GetAllCircles()
                .Select(c => new SelectListItem
                {
                    Value    = c.Id.ToString(),
                    Text     = c.CircleName,
                    Selected = c.Id == selected
                }).ToList();
        }
    }
}
