using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>
    /// Range-wise margin ([PackageCommRange]). usp_RechargeCreate / SP_RechargeRequestValidation use a
    /// matching row (package + amount between Min and Max + operator/circle filter) instead of the
    /// operator margin. Operator-specific rows win over "All", then the narrowest range.
    /// </summary>
    public class PackageRangeRepository
    {
        private readonly string _conn;

        public PackageRangeRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        /// <summary>Range margins of the package given to this user (for the user's own My Commission page).</summary>
        public List<PackageCommRangeRow> GetByUser(int userId)
        {
            int? packId;
            using (var c = new SqlConnection(_conn))
                packId = c.ExecuteScalar<int?>("SELECT PackageId FROM [User] WHERE Id = @Id", new { Id = userId });
            return packId.HasValue ? GetByPackage(packId.Value) : new List<PackageCommRangeRow>();
        }

        public List<PackageCommRangeRow> GetByPackage(int packId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<PackageCommRangeRow>(@"
                    SELECT r.Id, r.PackId, r.OpFilter, r.CircleFilter, r.MinVal, r.MaxVal, r.CommAmt, r.AmtTypeId, r.CommTypeId,
                           o.Name AS OperatorName, ci.CircleName
                    FROM PackageCommRange r
                    LEFT JOIN [Operator] o ON CAST(o.Id AS VARCHAR(20)) = r.OpFilter
                    LEFT JOIN Circle ci    ON CAST(ci.Id AS VARCHAR(20)) = r.CircleFilter
                    WHERE r.PackId = @PackId
                    ORDER BY ISNULL(o.Name, ''), r.MinVal", new { PackId = packId }).ToList();
        }

        public void Add(PackageCommRangeRow r, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO PackageCommRange
                        (PackId, OpTypeFilter, OpFilter, CircleFilter, MinVal, MaxVal, CommAmt, AmtTypeId, CommTypeId, AddedDate, AddedById)
                    VALUES
                        (@PackId, NULL, @OpFilter, @CircleFilter, @MinVal, @MaxVal, @CommAmt, @AmtTypeId, @CommTypeId, GETDATE(), @By)",
                    new
                    {
                        r.PackId, r.OpFilter, r.CircleFilter, r.MinVal, r.MaxVal, r.CommAmt, r.AmtTypeId, r.CommTypeId, By = byUserId
                    });
        }

        /// <summary>Another row of the same package / operator / circle whose amount range overlaps.</summary>
        public bool Overlaps(PackageCommRangeRow r)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(@"
                    SELECT COUNT(*) FROM PackageCommRange
                    WHERE PackId = @PackId
                      AND ISNULL(OpFilter, 'All') = ISNULL(@OpFilter, 'All')
                      AND ISNULL(CircleFilter, 'All') = ISNULL(@CircleFilter, 'All')
                      AND MinVal <= @MaxVal AND MaxVal >= @MinVal",
                    new { r.PackId, r.OpFilter, r.CircleFilter, r.MinVal, r.MaxVal }) > 0;
        }

        public void Delete(int id, int packId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("DELETE FROM PackageCommRange WHERE Id = @Id AND PackId = @PackId", new { Id = id, PackId = packId });
        }

        public List<LookupOption> GetOperators()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>("SELECT Id, Name FROM [Operator] ORDER BY Name").ToList();
        }

        public List<LookupOption> GetCircles()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<LookupOption>("SELECT Id, CircleName AS Name FROM Circle ORDER BY CircleName").ToList();
        }
    }
}
