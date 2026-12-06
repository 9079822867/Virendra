using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>Reads and writes dbo.ActivityLog.</summary>
    public class ActivityLogRepository
    {
        // Column sizes of dbo.ActivityLog
        public const int NameMax = 200, IpMax = 50, PageMax = 100, RemarkMax = 4000;

        private readonly string _conn;

        public ActivityLogRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public void Insert(int? userId, string activityName, string ipAddress, string activityPage, string remark)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO ActivityLog (UserId, ActivityName, ActivityDate, IPAddress, ActivityPage, Remark)
                    VALUES (@UserId, @ActivityName, GETDATE(), @IPAddress, @ActivityPage, @Remark)",
                    new
                    {
                        UserId       = userId,
                        ActivityName = Cut(activityName, NameMax),
                        IPAddress    = Cut(ipAddress, IpMax),
                        ActivityPage = Cut(activityPage, PageMax),
                        Remark       = Cut(remark, RemarkMax)
                    });
        }

        public (List<ActivityLogEntry> Items, int Total) Search(DateTime fromDate, DateTime toDate, int? userId,
            string activity, string ipAddress, string search, int page, int pageSize)
        {
            const string where = @"
                WHERE l.ActivityDate >= @FromDate
                  AND l.ActivityDate <  DATEADD(DAY, 1, @ToDate)
                  AND (@UserId   IS NULL OR l.UserId = @UserId)
                  AND (@Activity IS NULL OR l.ActivityName LIKE '%' + @Activity + '%')
                  AND (@IP       IS NULL OR l.IPAddress LIKE @IP + '%')
                  AND (@Search   IS NULL OR l.Remark LIKE '%' + @Search + '%'
                                         OR l.ActivityPage LIKE '%' + @Search + '%'
                                         OR u.Username LIKE '%' + @Search + '%')";

            string sql = @"
                SELECT COUNT(*) FROM ActivityLog l WITH (NOLOCK)
                LEFT JOIN [User] u ON u.Id = l.UserId " + where + @";

                SELECT l.Id, l.UserId, u.Username AS UserName, l.ActivityName, l.ActivityDate,
                       l.IPAddress, l.ActivityPage, l.Remark
                FROM ActivityLog l WITH (NOLOCK)
                LEFT JOIN [User] u ON u.Id = l.UserId " + where + @"
                ORDER BY l.Id DESC
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;";

            var args = new
            {
                FromDate = fromDate.Date,
                ToDate   = toDate.Date,
                UserId   = userId,
                Activity = Blank(activity),
                IP       = Blank(ipAddress),
                Search   = Blank(search),
                Skip     = (Math.Max(page, 1) - 1) * pageSize,
                Take     = pageSize
            };

            using (var c = new SqlConnection(_conn))
            using (var multi = c.QueryMultiple(sql, args, commandTimeout: 120))
            {
                int total = multi.ReadSingle<int>();
                var items = multi.Read<ActivityLogEntry>().ToList();
                return (items, total);
            }
        }

        public List<LookupOption> GetUsers()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>(
                    "SELECT Id, Username AS Name FROM [User] WHERE IsDeleted = 0 ORDER BY Username").ToList();
        }

        private static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static string Cut(string s, int max) =>
            s == null ? null : (s.Length <= max ? s : s.Substring(0, max));
    }
}
