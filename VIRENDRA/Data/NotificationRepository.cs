using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[PortalNotification] (admin managed) and [PortalNotificationRead] (who has seen what).</summary>
    public class NotificationRepository
    {
        private readonly string _conn;

        public NotificationRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        // Notifications a user may see right now (active, inside the date window, for their role / them).
        private const string Visible = @"
                n.IsActive = 1
            AND (n.StartDate IS NULL OR n.StartDate <= GETDATE())
            AND (n.EndDate   IS NULL OR n.EndDate   >= GETDATE())
            AND (n.TargetRoleId IS NULL OR n.TargetRoleId = @RoleId)
            AND (n.TargetUserId IS NULL OR n.TargetUserId = @UserId)";

        // ── Admin ────────────────────────────────────────────────────────────

        /// <summary>Every notification, newest first. status: "live", "inactive", "expired" or null (all).</summary>
        public List<PortalNotification> GetAll(string search, string status)
        {
            string sql = @"
                SELECT n.*, r.RoleName,
                       CASE WHEN tu.Id IS NULL THEN NULL ELSE " + UserDisplay.Sql("tu", "tup") + @" END AS UserName,
                       ab.Username AS AddedBy,
                       (SELECT COUNT(*) FROM PortalNotificationRead pr WHERE pr.NotificationId = n.Id) AS ReadCount
                FROM PortalNotification n
                LEFT JOIN [Role] r  ON r.Id  = n.TargetRoleId
                LEFT JOIN [User] tu ON tu.Id = n.TargetUserId
                " + UserDisplay.ProfileApply("tu", "tup") + @"
                LEFT JOIN [User] ab ON ab.Id = n.AddedById
                WHERE (@Search IS NULL OR n.Title LIKE '%' + @Search + '%' OR n.Message LIKE '%' + @Search + '%')
                  AND (@Status IS NULL
                       OR (@Status = 'live'     AND n.IsActive = 1
                                                AND (n.StartDate IS NULL OR n.StartDate <= GETDATE())
                                                AND (n.EndDate   IS NULL OR n.EndDate   >= GETDATE()))
                       OR (@Status = 'inactive' AND n.IsActive = 0)
                       OR (@Status = 'expired'  AND n.EndDate < GETDATE()))
                ORDER BY n.Id DESC";

            using (var c = new SqlConnection(_conn))
                return c.Query<PortalNotification>(sql, new
                {
                    Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
                    Status = string.IsNullOrWhiteSpace(status) ? null : status
                }).ToList();
        }

        public PortalNotification GetById(int id)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<PortalNotification>(
                    "SELECT * FROM PortalNotification WHERE Id = @Id", new { Id = id });
        }

        public int Create(PortalNotification n, int? byUserId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(@"
                    INSERT INTO PortalNotification
                        (Title, Message, NotifyType, TargetRoleId, TargetUserId, IsPopup, IsMarquee, IsActive, ShowEveryLogin, IsBanner, ImagePath,
                         StartDate, EndDate, AddedDate, AddedById)
                    VALUES
                        (@Title, @Message, @NotifyType, @TargetRoleId, @TargetUserId, @IsPopup, @IsMarquee, @IsActive, @ShowEveryLogin, @IsBanner, @ImagePath,
                         @StartDate, @EndDate, GETDATE(), @By);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    Params(n, byUserId));
        }

        /// <param name="resetReads">true = everyone sees it as new again (message changed).</param>
        public void Update(PortalNotification n, int? byUserId, bool resetReads)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE PortalNotification
                    SET Title = @Title, Message = @Message, NotifyType = @NotifyType,
                        TargetRoleId = @TargetRoleId, TargetUserId = @TargetUserId,
                        IsPopup = @IsPopup, IsMarquee = @IsMarquee, IsActive = @IsActive, StartDate = @StartDate, EndDate = @EndDate,
                        ShowEveryLogin = @ShowEveryLogin, IsBanner = @IsBanner, ImagePath = @ImagePath,
                        UpdatedDate = GETDATE(), UpdatedById = @By
                    WHERE Id = @Id;
                    IF @Reset = 1 DELETE FROM PortalNotificationRead WHERE NotificationId = @Id;",
                    new
                    {
                        n.Id, n.Title, n.Message, n.NotifyType, n.TargetRoleId, n.TargetUserId,
                        n.IsPopup, n.IsMarquee, n.IsActive, n.StartDate, n.EndDate, n.ShowEveryLogin, n.IsBanner, n.ImagePath, By = byUserId, Reset = resetReads
                    });
        }

        public void SetActive(int id, bool active, int? byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"UPDATE PortalNotification
                            SET IsActive = @Active, UpdatedDate = GETDATE(), UpdatedById = @By
                            WHERE Id = @Id", new { Id = id, Active = active, By = byUserId });
        }

        /// <summary>Deletes the notification and its read marks (FK cascades).</summary>
        public void Delete(int id)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("DELETE FROM PortalNotification WHERE Id = @Id", new { Id = id });
        }

        // ── Portal (logged-in user) ──────────────────────────────────────────

        /// <summary>Visible notifications, newest first, with IsRead for this user. top null = all.</summary>
        public List<PortalNotification> GetForUser(int userId, byte roleId, int? top = null)
        {
            string sql = @"
                SELECT " + (top.HasValue ? "TOP (@Top) " : "") + @"n.*,
                       CAST(CASE WHEN pr.UserId IS NULL THEN 0 ELSE 1 END AS BIT) AS IsRead
                FROM PortalNotification n
                LEFT JOIN PortalNotificationRead pr ON pr.NotificationId = n.Id AND pr.UserId = @UserId
                WHERE " + Visible + @"
                ORDER BY COALESCE(n.StartDate, n.AddedDate) DESC, n.Id DESC";

            using (var c = new SqlConnection(_conn))
                return c.Query<PortalNotification>(sql, new { UserId = userId, RoleId = roleId, Top = top ?? 0 }).ToList();
        }

        public int CountUnread(int userId, byte roleId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(@"
                    SELECT COUNT(*) FROM PortalNotification n
                    WHERE " + Visible + @"
                      AND NOT EXISTS (SELECT 1 FROM PortalNotificationRead pr
                                      WHERE pr.NotificationId = n.Id AND pr.UserId = @UserId)",
                    new { UserId = userId, RoleId = roleId });
        }

        /// <summary>Marks one notification (id) or every visible one (id null) as read for the user.</summary>
        public void MarkRead(int userId, byte roleId, int? id)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO PortalNotificationRead (NotificationId, UserId, ReadDate)
                    SELECT n.Id, @UserId, GETDATE()
                    FROM PortalNotification n
                    WHERE " + Visible + @"
                      AND (@Id IS NULL OR n.Id = @Id)
                      AND NOT EXISTS (SELECT 1 FROM PortalNotificationRead pr
                                      WHERE pr.NotificationId = n.Id AND pr.UserId = @UserId)",
                    new { UserId = userId, RoleId = roleId, Id = id });
        }

        public List<LookupOption> GetRoles()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>("SELECT CAST(Id AS INT) AS Id, RoleName AS Name FROM [Role] ORDER BY Id").ToList();
        }

        private static object Params(PortalNotification n, int? by) => new
        {
            n.Title, n.Message, n.NotifyType, n.TargetRoleId, n.TargetUserId,
            n.IsPopup, n.IsMarquee, n.IsActive, n.StartDate, n.EndDate, n.ShowEveryLogin, n.IsBanner, n.ImagePath, By = by
        };
    }
}
