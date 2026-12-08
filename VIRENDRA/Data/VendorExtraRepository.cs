using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>Vendor-wise circle codes ([CircleCode]) and vendor KYC documents ([VendorDocument]).</summary>
    public class VendorExtraRepository
    {
        private readonly string _conn;

        public VendorExtraRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        public string GetVendorName(int apiId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<string>("SELECT ApiName FROM ApiSource WHERE Id = @Id", new { Id = apiId });
        }

        // ── Circle codes ─────────────────────────────────────────────────────

        /// <summary>Every circle with this vendor's code for it (blank when not set).</summary>
        public List<VendorCircleCodeRow> GetCircleCodes(int apiId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<VendorCircleCodeRow>(@"
                    SELECT ci.Id AS CircleId, ci.CircleName, cc.CircleCode AS Code, cc.ExtraUrl, cc.ExtraUrlData
                    FROM Circle ci
                    LEFT JOIN CircleCode cc ON cc.CircleId = ci.Id AND cc.ApiId = @ApiId
                    ORDER BY ci.CircleName", new { ApiId = apiId }).ToList();
        }

        /// <summary>Upserts the rows with a value; rows left blank are removed.</summary>
        public void SaveCircleCodes(int apiId, IEnumerable<VendorCircleCodeRow> rows, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var tx = c.BeginTransaction())
                {
                    foreach (var r in rows)
                    {
                        string code = Clean(r.Code), url = Clean(r.ExtraUrl), data = Clean(r.ExtraUrlData);
                        if (code == null && url == null && data == null)
                        {
                            c.Execute("DELETE FROM CircleCode WHERE ApiId = @ApiId AND CircleId = @CircleId",
                                new { ApiId = apiId, r.CircleId }, tx);
                            continue;
                        }
                        c.Execute(@"
                            UPDATE CircleCode SET CircleCode = @Code, ExtraUrl = @Url, ExtraUrlData = @Data,
                                   UpdatedDate = GETDATE(), UpdatedById = @By
                            WHERE ApiId = @ApiId AND CircleId = @CircleId;
                            IF @@ROWCOUNT = 0
                                INSERT INTO CircleCode (ApiId, CircleId, CircleCode, ExtraUrl, ExtraUrlData, UpdatedDate, UpdatedById)
                                VALUES (@ApiId, @CircleId, @Code, @Url, @Data, GETDATE(), @By);",
                            new { ApiId = apiId, r.CircleId, Code = code, Url = url, Data = data, By = byUserId }, tx);
                    }
                    tx.Commit();
                }
            }
        }

        // ── KYC documents ────────────────────────────────────────────────────

        public List<VendorDocument> GetDocuments(int apiId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<VendorDocument>(@"
                    SELECT d.*, u.Username AS AddedBy
                    FROM VendorDocument d
                    LEFT JOIN [User] u ON u.Id = d.AddedById
                    WHERE d.ApiId = @ApiId
                    ORDER BY d.Id DESC", new { ApiId = apiId }).ToList();
        }

        public VendorDocument GetDocument(int id)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<VendorDocument>("SELECT * FROM VendorDocument WHERE Id = @Id", new { Id = id });
        }

        public void AddDocument(VendorDocument d)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO VendorDocument (ApiId, DocType, FilePath, FileName, Remark, AddedDate, AddedById)
                    VALUES (@ApiId, @DocType, @FilePath, @FileName, @Remark, GETDATE(), @AddedById)", d);
        }

        public void DeleteDocument(int id)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("DELETE FROM VendorDocument WHERE Id = @Id", new { Id = id });
        }

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
