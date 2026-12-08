using System.Configuration;
using System.Data.SqlClient;
using Dapper;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[SupportSetting] (Id = 1). Blank values fall back to Web.config Site:Email / Site:Phone / Site:WhatsApp.</summary>
    public class SupportRepository
    {
        private readonly string _conn;

        public SupportRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        /// <summary>The saved row, exactly as stored (for the admin form).</summary>
        public SupportSetting GetRaw()
        {
            using (var c = new SqlConnection(_conn))
            {
                if (c.ExecuteScalar<int?>("SELECT OBJECT_ID('dbo.SupportSetting', 'U')") == null)
                    return new SupportSetting { TableReady = false };
                return c.QueryFirstOrDefault<SupportSetting>(
                    "SELECT Email, Mobile, WhatsApp, SupportHours, Note, UpdatedDate FROM SupportSetting WHERE Id = 1")
                    ?? new SupportSetting();
            }
        }

        /// <summary>What users see: saved values, blanks filled from Site:* appSettings.</summary>
        public SupportSetting GetForDisplay()
        {
            SupportSetting s;
            try { s = GetRaw(); }
            catch (System.Exception ex) { ErrorLogger.Log(ex, ErrorLogger.Code, "Support/Get"); s = new SupportSetting { TableReady = false }; }

            if (string.IsNullOrWhiteSpace(s.Email))        s.Email        = SiteInfo.Email;
            if (string.IsNullOrWhiteSpace(s.Mobile))       s.Mobile       = SiteInfo.Phone;
            if (string.IsNullOrWhiteSpace(s.WhatsApp))     s.WhatsApp     = SiteInfo.WhatsApp;
            if (string.IsNullOrWhiteSpace(s.SupportHours)) s.SupportHours = SiteInfo.SupportHours;
            return s;
        }

        public void Save(SupportSetting s, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    IF NOT EXISTS (SELECT 1 FROM SupportSetting WHERE Id = 1) INSERT INTO SupportSetting (Id) VALUES (1);
                    UPDATE SupportSetting SET
                        Email = @Email, Mobile = @Mobile, WhatsApp = @WhatsApp,
                        SupportHours = @SupportHours, Note = @Note,
                        UpdatedById = @By, UpdatedDate = GETDATE()
                    WHERE Id = 1",
                    new
                    {
                        Email        = Clean(s.Email),
                        Mobile       = Clean(s.Mobile),
                        WhatsApp     = Clean(s.WhatsApp),
                        SupportHours = Clean(s.SupportHours),
                        Note         = Clean(s.Note),
                        By           = byUserId
                    });
        }

        private static string Clean(string v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }
}
