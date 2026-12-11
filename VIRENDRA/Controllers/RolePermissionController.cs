using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Web.Mvc;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Role &amp; Permission setting (client item #22): which screens Admin / Support / API User / Retailer
    /// can open, and where they can add / edit / delete. Super Admin only.
    /// </summary>
    [RoleAuthorize(RoleConstants.SuperAdmin)]
    public class RolePermissionController : Controller
    {
        private int CurrentUserId => Session["UserId"] as int? ?? 0;

        [HttpGet]
        public ActionResult Index(byte? roleId)
        {
            byte role = roleId.HasValue && Permissions.ManagedRoles.Contains(roleId.Value)
                ? roleId.Value : RoleConstants.Support;

            var saved = Permissions.All();
            bool anySaved = saved.Values.Any(r => r.RoleId == role);

            var model = new RolePermissionViewModel
            {
                RoleId   = role,
                AnySaved = anySaved,
                Rows = Permissions.Modules
                    // Every screen is listed; ones the role can't be given, or that are always on, show greyed out
                    .Select(m =>
                    {
                        saved.TryGetValue(role + ":" + m.Key, out var p);
                        bool def = m.DefaultRoles.Contains(role);
                        return new RolePermissionLine
                        {
                            Module    = m,
                            CanView   = p?.CanView ?? def,
                            CanEdit   = m.HasEdit && (p == null ? def : p.CanView && p.CanEdit),
                            IsDefault = def,
                            IsExtra   = m.ExtraRoles.Contains(role),
                            Grantable = m.Manages(role) && !m.AlwaysOn
                        };
                    }).ToList()
            };
            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Save(byte roleId, string[] view, string[] edit)
        {
            if (!Permissions.ManagedRoles.Contains(roleId))
            {
                TempData["ErrorMessage"] = "Choose a role.";
                return RedirectToAction("Index");
            }

            var viewSet = new HashSet<string>(view ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var editSet = new HashSet<string>(edit ?? new string[0], StringComparer.OrdinalIgnoreCase);

            var rows = Permissions.Modules
                .Where(m => m.Manages(roleId) && !m.AlwaysOn)
                .Select(m => new RolePermissionRow
                {
                    RoleId    = roleId,
                    ModuleKey = m.Key,
                    CanView   = viewSet.Contains(m.Key),
                    CanEdit   = m.HasEdit && viewSet.Contains(m.Key) && editSet.Contains(m.Key)
                }).ToList();

            try
            {
                Permissions.SaveRole(roleId, rows, CurrentUserId);
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "RolePermission table is missing: run Database/AddRolePermission.sql on the database.";
                return RedirectToAction("Index", new { roleId });
            }

            TempData["SuccessMessage"] = $"Permissions saved for {Permissions.RoleName(roleId)}: " +
                $"{rows.Count(r => r.CanView)} of {rows.Count} screens allowed. Applies on their next click.";
            return RedirectToAction("Index", new { roleId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Reset(byte roleId)
        {
            if (!Permissions.ManagedRoles.Contains(roleId)) return RedirectToAction("Index");
            try
            {
                Permissions.ResetRole(roleId);
                TempData["SuccessMessage"] = $"{Permissions.RoleName(roleId)} is back to the default access.";
            }
            catch (SqlException ex) when (ex.Number == 208)
            {
                TempData["ErrorMessage"] = "RolePermission table is missing: run Database/AddRolePermission.sql on the database.";
            }
            return RedirectToAction("Index", new { roleId });
        }
    }
}
