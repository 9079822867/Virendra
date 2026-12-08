using System;

namespace VIRENDRA.Models
{
    public class User
    {
        public int Id { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public byte? RoleId { get; set; }
        public string RoleName { get; set; }
        public string TokenAPI { get; set; }
        public bool IsActive { get; set; }
        public bool IsLocked { get; set; }
        public bool IsDeleted { get; set; }
        public int RetryCount { get; set; }
        public string OTP { get; set; }
        public string PassCode { get; set; }
        public string LoginIP { get; set; }
        public DateTime AddedDate { get; set; }
        public DateTime? UpdatedDate { get; set; }
        public int? AddedById { get; set; }
        public int? UpdatedById { get; set; }
        public string CallbackURL { get; set; }
        public string ResetCode { get; set; }
        public int? PackageId { get; set; }
        public Guid? HKey { get; set; }
        public Guid? HPass { get; set; }
        public decimal? UserBal { get; set; }
        public int? ParentID { get; set; }
        public string UserPin { get; set; }
        public string AppToken { get; set; }
        public string Firebasetoken { get; set; }
        public string ComplainCallbackURL { get; set; }
        public decimal? UserOutStandingBal { get; set; }
        public bool IsComm { get; set; }
        public bool IsOtpCheck { get; set; }
        public bool? IsJioActiveHigh { get; set; }

        // From UserProfile; filled only by GetAllUsers (not [User] columns)
        public string FullName     { get; set; }
        public string ORGName      { get; set; }
        public string MobileNumber { get; set; }
        public string GSTNumber    { get; set; }

        /// <summary>UserProfile.UserBalLock (block limit): wallet amount kept aside, not usable for recharges.</summary>
        [System.ComponentModel.DataAnnotations.Range(0, 10000000, ErrorMessage = "Block limit must be 0 or more.")]
        public decimal BalanceLock { get; set; }

        /// <summary>Full name, else the login ID.</summary>
        public string NameOrLogin => string.IsNullOrWhiteSpace(FullName) ? Username : FullName.Trim();

        // UserProfile row (name, company, contact, GST, address) edited on the Add / Edit Member form.
        // Not a [User] column: Dapper skips it because no query names @Profile.
        public UserProfileViewModel Profile { get; set; } = new UserProfileViewModel();
    }

    /// <summary>A user that can be picked as ParentID for another user.</summary>
    public class ParentUserOption
    {
        public int Id { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public byte? RoleId { get; set; }
        public string RoleName { get; set; }

        public string DisplayName
        {
            get
            {
                string text = Username;
                if (!string.IsNullOrWhiteSpace(FullName)) text += " - " + FullName.Trim();
                if (!string.IsNullOrWhiteSpace(RoleName)) text += " (" + RoleName + ")";
                return text;
            }
        }
    }
}
