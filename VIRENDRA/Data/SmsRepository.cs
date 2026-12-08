using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[SmsSetting] (Id = 1) and [SmsLog].</summary>
    public class SmsRepository
    {
        private readonly string _conn;

        public SmsRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        public SmsSetting GetSetting()
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<SmsSetting>("SELECT * FROM SmsSetting WHERE Id = 1") ?? new SmsSetting();
        }

        /// <summary>Saves the settings; a null ApiKey keeps the stored key (the form never shows it).</summary>
        public void SaveSetting(SmsSetting s, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    IF NOT EXISTS (SELECT 1 FROM SmsSetting WHERE Id = 1) INSERT INTO SmsSetting (Id) VALUES (1);
                    UPDATE SmsSetting SET
                        IsEnabled = @IsEnabled, Provider = @Provider, HttpMethod = @HttpMethod, Url = @Url,
                        PostBody = @PostBody, ContentType = @ContentType, Headers = @Headers,
                        ApiKey = ISNULL(@ApiKey, ApiKey), SenderId = @SenderId, TemplateId = @TemplateId,
                        OtpMessage = @OtpMessage, SuccessText = @SuccessText,
                        UpdatedById = @By, UpdatedDate = GETDATE()
                    WHERE Id = 1",
                    new
                    {
                        s.IsEnabled, s.Provider, s.HttpMethod, s.Url, s.PostBody, s.ContentType, s.Headers,
                        s.ApiKey, s.SenderId, s.TemplateId, s.OtpMessage, s.SuccessText, By = byUserId
                    });
        }

        public void ClearApiKey(int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("UPDATE SmsSetting SET ApiKey = NULL, UpdatedById = @By, UpdatedDate = GETDATE() WHERE Id = 1",
                    new { By = byUserId });
        }

        public void AddLog(SmsLogEntry e)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO SmsLog (UserId, Mobile, Purpose, Provider, IsSent, HttpStatus, Response, DurationMs)
                    VALUES (@UserId, @Mobile, @Purpose, @Provider, @IsSent, @HttpStatus, @Response, @DurationMs)", e);
        }

        public List<SmsLogEntry> RecentLog(int maxRows)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<SmsLogEntry>(@"
                    SELECT TOP (@Max) l.*, u.Username
                    FROM SmsLog l LEFT JOIN [User] u ON u.Id = l.UserId
                    ORDER BY l.Id DESC", new { Max = maxRows }).ToList();
        }

        /// <summary>The number to text: UserProfile.MobileNumber, else a 10-digit username.</summary>
        public string GetUserMobile(int userId)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<string>(@"
                    SELECT TOP 1 COALESCE(NULLIF(LTRIM(RTRIM(up.MobileNumber)), ''), u.Username)
                    FROM [User] u LEFT JOIN UserProfile up ON up.UserId = u.Id
                    WHERE u.Id = @Id", new { Id = userId });
        }
    }
}
