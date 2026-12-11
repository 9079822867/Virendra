using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[EmailSetting] (Id = 1) and [EmailLog] (Database/AddEmailSetting.sql).</summary>
    public class EmailRepository
    {
        private readonly string _conn;

        public EmailRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        public EmailSetting GetSetting()
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<EmailSetting>("SELECT * FROM EmailSetting WHERE Id = 1") ?? new EmailSetting();
        }

        /// <summary>Saves the settings; a null Password keeps the stored one (the form never shows it).</summary>
        public void SaveSetting(EmailSetting s, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    IF NOT EXISTS (SELECT 1 FROM EmailSetting WHERE Id = 1) INSERT INTO EmailSetting (Id) VALUES (1);
                    UPDATE EmailSetting SET
                        IsEnabled = @IsEnabled, Provider = @Provider, SmtpHost = @SmtpHost, SmtpPort = @SmtpPort,
                        UseSsl = @UseSsl, Username = @Username, Password = ISNULL(@Password, Password),
                        FromEmail = @FromEmail, FromName = @FromName, ReplyTo = @ReplyTo,
                        UpdatedById = @By, UpdatedDate = GETDATE()
                    WHERE Id = 1",
                    new
                    {
                        s.IsEnabled, s.Provider, s.SmtpHost, s.SmtpPort, s.UseSsl, s.Username, s.Password,
                        s.FromEmail, s.FromName, s.ReplyTo, By = byUserId
                    });
        }

        public void ClearPassword(int byUserId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute("UPDATE EmailSetting SET Password = NULL, UpdatedById = @By, UpdatedDate = GETDATE() WHERE Id = 1",
                    new { By = byUserId });
        }

        public void Log(int? userId, string to, string subject, string purpose, bool sent, string response, int ms)
        {
            if (response != null && response.Length > 1000) response = response.Substring(0, 1000);
            if (subject  != null && subject.Length  > 300)  subject  = subject.Substring(0, 300);
            using (var c = new SqlConnection(_conn))
                c.Execute(@"INSERT INTO EmailLog (UserId, ToEmail, Subject, Purpose, IsSent, Response, DurationMs)
                            VALUES (@UserId, @To, @Subject, @Purpose, @Sent, @Response, @Ms)",
                    new { UserId = userId, To = to, Subject = subject, Purpose = purpose, Sent = sent, Response = response, Ms = ms });
        }

        public List<EmailLogRow> RecentLog(int rows)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<EmailLogRow>(
                    "SELECT TOP (@N) Id, ToEmail, Subject, Purpose, IsSent, Response, DurationMs, AddedDate FROM EmailLog ORDER BY Id DESC",
                    new { N = rows }).ToList();
        }
    }
}
