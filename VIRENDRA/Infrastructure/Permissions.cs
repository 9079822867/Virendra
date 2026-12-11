using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Infrastructure
{
    /// <summary>One screen (or group of screens) the Super Admin can switch on/off per role.</summary>
    public sealed class PermissionModule
    {
        public string Key   { get; }
        public string Group { get; }
        public string Name  { get; }
        /// <summary>"Controller/Action", or "Controller/*" for every action of that controller.</summary>
        public string[] Routes { get; }
        /// <summary>Roles the code already lets in (what the page shows ticked before anything is saved).</summary>
        public byte[] DefaultRoles { get; }
        /// <summary>Roles that may be given the module on top of the defaults (staff only, never users).</summary>
        public byte[] ExtraRoles { get; }
        /// <summary>false = a read-only screen, so the page shows no Add/Edit/Delete tick.</summary>
        public bool HasEdit { get; }
        /// <summary>Always available to the roles that have it (dashboard, profile, KYC ...): listed on the page so every screen shows, but it cannot be switched off.</summary>
        public bool AlwaysOn { get; }

        public PermissionModule(string key, string group, string name, string[] routes,
            byte[] defaultRoles, byte[] extraRoles = null, bool hasEdit = true, bool alwaysOn = false)
        {
            Key = key; Group = group; Name = name; Routes = routes;
            DefaultRoles = defaultRoles; ExtraRoles = extraRoles ?? new byte[0]; HasEdit = hasEdit; AlwaysOn = alwaysOn;
        }

        public bool Manages(byte roleId) => DefaultRoles.Contains(roleId) || ExtraRoles.Contains(roleId);
    }

    public sealed class RolePermissionRow
    {
        public byte   RoleId    { get; set; }
        public string ModuleKey { get; set; }
        public bool   CanView   { get; set; }
        public bool   CanEdit   { get; set; }
    }

    /// <summary>
    /// Role-wise permissions (client item #22), stored in [RolePermission].
    /// The code's [RoleAuthorize] lists stay the base rule; a saved row can take a module away from a
    /// role, or give a staff role (Support / Admin) a module listed in its ExtraRoles. No saved row =
    /// unchanged behaviour. Super Admin is never restricted, and the Role Permission page is Super Admin only.
    /// "Edit" covers every POST and the Create / Edit / Delete / Add / Upload pages of a module.
    /// </summary>
    public static class Permissions
    {
        private const byte A = RoleConstants.Admin, S = RoleConstants.Support,
                           U = RoleConstants.ApiUser, R = RoleConstants.Retailer;

        private static readonly byte[] Staff = { A, S }, AdminOnly = { A }, Users = { U, R },
                                       Everyone = { A, S, U, R }, SupportExtra = { S };

        /// <summary>Roles shown on the Role Permission page, in this order.</summary>
        public static readonly byte[] ManagedRoles = { A, S, U, R };

        public static string RoleName(byte roleId)
        {
            switch (roleId)
            {
                case RoleConstants.Admin:    return "Admin";
                case RoleConstants.Support:  return "Support";
                case RoleConstants.ApiUser:  return "API User";
                case RoleConstants.Retailer: return "Retailer";
                default:                     return "Role " + roleId;
            }
        }

        public static readonly IReadOnlyList<PermissionModule> Modules = new List<PermissionModule>
        {
            // Main — every role's own pages (client change #21: every screen is listed)
            new PermissionModule("dashboard", "Main", "Dashboard",
                new[] { "Home/*" }, Everyone, hasEdit: false, alwaysOn: true),
            new PermissionModule("my_profile", "Main", "My Profile / Change Password / Menu Layout",
                new[] { "Setting/UserProfile", "Setting/ChangePassword", "Setting/MenuLayout" }, Everyone, hasEdit: false, alwaysOn: true),
            new PermissionModule("kyc", "Main", "My KYC",
                new[] { "Kyc/*" }, new[] { S, U, R }, hasEdit: false, alwaysOn: true),
            new PermissionModule("my_notifications", "Main", "My Notifications / Banners / Marquee",
                new[] { "Notification/Mine", "Notification/MarkRead", "Notification/Bell", "Notification/Banners", "Notification/Marquee" },
                Everyone, hasEdit: false, alwaysOn: true),
            new PermissionModule("support_page", "Main", "Support page (contact details; Admin edits them)",
                new[] { "Setting/Support" }, Everyone, hasEdit: false),
            new PermissionModule("recharge", "Main", "New Recharge",
                new[] { "Recharge/*" }, new[] { R }, new[] { U }),

            // Users
            new PermissionModule("users", "Users", "All Users (add / edit / delete user)",
                new[] { "User/Index", "User/Details", "User/Create", "User/Edit", "User/Delete", "User/DeleteConfirmed" }, Staff),
            new PermissionModule("user_outstanding", "Users", "Outstanding Users",
                new[] { "User/Outstanding" }, Staff),
            new PermissionModule("kyc_approval", "Users", "KYC Approval",
                new[] { "KycAdmin/*" }, Staff),
            new PermissionModule("enquiries", "Users", "Website Enquiries",
                new[] { "Enquiry/*" }, Staff),

            // Wallet
            new PermissionModule("payment_requests", "Wallet", "Payment Requests (approve / reject / credit clear)",
                new[] { "Wallet/Index", "Wallet/Edit", "Wallet/Delete", "Wallet/Approve", "Wallet/Reject", "Wallet/ClearCredit" },
                AdminOnly, SupportExtra),
            new PermissionModule("add_money", "Wallet", "Add Money (credit / debit user wallet)",
                new[] { "Wallet/AddMoney" }, Staff),
            new PermissionModule("vendor_wallet", "Wallet", "Vendor Wallet",
                new[] { "ApiWallet/*" }, Staff),
            new PermissionModule("vendor_ledger", "Wallet", "Vendor Ledger (transaction-wise)",
                new[] { "ApiWallet/TxnLedger" }, Staff, hasEdit: false),
            new PermissionModule("bank_accounts", "Wallet", "Bank Accounts",
                new[] { "BankAccount/*" }, Staff),
            new PermissionModule("bank_details", "Wallet", "Company Bank Details",
                new[] { "PaymentRequest/BankDetails" }, Users, hasEdit: false),
            new PermissionModule("topup_request", "Wallet", "Request Top-up / My Requests",
                new[] { "PaymentRequest/*" }, Users),

            // Reports
            new PermissionModule("recharge_history", "Reports", "Recharge History",
                new[] { "Transaction/RechargeHistory", "Transaction/Details", "Transaction/Index" }, Everyone),
            new PermissionModule("processing", "Reports", "Processing (status check / change status)",
                new[] { "Transaction/ProcessingReport", "Transaction/StatusCheck", "Transaction/ChangeStatus", "Transaction/ManualStatus" },
                AdminOnly, SupportExtra),
            new PermissionModule("ledger", "Reports", "Ledger (transaction-wise and entries)",
                new[] { "Transaction/TransactionHistory", "Transaction/TxnLedger" }, Everyone, hasEdit: false),
            new PermissionModule("outstanding_report", "Reports", "Outstanding Report",
                new[] { "Transaction/OutStandingReport" }, Everyone),
            new PermissionModule("complaints", "Reports", "Complaints (raise / resolve)",
                new[] { "Transaction/ComplaintReport", "Transaction/CreateComplaint", "Transaction/ResolveComplaint" }, Everyone),
            new PermissionModule("my_operator_summary", "Reports", "My Operator Summary",
                new[] { "MyReports/OperatorSummary" }, Users, hasEdit: false),
            new PermissionModule("gst_invoices", "Reports", "My GST Invoices",
                new[] { "Invoice/Index", "Invoice/Print", "Invoice/Download" }, Users),
            new PermissionModule("balance_sheet", "Reports", "Balance Sheet (bank balance / expenses)",
                new[] { "BalanceSheet/*" }, AdminOnly, SupportExtra),
            new PermissionModule("commission_report", "Reports", "Commission Report (vendor / user commission, profit)",
                new[] { "Reports/CommissionReport" }, Staff),
            new PermissionModule("operator_summary", "Reports", "Operator Summary",
                new[] { "Reports/OperatorwiseReport" }, Staff),
            new PermissionModule("user_package_report", "Reports", "User Operator Package",
                new[] { "Reports/UserPackageReport" }, Staff),
            new PermissionModule("daybook", "Reports", "Daybooks (user / vendor / operator)",
                new[] { "Reports/UserDaybook", "Reports/VendorDaybook", "Reports/UserOperatorDaybook", "Reports/VendorUserOperatorDaybook" },
                Staff),
            new PermissionModule("request_response", "Reports", "Request / Response Log",
                new[] { "Transaction/RequestResponseReport", "Transaction/RequestResponseLog" }, AdminOnly, SupportExtra),
            new PermissionModule("callback_report", "Reports", "Callback Report",
                new[] { "Transaction/CallbackReport" }, AdminOnly, SupportExtra),
            new PermissionModule("manual_report", "Reports", "Manual Recharge Report",
                new[] { "Transaction/ManualStatusReport" }, AdminOnly, SupportExtra),
            new PermissionModule("reconcile", "Reports", "Vendor Reconciliation (compare with vendor report)",
                new[] { "Reconcile/*" }, AdminOnly, SupportExtra, hasEdit: false),
            new PermissionModule("activity_log", "Reports", "Activity Report / Log",
                new[] { "ActivityLog/*" }, Staff),

            // Invoices
            new PermissionModule("customer_invoices", "Invoices", "Customer Invoices",
                new[] { "Invoice/Customers", "Invoice/Issue", "Invoice/IssueAll", "Invoice/Cancel" }, AdminOnly, SupportExtra),
            new PermissionModule("vendor_invoices", "Invoices", "Vendor Invoices",
                new[] { "Invoice/Vendor", "Invoice/Upload", "Invoice/VendorFile", "Invoice/DeleteVendor" }, AdminOnly, SupportExtra),
            new PermissionModule("invoice_settings", "Invoices", "Invoice Settings",
                new[] { "Invoice/Settings" }, AdminOnly, SupportExtra),

            // Setup
            new PermissionModule("packages", "Setup", "Packages",
                new[] { "Package/*" }, Staff),
            new PermissionModule("package_commission", "Setup", "Package Commission / Range Margin",
                new[] { "PackageComm/Index", "PackageComm/Range", "PackageComm/AddRange", "PackageComm/DeleteRange", "PackageComm/SaveAll" },
                AdminOnly, SupportExtra),
            new PermissionModule("my_commission", "Setup", "My Commission / Range Margin",
                new[] { "PackageComm/MyCommission" }, Users),
            new PermissionModule("operators", "Setup", "Operators (incl. on / off)",
                new[] { "Operator/*" }, Staff),
            new PermissionModule("vendors", "Setup", "Vendors (URL, circle code, KYC documents)",
                new[] { "Vendor/*" }, Staff),
            new PermissionModule("notifications", "Setup", "Notifications / Banners",
                new[] { "Notification/Index", "Notification/Create", "Notification/Edit", "Notification/Toggle", "Notification/Delete" },
                AdminOnly, SupportExtra),
            new PermissionModule("seo", "Setup", "SEO Settings",
                new[] { "Seo/*" }, AdminOnly, SupportExtra),
            new PermissionModule("sms", "Setup", "SMS Settings",
                new[] { "Sms/*" }, AdminOnly, SupportExtra),
            new PermissionModule("email", "Setup", "Email Settings",
                new[] { "Email/*" }, AdminOnly, SupportExtra),
            new PermissionModule("exception_log", "Setup", "Exception Log",
                new[] { "ExceptionLog/*" }, AdminOnly, SupportExtra),

            // Routing
            new PermissionModule("route_settings", "Routing", "Route Settings",
                new[] { "CommonRouting/*" }, Staff),
            new PermissionModule("switch_settings", "Routing", "Switch Settings (block route / stop route message)",
                new[] { "Switch/*" }, Staff),
            new PermissionModule("services", "Routing", "Services",
                new[] { "Services/*" }, Staff),

            // Developer
            new PermissionModule("api_keys", "Developer", "API Keys / Callback URL",
                new[] { "ApiSettings/*" }, new[] { U }),
            new PermissionModule("api_docs", "Developer", "API Docs",
                new[] { "ApiDocument/*" }, new[] { U }),

            // Access
            new PermissionModule("role_permission", "Access", "Role & Permission (Super Admin only)",
                new[] { "RolePermission/*" }, new byte[0], hasEdit: false, alwaysOn: true),
        };

        private static readonly Dictionary<string, PermissionModule> ByRoute = BuildRouteIndex();

        private static Dictionary<string, PermissionModule> BuildRouteIndex()
        {
            var d = new Dictionary<string, PermissionModule>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Modules)
                foreach (var r in m.Routes)
                    d.Add(r, m);   // throws at start-up if two modules claim the same route
            return d;
        }

        public static PermissionModule Find(string controller, string action)
        {
            if (string.IsNullOrEmpty(controller)) return null;
            if (!string.IsNullOrEmpty(action) && ByRoute.TryGetValue(controller + "/" + action, out var m)) return m;
            return ByRoute.TryGetValue(controller + "/*", out m) ? m : null;
        }

        private static readonly string[] EditPrefixes = { "Create", "Edit", "Delete", "Add", "Upload", "Save", "Toggle", "Approve", "Reject", "Issue", "Cancel" };

        public static bool IsEditRequest(string action, bool isPost)
        {
            if (isPost) return true;
            if (string.IsNullOrEmpty(action)) return false;
            return EditPrefixes.Any(p => action.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The saved decision for this request: true = allowed, false = blocked,
        /// null = nothing saved (or not a managed module), so the code's [RoleAuthorize] decides.
        /// </summary>
        public static bool? Decide(byte roleId, string controller, string action, bool isPost)
        {
            if (roleId == RoleConstants.SuperAdmin) return null;
            var m = Find(controller, action);
            if (m == null || !m.Manages(roleId) || m.AlwaysOn) return null;

            var p = Get(roleId, m.Key);
            if (p == null) return null;

            bool needsEdit = m.HasEdit && IsEditRequest(action, isPost);
            return needsEdit ? p.CanView && p.CanEdit : p.CanView;
        }

        /// <summary>
        /// Final answer for a request. A saved "no" always blocks; a saved "yes" opens a screen the code
        /// does not give the role only when the module lists the role in ExtraRoles (so a user role can
        /// never be handed an admin-only action such as resolving complaints).
        /// </summary>
        public static bool Authorize(byte roleId, string controller, string action, bool isPost, bool codeAllows)
        {
            bool? saved = Decide(roleId, controller, action, isPost);
            if (saved == null) return codeAllows;
            if (!saved.Value) return false;
            if (codeAllows) return true;
            var m = Find(controller, action);
            return m != null && m.ExtraRoles.Contains(roleId);
        }

        /// <summary>Menu: should this link be shown to the role? (saved setting, else the code default)</summary>
        public static bool CanSee(byte roleId, string controller, string action)
        {
            if (roleId == RoleConstants.SuperAdmin) return true;
            var m = Find(controller, action);
            if (m == null) return true;
            return Decide(roleId, controller, action, false) ?? m.DefaultRoles.Contains(roleId);
        }

        /// <summary>Can the role add / edit / delete in this module? (for hiding buttons in views)</summary>
        public static bool CanEdit(byte roleId, string moduleKey)
        {
            if (roleId == RoleConstants.SuperAdmin) return true;
            var m = Modules.FirstOrDefault(x => x.Key == moduleKey);
            if (m == null || !m.Manages(roleId)) return true;
            var p = Get(roleId, m.Key);
            return p == null ? m.DefaultRoles.Contains(roleId) : p.CanView && p.CanEdit;
        }

        // ── Cache of [RolePermission] ───────────────────────────────────────

        private static readonly object Sync = new object();
        private static Dictionary<string, RolePermissionRow> _cache;
        private static DateTime _loadedAt;
        private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(2);

        public static RolePermissionRow Get(byte roleId, string moduleKey)
        {
            var all = Load();
            return all.TryGetValue(roleId + ":" + moduleKey, out var row) ? row : null;
        }

        public static IReadOnlyDictionary<string, RolePermissionRow> All() => Load();

        public static void Invalidate()
        {
            lock (Sync) _cache = null;
        }

        private static Dictionary<string, RolePermissionRow> Load()
        {
            var c = _cache;
            if (c != null && DateTime.UtcNow - _loadedAt < CacheFor) return c;

            lock (Sync)
            {
                if (_cache != null && DateTime.UtcNow - _loadedAt < CacheFor) return _cache;

                var d = new Dictionary<string, RolePermissionRow>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString;
                    if (!string.IsNullOrEmpty(cs))
                        using (var conn = new SqlConnection(cs))
                            foreach (var r in conn.Query<RolePermissionRow>(
                                         "SELECT RoleId, ModuleKey, CanView, CanEdit FROM RolePermission"))
                                d[r.RoleId + ":" + r.ModuleKey] = r;
                }
                catch (SqlException ex) when (ex.Number == 208)
                {
                    // RolePermission table not created yet (Database/AddRolePermission.sql): code defaults apply.
                }

                _cache = d;
                _loadedAt = DateTime.UtcNow;
                return d;
            }
        }

        /// <summary>Replaces every saved permission of one role.</summary>
        public static void SaveRole(byte roleId, IEnumerable<RolePermissionRow> rows, int byUserId)
        {
            if (roleId == RoleConstants.SuperAdmin || !ManagedRoles.Contains(roleId))
                throw new ArgumentException("This role's permissions cannot be changed.", nameof(roleId));

            string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");

            using (var conn = new SqlConnection(cs))
            {
                conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    conn.Execute("DELETE FROM RolePermission WHERE RoleId = @RoleId", new { RoleId = roleId }, tx);
                    conn.Execute(@"
                        INSERT INTO RolePermission (RoleId, ModuleKey, CanView, CanEdit, UpdatedById)
                        VALUES (@RoleId, @ModuleKey, @CanView, @CanEdit, @By)",
                        rows.Select(r => new
                        {
                            RoleId = roleId, r.ModuleKey, r.CanView,
                            CanEdit = r.CanView && r.CanEdit,
                            By = byUserId > 0 ? byUserId : (int?)null
                        }), tx);
                    tx.Commit();
                }
            }
            Invalidate();
        }

        /// <summary>Removes the saved permissions of one role, so the code defaults apply again.</summary>
        public static void ResetRole(byte roleId)
        {
            string cs = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
            using (var conn = new SqlConnection(cs))
                conn.Execute("DELETE FROM RolePermission WHERE RoleId = @RoleId", new { RoleId = roleId });
            Invalidate();
        }
    }
}
