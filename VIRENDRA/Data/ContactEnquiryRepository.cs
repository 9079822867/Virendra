using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>dbo.ContactEnquiry (Database\CreateContactEnquiryTable.sql): public website contact form.</summary>
    public class ContactEnquiryRepository
    {
        private readonly string _conn;

        public ContactEnquiryRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public long Insert(ContactEnquiryModel m, string ipAddress)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<long>(@"
                    INSERT INTO ContactEnquiry (Name, Mobile, Email, Subject, Message, IPAddress, AddedDate, IsHandled)
                    VALUES (@Name, @Mobile, @Email, @Subject, @Message, @IP, GETDATE(), 0);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);",
                    new
                    {
                        Name    = m.Name.Trim(),
                        Mobile  = m.Mobile.Trim(),
                        Email   = string.IsNullOrWhiteSpace(m.Email) ? null : m.Email.Trim(),
                        Subject = m.Subject.Trim(),
                        Message = m.Message.Trim(),
                        IP      = ipAddress != null && ipAddress.Length > 50 ? ipAddress.Substring(0, 50) : ipAddress
                    });
        }

        /// <summary>Enquiries from this IP in the last hour (simple flood guard).</summary>
        public int RecentCount(string ipAddress)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(@"
                    SELECT COUNT(*) FROM ContactEnquiry
                    WHERE IPAddress = @IP AND AddedDate >= DATEADD(HOUR, -1, GETDATE())",
                    new { IP = ipAddress });
        }

        public List<ContactEnquiryRow> GetList(bool? handled)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<ContactEnquiryRow>(@"
                    SELECT TOP 500 e.Id, e.Name, e.Mobile, e.Email, e.Subject, e.Message, e.IPAddress,
                           e.AddedDate, e.IsHandled, u.Username AS HandledBy, e.HandledDate
                    FROM ContactEnquiry e
                    LEFT JOIN [User] u ON u.Id = e.HandledById
                    WHERE (@Handled IS NULL OR e.IsHandled = @Handled)
                    ORDER BY e.Id DESC",
                    new { Handled = handled }).ToList();
        }

        public int OpenCount()
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>("SELECT COUNT(*) FROM ContactEnquiry WHERE IsHandled = 0");
        }

        public void MarkHandled(long id, int userId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE ContactEnquiry SET IsHandled = 1, HandledById = @UserId, HandledDate = GETDATE()
                    WHERE Id = @Id AND IsHandled = 0",
                    new { Id = id, UserId = userId });
        }
    }
}
