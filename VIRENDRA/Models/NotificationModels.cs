using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    /// <summary>One row of [PortalNotification] — see Database/AddPortalNotification.sql.</summary>
    public class PortalNotification
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Title is required")]
        [StringLength(150)]
        public string Title { get; set; }

        /// <summary>Optional when a photo is attached (pamphlet / banner); checked in the controller.</summary>
        [StringLength(2000)]
        public string Message { get; set; }

        /// <summary>info / success / warning / danger (colour and icon).</summary>
        [Display(Name = "Type")]
        public string NotifyType { get; set; } = "info";

        /// <summary>null = all roles.</summary>
        [Display(Name = "Show to role")]
        public byte? TargetRoleId { get; set; }

        /// <summary>null = everyone in the role.</summary>
        [Display(Name = "Only this user")]
        public int? TargetUserId { get; set; }

        [Display(Name = "Show as pop-up")]
        public bool IsPopup { get; set; }

        [Display(Name = "Scrolling ticker (marquee)")]
        public bool IsMarquee { get; set; }

        /// <summary>On by default: the client wants pop-ups shown again on every login.</summary>
        [Display(Name = "Show the pop-up on every login")]
        public bool ShowEveryLogin { get; set; } = true;

        /// <summary>Photo shown as a banner slide at the top of the dashboard (and in the mobile app).</summary>
        [Display(Name = "Dashboard banner")]
        public bool IsBanner { get; set; }

        /// <summary>Banner / photo file name under ~/Uploads/Notifications (null = none).</summary>
        public string ImagePath { get; set; }

        public const string ImageFolder = "~/Uploads/Notifications";

        public string ImageUrl => string.IsNullOrEmpty(ImagePath) ? null
            : System.Web.VirtualPathUtility.ToAbsolute(ImageFolder + "/" + ImagePath);

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Show from")]
        public DateTime? StartDate { get; set; }

        [Display(Name = "Show until")]
        public DateTime? EndDate { get; set; }

        public DateTime AddedDate { get; set; }
        public int? AddedById { get; set; }
        public DateTime? UpdatedDate { get; set; }
        public int? UpdatedById { get; set; }

        // Read-only, filled by the list queries
        public string RoleName  { get; set; }
        public string UserName  { get; set; }
        public string AddedBy   { get; set; }
        public int    ReadCount { get; set; }
        public bool   IsRead    { get; set; }

        public static readonly string[] Types = { "info", "success", "warning", "danger" };

        public static string TypeIcon(string type)
        {
            switch (type)
            {
                case "success": return "fa-circle-check";
                case "warning": return "fa-triangle-exclamation";
                case "danger":  return "fa-circle-exclamation";
                default:        return "fa-circle-info";
            }
        }

        /// <summary>"Live" = active and inside its date window right now.</summary>
        public bool IsLive(DateTime now) =>
            IsActive && (StartDate == null || StartDate <= now) && (EndDate == null || EndDate >= now);
    }

    /// <summary>Top-menu bell: the user's latest notifications plus the pop-ups still unread.</summary>
    public class NotificationBellViewModel
    {
        public List<PortalNotification> Items  { get; set; } = new List<PortalNotification>();
        public List<PortalNotification> Popups { get; set; } = new List<PortalNotification>();
        /// <summary>Live IsMarquee notifications for the ticker bar (shown read or not).</summary>
        public List<PortalNotification> Marquee { get; set; } = new List<PortalNotification>();
        public int Unread { get; set; }
    }
}
