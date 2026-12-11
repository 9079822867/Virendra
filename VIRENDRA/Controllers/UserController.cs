using System;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    [RoleAuthorize(RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.Support)]
    public class UserController : Controller
    {
        // Roles whose users can own child users (be picked as ParentID).
        private static readonly byte[] ParentRoleIds =
            { RoleConstants.SuperAdmin, RoleConstants.Admin, RoleConstants.ApiUser };

        private readonly IUserRepository    _userRepository;
        private readonly IPackageRepository _packageRepository;

        private readonly ProfileRepository _profileRepo = new ProfileRepository();

        public UserController(IUserRepository userRepository, IPackageRepository packageRepository)
        {
            _userRepository    = userRepository;
            _packageRepository = packageRepository;
        }

        public ActionResult Index()
        {
            return View(_userRepository.GetAllUsers());
        }

        // Only users who still have an outstanding (credit) balance due.
        public ActionResult Outstanding()
        {
            var users = _userRepository.GetAllUsers()
                .Where(u => (u.UserOutStandingBal ?? 0) > 0)
                .OrderByDescending(u => u.UserOutStandingBal)
                .ToList();
            return View(users);
        }

        public ActionResult Details(int? id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            User user = _userRepository.GetUserById(id.Value);

            if (user == null || user.IsDeleted)
            {
                return HttpNotFound();
            }

            return View(user);
        }

        public ActionResult Create()
        {
            PopulateLists(null, null, null);
            return View(BuildNewUser());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(User user)
        {
            if (string.IsNullOrWhiteSpace(user.Username))
            {
                ModelState.AddModelError("Username", "Username is required.");
            }

            if (string.IsNullOrWhiteSpace(user.Password))
            {
                ModelState.AddModelError("Password", "Password is required.");
            }

            if (user.RoleId == null)
            {
                ModelState.AddModelError("RoleId", "Role is required.");
            }

            ValidateParent(user.ParentID, null);
            ValidateRole(user.RoleId);
            user.LoginIP = CleanIpList(user.LoginIP);

            if (!string.IsNullOrWhiteSpace(user.Username) &&
                _userRepository.GetUserByUsername(user.Username.Trim()) != null)
            {
                ModelState.AddModelError("Username", "Username already exists.");
            }

            if (!ModelState.IsValid)
            {
                PopulateLists(user.RoleId, user.PackageId, user.ParentID);
                return View(user);
            }

            user.Username = user.Username.Trim();
            user.Password = user.Password.Trim();
            user.AddedDate = DateTime.Now;
            user.AddedById = CurrentUserId();
            user.RetryCount = 0;
            user.IsDeleted = false;

            int newId;
            try
            {
                newId = _userRepository.CreateUser(user);
            }
            catch (SqlException ex)
            {
                ModelState.AddModelError("", "Could not create user: " + ex.Message);
                PopulateLists(user.RoleId, user.PackageId, user.ParentID);
                return View(user);
            }

            // The user exists now: a profile failure must not send the admin back to re-create it.
            try
            {
                _profileRepo.SaveProfile(newId, user.Profile ?? new UserProfileViewModel(), CurrentUserId());
                if (user.BalanceLock > 0)
                    _profileRepo.SetBalanceLock(newId, user.BalanceLock, CurrentUserId() ?? newId);
            }
            catch (SqlException ex)
            {
                TempData["ErrorMessage"] = "User created, but the profile could not be saved: " + ex.Message +
                                           " Open Edit to fill it in.";
                return RedirectToAction("Index");
            }

            TempData["SuccessMessage"] = "User created successfully.";

            return RedirectToAction("Index");
        }

        public ActionResult Edit(int? id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            User user = _userRepository.GetUserById(id.Value);

            if (user == null || user.IsDeleted)
            {
                return HttpNotFound();
            }
            if (!CanManage(user)) return Forbidden();

            user.Profile = _profileRepo.GetProfile(user.Id) ?? new UserProfileViewModel();
            user.BalanceLock = _profileRepo.GetBalanceLock(user.Id);
            PopulateLists(user.RoleId, user.PackageId, user.ParentID, user.Id);
            return View(user);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(int id, User model)
        {
            User user = _userRepository.GetUserById(id);

            if (user == null || user.IsDeleted)
            {
                return HttpNotFound();
            }
            if (!CanManage(user)) return Forbidden();

            if (string.IsNullOrWhiteSpace(model.Username))
            {
                ModelState.AddModelError("Username", "Username is required.");
            }

            User sameUsernameUser = _userRepository.GetUserByUsername((model.Username ?? string.Empty).Trim());
            if (sameUsernameUser != null && sameUsernameUser.Id != id)
            {
                ModelState.AddModelError("Username", "Username already exists.");
            }

            if (model.RoleId == null)
            {
                ModelState.AddModelError("RoleId", "Role is required.");
            }
            ValidateRole(model.RoleId);
            model.LoginIP = CleanIpList(model.LoginIP);

            // Keeping the existing parent is always allowed, even if it is no longer eligible.
            if (model.ParentID != user.ParentID)
            {
                ValidateParent(model.ParentID, id);
            }

            if (!ModelState.IsValid)
            {
                model.Id = id;
                PopulateLists(model.RoleId, model.PackageId, model.ParentID, id);
                return View(model);
            }

            user.Username = model.Username.Trim();

            if (!string.IsNullOrWhiteSpace(model.Password))
            {
                user.Password = model.Password.Trim();
            }

            user.RoleId = model.RoleId;
            user.IsActive = model.IsActive;
            user.IsLocked = model.IsLocked;
            user.PackageId = model.PackageId;
            // UserBal / UserOutStandingBal are ledger-driven (TxnLedger trigger, Add Money);
            // they are shown on the form but never written from it.
            user.ParentID = model.ParentID;
            user.LoginIP = model.LoginIP;
            user.CallbackURL = model.CallbackURL;
            user.ComplainCallbackURL = model.ComplainCallbackURL;
            user.UserPin = model.UserPin;
            user.IsComm = model.IsComm;
            user.IsOtpCheck = model.IsOtpCheck;
            user.IsJioActiveHigh = model.IsJioActiveHigh;
            user.UpdatedDate = DateTime.Now;
            user.UpdatedById = CurrentUserId();

            try
            {
                _userRepository.UpdateUser(user);
                _profileRepo.SaveProfile(id, model.Profile ?? new UserProfileViewModel(), CurrentUserId());
                _profileRepo.SetBalanceLock(id, model.BalanceLock, CurrentUserId() ?? id);
                LoginRateLimiter.LoginSucceeded(user.Username);   // admin saved the user: lift a wrong-password block
            }
            catch (SqlException ex)
            {
                ModelState.AddModelError("", "Could not update user: " + ex.Message);
                model.Id = id;
                PopulateLists(model.RoleId, model.PackageId, model.ParentID, id);
                return View(model);
            }

            TempData["SuccessMessage"] = "User updated successfully.";

            return RedirectToAction("Index");
        }

        public ActionResult Delete(int? id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            User user = _userRepository.GetUserById(id.Value);

            if (user == null || user.IsDeleted)
            {
                return HttpNotFound();
            }
            if (!CanManage(user)) return Forbidden();

            return View(user);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteConfirmed(int id)
        {
            User user = _userRepository.GetUserById(id);
            if (user == null || user.IsDeleted)
            {
                return HttpNotFound();
            }
            if (!CanManage(user)) return Forbidden();
            if (user.Id == CurrentUserId())
            {
                TempData["ErrorMessage"] = "You cannot delete your own account.";
                return RedirectToAction("Index");
            }

            _userRepository.DeleteUser(id);
            TempData["SuccessMessage"] = "User deleted successfully.";

            return RedirectToAction("Index");
        }

        private static User BuildNewUser()
        {
            return new User
            {
                IsActive = true,
                IsComm = true,
                IsOtpCheck = false,
                UserBal = 0,
                UserOutStandingBal = 0
            };
        }

        private int? CurrentUserId()
        {
            return Session["UserId"] == null ? (int?)null : Convert.ToInt32(Session["UserId"]);
        }

        private bool IsSuperAdmin => Session["RoleId"] is byte r && r == RoleConstants.SuperAdmin;

        // Admin may not touch SuperAdmin accounts (no password reset, role change or delete).
        private bool CanManage(User target) => IsSuperAdmin || target.RoleId != RoleConstants.SuperAdmin;

        // Only a SuperAdmin can create or promote a SuperAdmin.
        private void ValidateRole(byte? roleId)
        {
            if (roleId == RoleConstants.SuperAdmin && !IsSuperAdmin)
                ModelState.AddModelError("RoleId", "Only a Super Admin can assign the Super Admin role.");
        }

        private ActionResult Forbidden() => View("Unauthorized");

        // API IP whitelist: empty = any IP; otherwise valid IPs, comma-separated
        private string CleanIpList(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string error = IpWhitelist.Normalize(input, out string list);
            if (error != null) ModelState.AddModelError("LoginIP", error);
            return error == null ? list : input;
        }

        // ParentID is optional; when given it must be an active, non-deleted
        // SuperAdmin / Admin / API User, and never the user being edited.
        private void ValidateParent(int? parentId, int? editingUserId)
        {
            if (parentId == null) return;

            if (parentId == editingUserId)
            {
                ModelState.AddModelError("ParentID", "A user cannot be their own parent.");
                return;
            }

            if (!_userRepository.GetParentUserOptions(ParentRoleIds).Any(p => p.Id == parentId.Value))
            {
                ModelState.AddModelError("ParentID", "Select a valid parent user.");
            }
        }

        private void PopulateLists(byte? selectedRoleId, int? selectedPackageId,
                                   int? selectedParentId, int? editingUserId = null)
        {
            ViewBag.RoleList = new SelectList(
                _userRepository.GetAllRoles()
                    .Where(r => IsSuperAdmin || Convert.ToInt32(r.Id) != RoleConstants.SuperAdmin),
                "Id", "RoleName", selectedRoleId);

            ViewBag.PackageList = new SelectList(
                _packageRepository.GetAllPackages(), "Id", "PackageName", selectedPackageId);

            // Profile "State" = Circle table, same as the user's own Profile page
            ViewBag.States = _userRepository.GetAllCircles()
                .Select(c => new SelectListItem { Value = c.Id.ToString(), Text = c.CircleName })
                .ToList();

            var parents = _userRepository.GetParentUserOptions(ParentRoleIds)
                                         .Where(p => p.Id != editingUserId)
                                         .ToList();

            // Show a saved parent that is no longer eligible so editing does not silently clear it.
            if (selectedParentId != null && parents.All(p => p.Id != selectedParentId.Value))
            {
                User current = _userRepository.GetUserById(selectedParentId.Value);
                if (current != null)
                {
                    parents.Insert(0, new ParentUserOption
                    {
                        Id       = current.Id,
                        Username = current.Username,
                        RoleId   = current.RoleId,
                        RoleName = (current.RoleName ?? "No role") + ", not eligible"
                    });
                }
            }

            ViewBag.ParentList = new SelectList(parents, "Id", "DisplayName", selectedParentId);
        }
    }
}
