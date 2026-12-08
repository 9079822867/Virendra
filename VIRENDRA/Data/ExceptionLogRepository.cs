using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[ExceptionLog]: written by ErrorLogger, read by Setup > Exception Log.</summary>
    public class ExceptionLogRepository
    {
        private readonly string _conn;

        public ExceptionLogRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        /// <summary>Adds the error, or counts it again on the open row with the same hash.</summary>
        public void Write(ExceptionLogEntry e)
        {
            const string sql = @"
                UPDATE TOP (1) ExceptionLog
                SET Occurrences = Occurrences + 1, LastSeen = GETDATE(),
                    Url = @Url, HttpMethod = @HttpMethod, UserId = @UserId, Username = @Username,
                    IpAddress = @IpAddress, UserAgent = @UserAgent
                WHERE Hash = @Hash AND IsResolved = 0;

                IF @@ROWCOUNT = 0
                    INSERT INTO ExceptionLog
                        (Hash, Source, ExceptionType, Message, StackTrace, Context, Url, HttpMethod,
                         UserId, Username, IpAddress, UserAgent)
                    VALUES
                        (@Hash, @Source, @ExceptionType, @Message, @StackTrace, @Context, @Url, @HttpMethod,
                         @UserId, @Username, @IpAddress, @UserAgent);";

            using (var c = new SqlConnection(_conn))
                c.Execute(sql, e, commandTimeout: 10);
        }

        public List<ExceptionLogEntry> Search(ExceptionLogFilter f, int maxRows)
        {
            const string sql = @"
                SELECT TOP (@MaxRows) l.Id, l.Source, l.ExceptionType, l.Message, l.Context, l.Url, l.HttpMethod,
                       l.UserId, l.Username, l.IpAddress, l.Occurrences, l.FirstSeen, l.LastSeen,
                       l.IsResolved, l.ResolvedDate, rb.Username AS ResolvedBy
                FROM ExceptionLog l
                LEFT JOIN [User] rb ON rb.Id = l.ResolvedById
                WHERE (@Status = 'all' OR (@Status = 'open' AND l.IsResolved = 0) OR (@Status = 'resolved' AND l.IsResolved = 1))
                  AND (@Source IS NULL OR l.Source = @Source)
                  AND (@UserId IS NULL OR l.UserId = @UserId)
                  AND (@From   IS NULL OR l.LastSeen >= @From)
                  AND (@To     IS NULL OR l.FirstSeen < DATEADD(DAY, 1, @To))
                  AND (@Search IS NULL OR l.Message LIKE '%' + @Search + '%' OR l.ExceptionType LIKE '%' + @Search + '%'
                       OR l.Url LIKE '%' + @Search + '%' OR l.Context LIKE '%' + @Search + '%'
                       OR CAST(l.Id AS VARCHAR(20)) = @Search)
                ORDER BY l.LastSeen DESC";

            using (var c = new SqlConnection(_conn))
                return c.Query<ExceptionLogEntry>(sql, new
                {
                    MaxRows = maxRows,
                    Status  = f.Status == "resolved" || f.Status == "all" ? f.Status : "open",
                    Source  = string.IsNullOrWhiteSpace(f.Source) ? null : f.Source,
                    f.UserId,
                    From    = f.FromDate?.Date,
                    To      = f.ToDate?.Date,
                    Search  = string.IsNullOrWhiteSpace(f.Search) ? null : f.Search.Trim()
                }).ToList();
        }

        public (int Open, int Today) Counts()
        {
            using (var c = new SqlConnection(_conn))
            {
                var row = c.QuerySingle(@"
                    SELECT (SELECT COUNT(*) FROM ExceptionLog WHERE IsResolved = 0) AS OpenCount,
                           (SELECT COUNT(*) FROM ExceptionLog
                             WHERE LastSeen >= CAST(GETDATE() AS DATE)) AS TodayCount");
                return ((int)row.OpenCount, (int)row.TodayCount);
            }
        }

        public ExceptionLogEntry Get(long id)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<ExceptionLogEntry>(@"
                    SELECT l.*, rb.Username AS ResolvedBy
                    FROM ExceptionLog l LEFT JOIN [User] rb ON rb.Id = l.ResolvedById
                    WHERE l.Id = @Id", new { Id = id });
        }

        public int SetResolved(IEnumerable<long> ids, bool resolved, int byUserId)
        {
            var list = (ids ?? Enumerable.Empty<long>()).Distinct().ToList();
            if (list.Count == 0) return 0;

            using (var c = new SqlConnection(_conn))
                return c.Execute(@"
                    UPDATE ExceptionLog
                    SET IsResolved = @Resolved,
                        ResolvedById = CASE WHEN @Resolved = 1 THEN @By ELSE NULL END,
                        ResolvedDate = CASE WHEN @Resolved = 1 THEN GETDATE() ELSE NULL END
                    WHERE Id IN @Ids", new { Ids = list, Resolved = resolved, By = byUserId });
        }

        /// <summary>Deletes resolved errors not seen for the given number of days.</summary>
        public int PurgeResolved(int olderThanDays)
        {
            using (var c = new SqlConnection(_conn))
                return c.Execute(
                    "DELETE FROM ExceptionLog WHERE IsResolved = 1 AND LastSeen < DATEADD(DAY, -@Days, GETDATE())",
                    new { Days = olderThanDays });
        }
    }
}
