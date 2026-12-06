using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>SQL used only by the mobile app API (App/webservice/*).</summary>
    public class MobileAppRepository
    {
        private readonly string _conn;

        public MobileAppRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        // ── Session tokens ───────────────────────────────────────────────────
        // One row per device login in UserAppSession (Database\CreateUserAppSessionTable.sql),
        // so a user can stay signed in on several devices. User.AppToken keeps the latest token
        // for older code. Until UserAppSession exists, everything falls back to User.AppToken
        // alone (one device at a time) — SQL error 208 = invalid object name.

        private const string UserColumns = @"
            u.Id, u.Username, u.Password, u.RoleId, r.RoleName, u.IsActive,
            u.IsLocked, u.IsDeleted, u.PackageId, u.UserBal, u.AppToken, u.UserPin";

        private static bool NoSessionTable(SqlException ex) => ex.Number == 208;

        /// <summary>User of an active app session (or legacy User.AppToken), or null.</summary>
        public User GetUserByAppToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            using (var c = new SqlConnection(_conn))
            {
                try
                {
                    var user = c.QueryFirstOrDefault<User>(@"
                        DECLARE @Uid INT = (SELECT TOP 1 UserId FROM UserAppSession
                                            WHERE Token = @Token AND IsActive = 1);

                        -- Last-seen time, written at most every 5 minutes per device
                        IF @Uid IS NOT NULL
                            UPDATE UserAppSession SET LastSeenDate = GETDATE()
                            WHERE Token = @Token
                              AND (LastSeenDate IS NULL OR LastSeenDate < DATEADD(MINUTE, -5, GETDATE()));

                        SELECT " + UserColumns + @"
                        FROM [User] u
                        LEFT JOIN [Role] r ON r.Id = u.RoleId
                        WHERE (@Uid IS NOT NULL AND u.Id = @Uid)
                           OR (@Uid IS NULL AND u.AppToken = @Token
                               -- a token issued through UserAppSession and logged out stays dead
                               AND NOT EXISTS (SELECT 1 FROM UserAppSession WHERE Token = @Token))",
                        new { Token = token });
                    return user;
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return c.QueryFirstOrDefault<User>(@"
                        SELECT " + UserColumns + @"
                        FROM [User] u
                        LEFT JOIN [Role] r ON r.Id = u.RoleId
                        WHERE u.AppToken = @Token",
                        new { Token = token });
                }
            }
        }

        /// <summary>
        /// Records a new device login. A new login on the same DeviceId replaces that device's
        /// old session; other devices stay signed in. maxDevices &gt; 0 signs out the oldest
        /// sessions beyond that count. Returns false when UserAppSession does not exist yet
        /// (the token is then only kept in User.AppToken).
        /// </summary>
        public bool SaveAppLogin(int userId, string appToken, string fireToken,
            string deviceId = null, string deviceName = null, string ipAddress = null,
            string appVersion = null, int maxDevices = 0)
        {
            using (var c = new SqlConnection(_conn))
            {
                // Legacy single token + Firebase token on the user row (kept for older code)
                c.Execute(@"
                    UPDATE [User]
                    SET AppToken      = @AppToken,
                        Firebasetoken = CASE WHEN ISNULL(@FireToken, '') = '' THEN Firebasetoken ELSE @FireToken END,
                        RetryCount    = 0,
                        UpdatedDate   = GETDATE()
                    WHERE Id = @UserId",
                    new { UserId = userId, AppToken = appToken, FireToken = fireToken });

                try
                {
                    c.Execute(@"
                        SET XACT_ABORT ON;
                        BEGIN TRAN;

                        IF ISNULL(@DeviceId, '') <> ''
                            UPDATE UserAppSession SET IsActive = 0, LogoutDate = GETDATE()
                            WHERE UserId = @UserId AND DeviceId = @DeviceId AND IsActive = 1;

                        INSERT INTO UserAppSession
                            (UserId, Token, DeviceId, DeviceName, FireToken, IPAddress, AppVersion,
                             LoginDate, LastSeenDate, IsActive)
                        VALUES
                            (@UserId, @AppToken, NULLIF(@DeviceId, ''), NULLIF(@DeviceName, ''),
                             NULLIF(@FireToken, ''), @IPAddress, NULLIF(@AppVersion, ''),
                             GETDATE(), GETDATE(), 1);

                        IF @MaxDevices > 0
                            UPDATE s SET IsActive = 0, LogoutDate = GETDATE()
                            FROM UserAppSession s
                            WHERE s.UserId = @UserId AND s.IsActive = 1
                              AND s.Id NOT IN (SELECT TOP (@MaxDevices) Id FROM UserAppSession
                                               WHERE UserId = @UserId AND IsActive = 1
                                               ORDER BY Id DESC);

                        COMMIT;",
                        new
                        {
                            UserId     = userId,
                            AppToken   = appToken,
                            FireToken  = Cut(fireToken, 500),
                            DeviceId   = Cut(deviceId?.Trim(), 100),
                            DeviceName = Cut(deviceName?.Trim(), 100),
                            IPAddress  = Cut(ipAddress, 50),
                            AppVersion = Cut(appVersion?.Trim(), 20),
                            MaxDevices = maxDevices
                        });
                    return true;
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return false;
                }
            }
        }

        /// <summary>Signs out one device (this token). Returns true when a session was closed.</summary>
        public bool Logout(string token)
        {
            using (var c = new SqlConnection(_conn))
            {
                int legacy = c.Execute(
                    "UPDATE [User] SET AppToken = NULL, UpdatedDate = GETDATE() WHERE AppToken = @Token",
                    new { Token = token });
                try
                {
                    int rows = c.Execute(@"
                        UPDATE UserAppSession SET IsActive = 0, LogoutDate = GETDATE()
                        WHERE Token = @Token AND IsActive = 1",
                        new { Token = token });
                    return rows > 0 || legacy > 0;
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return legacy > 0;
                }
            }
        }

        /// <summary>
        /// Signs the user out on every device (or every device except <paramref name="keepToken"/>).
        /// Returns how many device sessions were closed.
        /// </summary>
        public int LogoutAll(int userId, string keepToken = null)
        {
            using (var c = new SqlConnection(_conn))
            {
                int legacy = c.Execute(@"
                    UPDATE [User] SET AppToken = NULL, UpdatedDate = GETDATE()
                    WHERE Id = @UserId AND AppToken IS NOT NULL
                      AND (@Keep IS NULL OR AppToken <> @Keep)",
                    new { UserId = userId, Keep = keepToken });
                try
                {
                    return c.Execute(@"
                        UPDATE UserAppSession SET IsActive = 0, LogoutDate = GETDATE()
                        WHERE UserId = @UserId AND IsActive = 1
                          AND (@Keep IS NULL OR Token <> @Keep)",
                        new { UserId = userId, Keep = keepToken });
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return legacy;
                }
            }
        }

        /// <summary>Devices the user is signed in on, newest first (empty without UserAppSession).</summary>
        public List<AppDeviceRow> GetActiveSessions(int userId)
        {
            using (var c = new SqlConnection(_conn))
            {
                try
                {
                    return c.Query<AppDeviceRow>(@"
                        SELECT Id AS SessionId, Token, DeviceId, DeviceName, IPAddress, AppVersion,
                               LoginDate, LastSeenDate
                        FROM UserAppSession
                        WHERE UserId = @UserId AND IsActive = 1
                        ORDER BY Id DESC",
                        new { UserId = userId }).ToList();
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return new List<AppDeviceRow>();
                }
            }
        }

        /// <summary>Signs out one of the user's own devices by its SessionId.</summary>
        public bool LogoutSession(int userId, long sessionId)
        {
            using (var c = new SqlConnection(_conn))
            {
                try
                {
                    return c.Execute(@"
                        UPDATE UserAppSession SET IsActive = 0, LogoutDate = GETDATE()
                        WHERE Id = @Id AND UserId = @UserId AND IsActive = 1",
                        new { Id = sessionId, UserId = userId }) > 0;
                }
                catch (SqlException ex) when (NoSessionTable(ex))
                {
                    return false;
                }
            }
        }

        private static string Cut(string s, int max) =>
            string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s.Substring(0, max));

        public decimal GetUserBalance(int userId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<decimal?>(
                    "SELECT UserBal FROM [User] WHERE Id = @Id", new { Id = userId }) ?? 0m;
        }

        public (decimal Balance, decimal OutStanding) GetUserBalances(int userId)
        {
            using (var c = new SqlConnection(_conn))
            {
                var row = c.QueryFirstOrDefault(
                    "SELECT ISNULL(UserBal, 0) AS Bal, ISNULL(UserOutStandingBal, 0) AS OutBal FROM [User] WHERE Id = @Id",
                    new { Id = userId });
                return row == null ? (0m, 0m) : ((decimal)row.Bal, (decimal)row.OutBal);
            }
        }

        // ── Operators ────────────────────────────────────────────────────────

        public List<AppOperatorRow> GetOperators(int? opTypeId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<AppOperatorRow>(@"
                    SELECT o.Id, o.Name AS OperatorName, o.OpCode AS OperatorCode,
                           o.OpTypeId, t.TypeName AS OperatorType
                    FROM [Operator] o
                    LEFT JOIN OperatorType t ON t.Id = o.OpTypeId
                    WHERE o.IsActive = 1
                      AND (@OpTypeId IS NULL OR o.OpTypeId = @OpTypeId)
                    ORDER BY o.Name",
                    new { OpTypeId = opTypeId }).ToList();
        }

        // ── Password / OTP ───────────────────────────────────────────────────

        public void UpdatePassword(int userId, string password)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE [User]
                    SET Password = @Password, OTP = NULL, ResetCode = NULL,
                        IsLocked = CASE WHEN RetryCount >= 5 THEN 0 ELSE IsLocked END,   -- lifts a retry lock only
                        RetryCount = 0, UpdatedDate = GETDATE(), UpdatedById = @UserId
                    WHERE Id = @UserId",
                    new { UserId = userId, Password = password });
        }

        /// <summary>
        /// Wrong OTP: counts the attempt and burns the OTP after 5 tries, so a 6-digit code
        /// can't be brute-forced. A fresh OTP has to be requested after that.
        /// </summary>
        public void RecordOtpFailure(int userId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE [User]
                    SET RetryCount = RetryCount + 1,
                        OTP        = CASE WHEN RetryCount + 1 >= 5 THEN NULL ELSE OTP END,
                        ResetCode  = CASE WHEN RetryCount + 1 >= 5 THEN NULL ELSE ResetCode END
                    WHERE Id = @UserId",
                    new { UserId = userId });
        }

        /// <summary>Stores the OTP in User.OTP and its expiry (yyyyMMddHHmmss) in User.ResetCode.</summary>
        public void SaveOtp(int userId, string otp, DateTime expiry)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(
                    "UPDATE [User] SET OTP = @Otp, ResetCode = @Expiry WHERE Id = @UserId",
                    new { UserId = userId, Otp = otp, Expiry = expiry.ToString("yyyyMMddHHmmss") });
        }
    }
}
