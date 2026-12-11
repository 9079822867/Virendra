using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;
using Newtonsoft.Json;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;
using VIRENDRA.Services;

namespace VIRENDRA.Controllers
{
    /// <summary>
    /// Mobile app API (same routes / response shape as the STC app):
    ///   POST App/webservice/Login | ChangePass | ResendOTP | ForgetPass
    ///        App/webservice/RechargeCall | Operator | Commission | OperatorSlabCommission
    ///        App/webservice/BalanceCheck | DashboardHome | RechargeReport | TransactionReport | BookComplain
    /// Login returns TOKENID; every other call sends it as Tokenid. Each login is its own device
    /// session (UserAppSession), so one user can be signed in on many devices at once:
    ///        App/webservice/Logout (this device) | LogoutAll (ExceptCurrent=1 keeps this one)
    ///        App/webservice/DeviceList | LogoutDevice (SessionId)
    ///
    ///        App/webservice/PaymentRequestMaster | PaymentRequest | PaymentRequestList
    ///        App/webservice/OutstandingReport | UserProfile | UpdateProfile
    ///        App/webservice/RechargeLookup (number → operator/circle) | BrowsePlan
    ///
    ///        App/webservice/KycStatus | KycUpload | KycDocument | KycAadhaar | KycPan
    ///        App/webservice/KycAadhaarDigilocker | KycAadhaarDigilockerStatus
    ///
    /// ERROR codes: 0 OK, 1 invalid username, 2 not found / inactive, 3 locked,
    ///              4 invalid password / OTP, 5 unexpected, 9 authentication, 11 bad parameters,
    ///              13 KYC not approved (non-admin users can only call Login, password and Kyc* until
    ///              an admin approves all 4 documents — same rule as the web KycGateAttribute),
    ///              14 DigiLocker consent not finished yet (KycAadhaarDigilockerStatus; retry later).
    /// </summary>
    [RoutePrefix("App/webservice")]
    [VIRENDRA.Infrastructure.ApiActivityLog]
    public class MobileAppController : ApiController
    {

        private const int  OTP_VALID_MINUTES  = 10;
        private const string KYC_ERROR   = "13";
        private const string KYC_MESSAGE = "KYC not approved. Please upload your KYC documents and wait for admin approval.";

        // App contract uses exact property names (ERROR, STATUSCODE…), not the API's camelCase
        private static readonly JsonSerializerSettings _json = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            DateFormatString  = "yyyy-MM-dd HH:mm:ss"
        };

        private readonly UserRepository        _userRepo = new UserRepository();
        private readonly TransactionRepository _txnRepo  = new TransactionRepository();
        private readonly PackageRepository     _pkgRepo  = new PackageRepository();
        private readonly MobileAppRepository   _appRepo  = new MobileAppRepository();
        private readonly KycRepository         _kycRepo  = new KycRepository();
        private readonly PaymentRequestRepository _payRepo     = new PaymentRequestRepository();
        private readonly ProfileRepository        _profileRepo = new ProfileRepository();
        private readonly RechargeRepository       _rcRepo      = new RechargeRepository();
        private readonly Services.RechargeService _rechargeSvc =
            new Services.RechargeService(new RechargeRepository());
        private readonly Services.ComplaintService _complaintSvc =
            new Services.ComplaintService(new ComplaintRepository(), new RechargeRepository());

        #region Login

        [HttpPost]
        [Route("Login")]
        public IHttpActionResult Login([FromBody] AppLoginRequest ld)
        {
            if (ld == null || string.IsNullOrWhiteSpace(ld.Name) || string.IsNullOrWhiteSpace(ld.Pass))
                return Reply(LoginFail("11", "Username and password are required"));

            try
            {
                string ip       = ClientIp();
                string username = ld.Name.Trim();

                // Brute-force guard (shared with the web sign-in)
                TimeSpan? wait = LoginRateLimiter.LoginBlocked(ip, username);
                if (wait != null)
                    return Reply(LoginFail("6", LoginRateLimiter.Message(wait.Value)));

                User user = _userRepo.GetUserByUsername(username);

                // Unknown user and wrong password get the same answer, so usernames can't be probed
                if (user == null || user.IsDeleted || user.Password != ld.Pass)
                {
                    if (user != null && !user.IsDeleted) _userRepo.UpdateRetryCount(user.Id, user.RetryCount + 1);
                    TimeSpan? blocked = LoginRateLimiter.LoginFailed(ip, username);
                    return Reply(blocked != null ? LoginFail("6", LoginRateLimiter.FailedMessage(blocked, username))
                                                 : LoginFail("4", LoginRateLimiter.FailedMessage(null, username)));
                }

                // Account state is only revealed to someone who knows the password
                if (user.IsLocked)
                    return Reply(LoginFail("3", "USER LOCKED. Please contact administrator."));
                if (!user.IsActive)
                    return Reply(LoginFail("2", "USER INACTIVE. Please contact administrator."));

                LoginRateLimiter.LoginSucceeded(username);
                if (user.RetryCount > 0) _userRepo.UpdateRetryCount(user.Id, 0);

                string token = Guid.NewGuid().ToString("N");
                // One session per device: other devices stay signed in (Web.config AppMaxDevices caps it)
                _appRepo.SaveAppLogin(user.Id, token, ld.FireToken,
                    deviceId: ld.IMEI, deviceName: ld.DeviceName, ipAddress: ClientIp(),
                    appVersion: ld.Version, maxDevices: MaxDevices);

                // Login still succeeds without KYC so the app can upload documents with this token
                var kyc = _kycRepo.GetStatus(user.Id);
                bool kycOk = IsAdminRole(user) || kyc.IsApproved;

                return Reply(new AppUserLogResponse
                {
                    ERROR        = "0",
                    STATUSCODE   = "1",
                    MESSAGE      = "Login Success",
                    TOKENID      = token,
                    USERID       = user.Id.ToString(CultureInfo.InvariantCulture),
                    SHOPNAME     = user.Username,
                    MOBILENUMBER = user.Username,
                    EMAIL        = string.Empty,
                    ROLEID       = (user.RoleId ?? RoleConstants.Retailer).ToString(CultureInfo.InvariantCulture),
                    USERTYPE     = user.RoleName ?? string.Empty,
                    BALANCE      = (user.UserBal ?? 0m).ToString("0.00", CultureInfo.InvariantCulture),
                    OTPCheck     = "True",
                    KYCAPPROVED  = kycOk ? "True" : "False",
                    KYCSTATUS    = kycOk ? "Approved" : kyc.OverallStatus
                });
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/Login");
                return Reply(LoginFail("5", "Unexpected error"));
            }
        }

        private static AppUserLogResponse LoginFail(string error, string message)
            => new AppUserLogResponse { ERROR = error, STATUSCODE = "2", OTPCheck = "True", MESSAGE = message };

        #endregion

        #region Change / Forgot Password

        [HttpPost]
        [Route("ChangePass")]
        public IHttpActionResult ChangePass([FromBody] AppChangePassRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.OldPassword) || string.IsNullOrWhiteSpace(req.Password))
                return Reply(Signup("11", "3", "Old and new password are required"));
            if (req.Password.Length < 4)
                return Reply(Signup("11", "3", "New password must be at least 4 characters"));

            try
            {
                User user = AuthUser(req.Tokenid);
                if (user == null)
                    return Reply(Signup("9", "3", "Authentication error!"));

                if (user.Password != req.OldPassword)
                    return Reply(Signup("3", "3", "Old password is incorrect"));
                if (req.OldPassword == req.Password)
                    return Reply(Signup("3", "3", "New password must be different from old password"));

                _appRepo.UpdatePassword(user.Id, req.Password);
                LoginRateLimiter.LoginSucceeded(user.Username);   // new password: lift a wrong-password block
                return Reply(Signup("0", "1", "Password Change has been successfully"));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/ChangePass");
                return Reply(Signup("5", "3", "Unexpected error"));
            }
        }

        /// <summary>Step 1 of forgot password: generates an OTP valid for 10 minutes.</summary>
        [HttpPost]
        [Route("ResendOTP")]
        public IHttpActionResult ResendOTP([FromBody] AppResendOtpRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Mobileno))
                return Reply(Signup("11", "3", "Invalid Request Parameters"));

            return Reply(SendForgotOtp(req.Mobileno.Trim()));
        }

        /// <summary>
        /// Step 2 of forgot password: Mobileno + OTP + new Password.
        /// Called without OTP it behaves like ResendOTP (generates and sends the OTP).
        /// </summary>
        [HttpPost]
        [Route("ForgetPass")]
        [Route("ForgotPass")]
        public IHttpActionResult ForgetPass([FromBody] AppForgetPassRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Mobileno))
                return Reply(Signup("11", "3", "Invalid Request Parameters"));

            if (string.IsNullOrWhiteSpace(req.OTP))
                return Reply(SendForgotOtp(req.Mobileno.Trim()));

            if (string.IsNullOrWhiteSpace(req.Password) || req.Password.Length < 4)
                return Reply(Signup("11", "3", "New password must be at least 4 characters"));

            try
            {
                // Guessing OTPs counts against the same per-IP sign-in limit
                string ip = ClientIp();
                TimeSpan? wait = LoginRateLimiter.BlockedFor(LoginRateLimiter.LoginIp, ip);
                if (wait != null)
                    return Reply(Signup("6", "3", LoginRateLimiter.Message(wait.Value)));

                User user = _userRepo.GetUserByUsername(req.Mobileno.Trim());
                if (user == null || user.IsDeleted || !user.IsActive)
                {
                    LoginRateLimiter.Hit(LoginRateLimiter.LoginIp, ip);
                    return Reply(Signup("3", "3", "Sorry OTP is InValid !!"));
                }

                if (string.IsNullOrEmpty(user.OTP) || !OtpMatches(user.OTP, req.OTP.Trim()))
                {
                    if (!string.IsNullOrEmpty(user.OTP)) _appRepo.RecordOtpFailure(user.Id);
                    LoginRateLimiter.Hit(LoginRateLimiter.LoginIp, ip);
                    return Reply(Signup("3", "3", "Sorry OTP is InValid !!"));
                }

                if (!DateTime.TryParseExact(user.ResetCode, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateTime expiry) || expiry < DateTime.Now)
                    return Reply(Signup("2", "2", "Sorry your OTP has been expire"));

                // Also clears OTP / ResetCode / RetryCount (unlocks a retry-locked password)
                _appRepo.UpdatePassword(user.Id, req.Password);
                LoginRateLimiter.LoginSucceeded(user.Username);   // new password: lift a wrong-password block
                return Reply(Signup("0", "1", "Password has been successfully changed"));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/ForgetPass");
                return Reply(Signup("5", "3", "Unexpected error"));
            }
        }

        private AppSignupResponse SendForgotOtp(string username)
        {
            try
            {
                // Limit OTP sends (SMS cost / flooding a number): per username and per IP
                string ip = ClientIp();
                TimeSpan? wait = LoginRateLimiter.BlockedFor(LoginRateLimiter.OtpIp, ip)
                              ?? LoginRateLimiter.BlockedFor(LoginRateLimiter.OtpUser, username);
                if (wait != null)
                    return Signup("6", "3", LoginRateLimiter.Message(wait.Value));
                LoginRateLimiter.Hit(LoginRateLimiter.OtpIp, ip);
                LoginRateLimiter.Hit(LoginRateLimiter.OtpUser, username);

                User user = _userRepo.GetUserByUsername(username);

                // Same reply whether or not the user exists, so usernames can't be probed
                var reply = Signup("0", "1", "OTP has been sent to your registered mobile number");
                reply.Time = (OTP_VALID_MINUTES * 60).ToString(CultureInfo.InvariantCulture);

                if (user == null || user.IsDeleted || !user.IsActive)
                    return reply;

                string otp = NewOtp();
                _appRepo.SaveOtp(user.Id, otp, DateTime.Now.AddMinutes(OTP_VALID_MINUTES));
                SendOtpSms(user, otp);

                return reply;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/SendForgotOtp");
                return Signup("5", "3", "Unexpected error");
            }
        }

        /// <summary>
        /// Texts the OTP through Setup > SMS Settings (see SmsLog for each attempt). When SMS is off
        /// the OTP is only stored in User.OTP; it is never returned in the API response either way.
        /// The app gets the same reply whether or not the SMS went out, so usernames can't be probed.
        /// </summary>
        private void SendOtpSms(User user, string otp)
        {
            string mobile = null;
            try { mobile = new SmsRepository().GetUserMobile(user.Id); }
            catch (Exception ex) { ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/SendOtpSms mobile"); }

            SmsService.SendOtp(user.Id, mobile ?? user.Username, otp, OTP_VALID_MINUTES, "ForgotPassword");
        }

        private static string NewOtp()
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                var bytes = new byte[4];
                rng.GetBytes(bytes);
                return (BitConverter.ToUInt32(bytes, 0) % 1000000).ToString("D6", CultureInfo.InvariantCulture);
            }
        }

        private static bool OtpMatches(string expected, string actual)
        {
            if (expected.Length != actual.Length) return false;
            int diff = 0;
            for (int i = 0; i < expected.Length; i++) diff |= expected[i] ^ actual[i];
            return diff == 0;
        }

        #endregion

        #region Commission

        [HttpPost]
        [Route("Commission")]
        [Route("CommissionList")]
        public IHttpActionResult Commission([FromBody] AppTokenRequest req)
        {
            var res = new AppCommissionResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                var rows = _pkgRepo.GetCommissionsByUser(user.Id)
                    .Select(c => new AppCommissionRow
                    {
                        OperatorId   = c.OperatorId,
                        OperatorName = c.OperatorName,
                        OperatorCode = c.OperatorCode,
                        PackageName  = c.PackageName,
                        Commission   = c.CommValue,
                        CommType     = c.CommType
                    }).ToList();

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.Commissionlist = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/Commission");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Reports

        [HttpPost]
        [Route("RechargeReport")]
        public IHttpActionResult RechargeReport([FromBody] AppRechargeReportRequest req)
        {
            var res = new AppReportResponse<AppRechargeRow>();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                DateTime from = ParseDate(req.Startdate) ?? DateTime.Today;
                DateTime to   = ParseDate(req.Enddate)   ?? DateTime.Today;
                if (to < from) { var t = from; from = to; to = t; }

                var rows = _txnRepo.GetRechargeHistory(user.Id, from, to, StatusFilter(req.status), req.MobileNo)
                    .Select(r => new AppRechargeRow
                    {
                        RecId         = r.RecId,
                        TxnId         = r.TxnId,
                        OurRefTxnId   = r.OurRefTxnId,
                        OperatorTxnId = r.ApiTxnId,
                        MobileNo      = r.Number,
                        Operator      = r.Operator,
                        Amount        = r.Amount,
                        Commission    = r.Commission,
                        Status        = r.Status,
                        StatusMsg     = r.StatusMsg,
                        Date          = r.Date
                    }).ToList();

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.TOTAL      = rows.Count;
                res.REPORT     = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/RechargeReport");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        [HttpPost]
        [Route("TransactionReport")]
        [Route("TxnReport")]
        public IHttpActionResult TransactionReport([FromBody] AppTxnReportRequest req)
        {
            var res = new AppReportResponse<AppTxnRow>();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                // Default: last 30 days
                DateTime to   = ParseDate(req.Enddate)   ?? DateTime.Today;
                DateTime from = ParseDate(req.Startdate) ?? to.AddDays(-30);
                if (to < from) { var t = from; from = to; to = t; }

                int pageIndex = req.PageIndex > 0 ? req.PageIndex : 1;
                int pageSize  = req.PageSize  > 0 ? Math.Min(req.PageSize, 200) : 20;

                var all = _txnRepo.GetTransactionHistory(user.Id, from, to, null, null);

                var rows = all
                    .Skip((pageIndex - 1) * pageSize)
                    .Take(pageSize)
                    .Select(t => new AppTxnRow
                    {
                        TxnId       = t.TxnId,
                        Type        = t.Type,
                        Description = t.Description,
                        Credit      = t.Credit,
                        Debit       = t.Debit,
                        Balance     = t.Balance,
                        Date        = t.Date
                    }).ToList();

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.TOTAL      = all.Count;
                res.REPORT     = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/TransactionReport");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Book Complain

        [HttpPost]
        [Route("BookComplain")]
        public IHttpActionResult BookComplain([FromBody] AppComplainRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.RecID))
                return Reply(Signup("11", "3", "Recharge id is required"));

            try
            {
                User user = AuthUser(req.Tokenid);
                if (user == null)
                    return Reply(Signup("9", "2", "Authentication error!"));
                if (KycBlocked(user))
                    return Reply(Signup(KYC_ERROR, "2", KYC_MESSAGE));

                var result = _complaintSvc.Book(req.RecID, req.Remark, user.Id, user.Id);
                return Reply(result.Status == ComplaintBookStatus.Booked
                    ? Signup("0", "1", result.Message)
                    : Signup("0", "3", result.Message));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/BookComplain");
                return Reply(Signup("5", "2", "Unexpected error"));
            }
        }

        #endregion

        #region Recharge

        /// <summary>
        /// Same pipeline as the web Recharge page (RechargeService: validation SP → routing →
        /// usp_RechargeCreate → vendor API → usp_UpdateRechargeStatus, refund on failure).
        /// </summary>
        [HttpPost]
        [Route("RechargeCall")]
        [Route("Recharge")]
        public IHttpActionResult RechargeCall([FromBody] AppRechargeRequest req)
        {
            var res = new AppRechargeResponse { STATUS = "Recharge Failed", STATUSCODE = "3" };

            if (req == null || string.IsNullOrWhiteSpace(req.MobileNo) || string.IsNullOrWhiteSpace(req.Operator))
            {
                res.ERROR = "11"; res.MESSAGE = "Invalid Request Parameters";
                return Reply(res);
            }

            User user = AuthUser(req.TokenID);
            if (user == null)
            {
                res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                return Reply(res);
            }
            if (KycBlocked(user))
            {
                res.ERROR = KYC_ERROR; res.MESSAGE = KYC_MESSAGE;
                return Reply(res);
            }

            // Transaction PIN: checked only when the user has one set
            if (!string.IsNullOrWhiteSpace(user.UserPin) &&
                !OtpMatches(user.UserPin.Trim(), (req.Pin ?? string.Empty).Trim()))
            {
                res.ERROR = "12"; res.MESSAGE = "Pin Invaild";
                return Reply(res);
            }

            string mobile = req.MobileNo.Trim();
            if (mobile.Length < 6 || mobile.Length > 15 || !mobile.All(char.IsDigit))
            {
                res.ERROR = "11"; res.MESSAGE = "Invalid Mobile No";
                return Reply(res);
            }

            if (!int.TryParse(req.Operator.Trim(), out int opId) || opId <= 0)
            {
                res.ERROR = "11"; res.MESSAGE = "Invalid Operator";
                return Reply(res);
            }

            if (!decimal.TryParse(req.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount) ||
                amount <= 0 || amount > 99999)
            {
                res.ERROR = "10"; res.MESSAGE = "Amount Invaild";
                return Reply(res);
            }

            int.TryParse(!string.IsNullOrWhiteSpace(req.CircleId) ? req.CircleId : req.CricleID, out int circleId);

            try
            {
                var result = _rechargeSvc.ProcessRecharge(new RechargeRequestModel
                {
                    OperatorId = opId,
                    CircleId   = circleId,
                    CustomerNo = mobile,
                    Amount     = amount,
                    RCTypeId   = 1,
                    UserTxnId  = string.IsNullOrWhiteSpace(req.RefTxnId) ? null : req.RefTxnId.Trim()
                }, user.Id, user.Id);

                res.ERROR         = "0";
                res.MESSAGE       = result.Message;
                res.RECID         = result.RecId > 0 ? result.RecId.ToString(CultureInfo.InvariantCulture) : null;
                res.TXNID         = result.UserTxnId;
                res.OPERATORTXNID = result.ApiTxnId;

                if (result.Success)        { res.STATUS = "Recharge SUCCESS";          res.STATUSCODE = "1"; }
                else if (result.IsPending) { res.STATUS = "Recharge Under Processing"; res.STATUSCODE = "2"; }
                else                       { res.STATUS = "Recharge FAILED";           res.STATUSCODE = "3"; }
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/RechargeCall");
                // Debit may already exist — tell the app to check the report, not to retry blindly
                res.ERROR      = "5";
                res.STATUS     = "Status Not Availble, Please Check Recharge Report";
                res.STATUSCODE = "2";
                res.MESSAGE    = "Unexpected error";
            }

            try { res.WBalance = _appRepo.GetUserBalance(user.Id).ToString("0.00", CultureInfo.InvariantCulture); }
            catch { /* balance is informational */ }

            return Reply(res);
        }

        #endregion

        #region Operator List / Slab Commission

        [HttpPost]
        [Route("Operator")]
        [Route("OperatorList")]
        public IHttpActionResult OperatorList([FromBody] AppOperatorRequest req)
        {
            var res = new AppOperatorResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                int? opTypeId = int.TryParse(req.mode, out int t) && t > 0 ? t : (int?)null;
                var rows = _appRepo.GetOperators(opTypeId);

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Data Found";
                res.Operator   = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/OperatorList");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Commission of the user's package for one operator.</summary>
        [HttpPost]
        [Route("OperatorSlabCommission")]
        public IHttpActionResult OperatorSlabCommission([FromBody] AppSlabCommissionRequest req)
        {
            var res = new AppCommissionResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }
                if (!int.TryParse(req.Operator, out int opId) || opId <= 0)
                {
                    res.ERROR = "11"; res.STATUSCODE = "2"; res.MESSAGE = "Invalid Operator";
                    return Reply(res);
                }

                var rows = _pkgRepo.GetCommissionsByUser(user.Id)
                    .Where(c => c.OperatorId == opId)
                    .Select(c => new AppCommissionRow
                    {
                        OperatorId   = c.OperatorId,
                        OperatorName = c.OperatorName,
                        OperatorCode = c.OperatorCode,
                        PackageName  = c.PackageName,
                        Commission   = c.CommValue,
                        CommType     = c.CommType
                    }).ToList();

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.Commissionlist = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/OperatorSlabCommission");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Balance Check

        [HttpPost]
        [VIRENDRA.Infrastructure.SkipActivityLog]   // polled by the app — too frequent to log
        [Route("BalanceCheck")]
        [Route("Balance")]
        public IHttpActionResult BalanceCheck([FromBody] AppTokenRequest req)
        {
            var res = new AppBalanceResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                var (bal, outBal) = _appRepo.GetUserBalances(user.Id);

                res.ERROR              = "0";
                res.STATUSCODE         = "1";
                res.MESSAGE            = "SUCCESS";
                res.WBalance           = bal.ToString("0.00", CultureInfo.InvariantCulture);
                res.OutStandingBalance = outBal.ToString("0.00", CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/BalanceCheck");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Dashboard

        [HttpPost]
        [Route("DashboardHome")]
        [Route("Dashboard")]
        public IHttpActionResult DashboardHome([FromBody] AppDashboardRequest req)
        {
            var res = new AppDashboardResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                // Today's figures (same source as the web dashboard)
                var stats = _txnRepo.GetDashboardStats(user.Id);

                // Last 10 recharges in the requested range (default: last 30 days)
                DateTime to   = ParseDate(req.ToDate)   ?? DateTime.Today;
                DateTime from = ParseDate(req.FormDate) ?? to.AddDays(-30);
                if (to < from) { var t = from; from = to; to = t; }

                var last = _txnRepo.GetRechargeHistory(user.Id, from, to, null, null)
                    .Take(10)
                    .Select(r => new AppRechargeRow
                    {
                        RecId         = r.RecId,
                        TxnId         = r.TxnId,
                        OurRefTxnId   = r.OurRefTxnId,
                        OperatorTxnId = r.ApiTxnId,
                        MobileNo      = r.Number,
                        Operator      = r.Operator,
                        Amount        = r.Amount,
                        Commission    = r.Commission,
                        Status        = r.Status,
                        StatusMsg     = r.StatusMsg,
                        Date          = r.Date
                    }).ToList();

                res.ERROR          = "0";
                res.STATUSCODE     = "1";
                res.MESSAGE        = "SUCCESS";
                res.Commission     = stats.TodayEarning.ToString("0.00", CultureInfo.InvariantCulture);
                res.OpeningBalance = stats.OpeningBalance.ToString("0.00", CultureInfo.InvariantCulture);
                res.ClosingBalance = stats.ClosingBalance.ToString("0.00", CultureInfo.InvariantCulture);
                res.TopUpAmount    = stats.CreditBalance.ToString("0.00", CultureInfo.InvariantCulture);
                FillNotices(res, user.Id, user.RoleId ?? RoleConstants.Retailer);
                res.TodayData      = new AppDashboardToday
                {
                    SuccessAmount = stats.SuccessAmount,
                    FailedAmount  = stats.FailedAmount,
                    TotalCount    = stats.TotalTxnCount,
                    SuccessCount  = stats.SuccessCount,
                    FailedCount   = stats.FailedCount,
                    PendingCount  = stats.PendingCount
                };
                res.LastRecharge = last;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/DashboardHome");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>
        /// Web portal notifications for the app dashboard (client #4): Notification = ticker / pop-up text,
        /// Popups = pop-ups and pamphlets (shown on every login), Banners = dashboard photo slides.
        /// </summary>
        private void FillNotices(AppDashboardResponse res, int userId, byte roleId)
        {
            res.Notification = string.Empty;
            try
            {
                var live = new NotificationRepository().GetForUser(userId, roleId);
                string root = Request.RequestUri.GetLeftPart(UriPartial.Authority);
                Func<PortalNotification, AppNotice> map = n => new AppNotice
                {
                    Id       = n.Id,
                    Title    = n.Title,
                    Message  = n.Message ?? string.Empty,
                    Type     = n.NotifyType,
                    ImageUrl = n.ImageUrl == null ? string.Empty : root + n.ImageUrl
                };

                res.Popups  = live.Where(n => n.IsPopup).Take(5).Select(map).ToList();
                res.Banners = live.Where(n => n.IsBanner && n.ImageUrl != null).Select(map).ToList();
                res.Notification = string.Join("  |  ", live
                    .Where(n => (n.IsMarquee || n.IsPopup) && !string.IsNullOrWhiteSpace(n.Message))
                    .Select(n => n.Title + ": " + n.Message.Replace("\r", " ").Replace("\n", " ")));
            }
            catch (Exception ex)
            {
                // Notifications are extra: never fail the dashboard because of them.
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/DashboardHome notices");
            }
        }

        #endregion

        #region KYC

        /// <summary>The user's 4 KYC documents with status / rejection reason.</summary>
        [HttpPost]
        [Route("KycStatus")]
        public IHttpActionResult KycStatus([FromBody] AppTokenRequest req)
        {
            var res = new AppKycStatusResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                return Reply(BuildKycStatus(user, "KYC status"));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycStatus");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        /// <summary>
        /// Uploads one document photo (jpg / jpeg / png only, max 2 MB). Either
        ///   multipart/form-data: Tokenid, Category, file
        ///   JSON: { Tokenid, Category, FileName, FileBase64 }
        /// Replying with the updated KycStatus on success.
        /// </summary>
        [HttpPost]
        [Route("KycUpload")]
        public async Task<IHttpActionResult> KycUpload()
        {
            var res = new AppKycStatusResponse { ERROR = "11", STATUSCODE = "2" };
            string token, category, fileName;
            byte[] data = null;

            try
            {
                if (Request.Content.IsMimeMultipartContent())
                {
                    var http = HttpContext.Current.Request;
                    token    = http.Form["Tokenid"] ?? http.Form["TokenID"];
                    category = http.Form["Category"];
                    HttpPostedFile file = http.Files["file"] ?? (http.Files.Count > 0 ? http.Files[0] : null);
                    fileName = file?.FileName;
                    if (file != null && file.ContentLength > KycConstants.MaxFileBytes)
                    {
                        res.MESSAGE = "File must be 2 MB or smaller.";
                        return Reply(res);
                    }
                    if (file != null && file.ContentLength > 0)
                    {
                        using (var ms = new MemoryStream())
                        {
                            file.InputStream.CopyTo(ms);
                            data = ms.ToArray();
                        }
                    }
                }
                else
                {
                    var body = JsonConvert.DeserializeObject<AppKycUploadRequest>(
                        await Request.Content.ReadAsStringAsync());
                    token    = body?.Tokenid;
                    category = body?.Category;
                    fileName = body?.FileName;

                    string b64 = body?.FileBase64;
                    if (!string.IsNullOrWhiteSpace(b64))
                    {
                        int comma = b64.IndexOf(',');
                        if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
                            b64 = b64.Substring(comma + 1);
                        if (b64.Length > (KycConstants.MaxFileBytes / 3 + 1) * 4 + 4)
                        {
                            res.MESSAGE = "File must be 2 MB or smaller.";
                            return Reply(res);
                        }
                        data = Convert.FromBase64String(b64.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycUpload");
                res.MESSAGE = "Invalid Request Parameters";
                return Reply(res);
            }

            try
            {
                User user = AuthUser(token);
                if (user == null)
                {
                    res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                string error = new KycService(_kycRepo).Upload(user.Id, (category ?? "").Trim(), fileName, data);
                if (error != null)
                {
                    res.MESSAGE = error;
                    return Reply(res);
                }

                return Reply(BuildKycStatus(user,
                    KycConstants.CategoryTitle(category.Trim()) + " uploaded. It will be reviewed by the admin."));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycUpload");
                res.ERROR = "5"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        /// <summary>Streams the caller's own uploaded document (image / pdf bytes).</summary>
        [HttpPost]
        [Route("KycDocument")]
        public IHttpActionResult KycDocument([FromBody] AppKycDocumentRequest req)
        {
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                    return Reply(Signup("9", "2", "Authentication error!"));

                string path = new KycService(_kycRepo).GetFilePath(user.Id, (req.Category ?? "").Trim());
                if (path == null)
                    return Reply(Signup("2", "2", "Document not found"));

                var msg = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(File.ReadAllBytes(path))
                };
                msg.Content.Headers.ContentType = new MediaTypeHeaderValue(KycService.MimeType(path));
                msg.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true, Private = true };
                return ResponseMessage(msg);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycDocument");
                return Reply(Signup("5", "2", "Unexpected error"));
            }
        }

        private AppKycStatusResponse BuildKycStatus(User user, string message) =>
            BuildKycStatus<AppKycStatusResponse>(user, message);

        private T BuildKycStatus<T>(User user, string message) where T : AppKycStatusResponse, new()
        {
            var kyc = _kycRepo.GetStatus(user.Id);
            bool ok = IsAdminRole(user) || kyc.IsApproved;

            return new T
            {
                ERROR       = "0",
                STATUSCODE  = "1",
                MESSAGE     = message,
                KYCAPPROVED = ok ? "True" : "False",
                KYCSTATUS   = ok ? "Approved" : kyc.OverallStatus,
                PANAPI      = KycIdService.ApiEnabled ? "True" : "False",
                AADHAARAPI  = KycIdService.ApiEnabled ? "True" : "False",
                AADHAAR     = Number(kyc.Detail?.AadhaarMasked, null, null, kyc.Detail?.AadhaarStatusId,
                                     kyc.Detail?.AadhaarVerifyMode, kyc.Detail?.AadhaarRemark),
                PAN         = Number(kyc.Detail?.PanNumber, kyc.Detail?.PanName,
                                     kyc.Detail?.PanDob?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                                     kyc.Detail?.PanStatusId, kyc.Detail?.PanVerifyMode, kyc.Detail?.PanRemark),
                DOCUMENTS   = KycConstants.Categories.Select(c =>
                {
                    var d = kyc.Get(c);
                    return new AppKycDocument
                    {
                        CATEGORY   = c,
                        TITLE      = KycConstants.CategoryTitle(c),
                        STATUSID   = (d?.StatusId ?? 0).ToString(CultureInfo.InvariantCulture),
                        STATUS     = KycConstants.StatusName(d?.StatusId),
                        REMARK     = d?.StatusId == KycConstants.Rejected ? (d.Remark ?? string.Empty) : string.Empty,
                        UPLOADEDON = d?.AddedbyDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty,
                        CANUPLOAD  = d?.StatusId == KycConstants.Approved ? "False" : "True"
                    };
                }).ToList()
            };
        }

        private static AppKycNumber Number(string number, string name, string dob, int? statusId, string mode, string remark) =>
            new AppKycNumber
            {
                NUMBER    = number ?? string.Empty,
                NAME      = name ?? string.Empty,
                DOB       = dob ?? string.Empty,
                STATUSID  = (statusId ?? 0).ToString(CultureInfo.InvariantCulture),
                STATUS    = KycConstants.NumberStatusName(statusId),
                MODE      = statusId == KycConstants.Approved ? (mode ?? KycConstants.ModeManual) : string.Empty,
                REMARK    = statusId == KycConstants.Rejected ? (remark ?? string.Empty) : string.Empty,
                CANSUBMIT = statusId == KycConstants.Approved ? "False" : "True"
            };

        /// <summary>Submit Aadhaar number (format + checksum checked, then verified by admin).</summary>
        [HttpPost]
        [Route("KycAadhaar")]
        public IHttpActionResult KycAadhaar([FromBody] AppKycAadhaarRequest req)
        {
            var res = new AppKycStatusResponse { ERROR = "11", STATUSCODE = "2" };
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                var r = new KycIdService(_kycRepo).SubmitAadhaar(user.Id, req.AadhaarNumber);
                if (!r.Ok)
                {
                    res.MESSAGE = r.Message;
                    return Reply(res);
                }
                return Reply(BuildKycStatus(user, r.Message));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycAadhaar");
                res.ERROR = "5"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        /// <summary>
        /// Aadhaar by DigiLocker (AADHAARAPI = "True"): saves AadhaarNumber (optional when already submitted)
        /// as Pending and returns DIGILOCKERURL for a webview. When the webview reaches RETURNURL, close it
        /// and call KycAadhaarDigilockerStatus.
        /// </summary>
        [HttpPost]
        [Route("KycAadhaarDigilocker")]
        public async Task<IHttpActionResult> KycAadhaarDigilocker([FromBody] AppKycAadhaarRequest req)
        {
            var res = new AppKycStatusResponse { ERROR = "11", STATUSCODE = "2" };
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                string returnUrl = KycIdService.DigiLockerReturnUrl(Request.RequestUri, "~/Kyc/DigiLockerDone");
                var r = await new KycIdService(_kycRepo).StartAadhaarDigiLockerAsync(user.Id, req.AadhaarNumber, returnUrl);

                var status = BuildKycStatus<AppKycDigiLockerResponse>(user, r.Message);
                if (!r.Ok) { status.ERROR = "11"; status.STATUSCODE = "2"; return Reply(status); }

                status.DIGILOCKERURL = r.Url;
                status.RETURNURL     = returnUrl;
                return Reply(status);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycAadhaarDigilocker");
                res.ERROR = "5"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        /// <summary>
        /// After the DigiLocker webview: fetches the shared Aadhaar and verifies it (ERROR 0) or reports why not
        /// (ERROR 11; the number stays Pending for the admin). ERROR 14 = consent not finished on DigiLocker yet.
        /// </summary>
        [HttpPost]
        [Route("KycAadhaarDigilockerStatus")]
        public async Task<IHttpActionResult> KycAadhaarDigilockerStatus([FromBody] AppTokenRequest req)
        {
            var res = new AppKycStatusResponse { ERROR = "11", STATUSCODE = "2" };
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                var r = await new KycIdService(_kycRepo).CompleteAadhaarDigiLockerAsync(user.Id);
                var status = BuildKycStatus(user, r.Message);
                if (!r.Ok) { status.ERROR = r.Waiting ? "14" : "11"; status.STATUSCODE = "2"; }
                return Reply(status);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycAadhaarDigilockerStatus");
                res.ERROR = "5"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        /// <summary>Submit PAN; verified instantly by the KYC API when configured, else by admin.</summary>
        [HttpPost]
        [Route("KycPan")]
        public async Task<IHttpActionResult> KycPan([FromBody] AppKycPanRequest req)
        {
            var res = new AppKycStatusResponse { ERROR = "11", STATUSCODE = "2" };
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                bool consent = string.Equals((req.Consent ?? "").Trim(), "Y", StringComparison.OrdinalIgnoreCase)
                            || string.Equals((req.Consent ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase);
                var r = await new KycIdService(_kycRepo).SubmitPanAsync(user.Id, req.PanNumber, req.NameAsPerPan, req.Dob, consent);

                var status = BuildKycStatus(user, r.Message);
                if (!r.Ok) { status.ERROR = "11"; status.STATUSCODE = "2"; }
                return Reply(status);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/KycPan");
                res.ERROR = "5"; res.MESSAGE = "Unexpected error";
                return Reply(res);
            }
        }

        #endregion

        #region Logout / Devices

        /// <summary>Signs out this device only (the Tokenid sent). Other devices stay signed in.</summary>
        [HttpPost]
        [Route("Logout")]
        public IHttpActionResult Logout([FromBody] AppTokenRequest req)
        {
            var res = new AppLogoutResponse();
            try
            {
                // No AuthUser check: a locked / inactive user can still sign a device out
                if (string.IsNullOrWhiteSpace(req?.Tokenid) || !_appRepo.Logout(req.Tokenid.Trim()))
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Invalid or already logged out token";
                    return Reply(res);
                }

                bool done = true;
                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.DEVICES    = done ? 1 : 0;
                res.MESSAGE    = "Logout successfully";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/Logout");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Signs out every device of this user; ExceptCurrent = 1 keeps the calling device.</summary>
        [HttpPost]
        [Route("LogoutAll")]
        [Route("LogoutAllDevice")]
        public IHttpActionResult LogoutAll([FromBody] AppLogoutAllRequest req)
        {
            var res = new AppLogoutResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                bool keepCurrent = IsYes(req.ExceptCurrent);
                int count = _appRepo.LogoutAll(user.Id, keepCurrent ? req.Tokenid.Trim() : null);

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.DEVICES    = count;
                res.MESSAGE    = keepCurrent
                    ? "Logged out from " + count + " other device(s)"
                    : "Logged out from all devices";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/LogoutAll");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Devices this user is signed in on (IsCurrent = the calling device).</summary>
        [HttpPost]
        [Route("DeviceList")]
        public IHttpActionResult DeviceList([FromBody] AppTokenRequest req)
        {
            var res = new AppReportResponse<AppDeviceRow>();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }

                var rows = _appRepo.GetActiveSessions(user.Id);
                foreach (var r in rows) r.IsCurrent = r.Token == req.Tokenid.Trim();

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.TOTAL      = rows.Count;
                res.REPORT     = rows;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/DeviceList");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Signs out one other device by SessionId (from DeviceList).</summary>
        [HttpPost]
        [Route("LogoutDevice")]
        public IHttpActionResult LogoutDevice([FromBody] AppLogoutDeviceRequest req)
        {
            var res = new AppLogoutResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (req.SessionId <= 0)
                {
                    res.ERROR = "11"; res.STATUSCODE = "2"; res.MESSAGE = "SessionId is required";
                    return Reply(res);
                }

                bool done = _appRepo.LogoutSession(user.Id, req.SessionId);
                res.ERROR      = done ? "0" : "2";
                res.STATUSCODE = done ? "1" : "2";
                res.DEVICES    = done ? 1 : 0;
                res.MESSAGE    = done ? "Device logged out" : "Device not found or already logged out";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/LogoutDevice");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Payment Request

        /// <summary>Company accounts to pay into and the payment modes, for the PaymentRequest form.</summary>
        [HttpPost]
        [Route("PaymentRequestMaster")]
        [Route("BankList")]
        public IHttpActionResult PaymentRequestMaster([FromBody] AppTokenRequest req)
        {
            var res = new AppPaymentMasterResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                res.BANKS = _payRepo.GetDepositAccounts().Select(a => new AppBankRow
                {
                    Id = a.Id, BankName = a.BankName, HolderName = a.HolderName, AccountNo = a.AccountNo,
                    IFSCCode = a.IFSCCode, UpiId = a.UpiAdress, BranchName = a.BranchName
                }).ToList();
                res.MODES = _payRepo.GetTransferTypes()
                    .Select(t => new AppModeRow { Id = t.Id, Name = t.Name }).ToList();

                res.ERROR = "0"; res.STATUSCODE = "1"; res.MESSAGE = "SUCCESS";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/PaymentRequestMaster");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>
        /// Raise a fund request after paying into a company account (same rules as the web
        /// Payment Request page). The wallet is credited when an admin approves it.
        /// </summary>
        [HttpPost]
        [Route("PaymentRequest")]
        public IHttpActionResult PaymentRequest([FromBody] AppPaymentRequest req)
        {
            var res = new AppPaymentResponse();
            Func<string, string, IHttpActionResult> fail = (code, msg) =>
            {
                res.ERROR = code; res.STATUSCODE = "2"; res.MESSAGE = msg;
                return Reply(res);
            };

            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null) return fail("9", "Authentication error!");
                if (KycBlocked(user)) return fail(KYC_ERROR, KYC_MESSAGE);
                if (IsAdminRole(user)) return fail("11", "Admins add money from the portal, not by payment request.");

                if (!decimal.TryParse(req.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount)
                    || amount < 1 || amount > 1000000)
                    return fail("11", "Amount must be between 1 and 10,00,000");

                if (!int.TryParse(req.BankAccountId, out int bankId) ||
                    _payRepo.GetDepositAccounts().All(a => a.Id != bankId))
                    return fail("11", "Choose one of the listed bank accounts");

                if (!int.TryParse(req.PaymentMode, out int modeId) ||
                    _payRepo.GetTransferTypes().All(t => t.Id != modeId))
                    return fail("11", "Choose a payment mode");

                string utr = (req.UTR ?? string.Empty).Trim();
                if (utr.Length < 4 || utr.Length > 50 ||
                    !System.Text.RegularExpressions.Regex.IsMatch(utr, @"^[A-Za-z0-9]+$"))
                    return fail("11", "Enter a valid UTR / reference number (4-50 letters and numbers only, no spaces or special characters)");

                DateTime payDate = DateTime.Today;
                if (!string.IsNullOrWhiteSpace(req.PaymentDate))
                {
                    DateTime? parsed = ParseDate(req.PaymentDate);
                    if (parsed == null) return fail("11", "Invalid payment date");
                    payDate = parsed.Value;
                }
                if (payDate > DateTime.Today) return fail("11", "Payment date can't be in the future");
                if (payDate < DateTime.Today.AddDays(-30)) return fail("11", "Payments older than 30 days need admin help");

                if (_payRepo.ReferenceExists(utr))
                    return fail("11", "This UTR / reference number was already used in a request");

                long id = _payRepo.Create(user.Id, new PaymentRequestModel
                {
                    Amount        = amount,
                    BankAccountId = bankId,
                    TrTypeId      = modeId,
                    Chequeno      = utr,
                    PaymentDate   = payDate,
                    PaymentRemark = string.IsNullOrWhiteSpace(req.Remark) ? null
                                  : (req.Remark.Trim().Length > 200 ? req.Remark.Trim().Substring(0, 200) : req.Remark.Trim())
                });

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.REQUESTID  = id.ToString(CultureInfo.InvariantCulture);
                res.MESSAGE    = "Request #" + id + " for Rs " + amount.ToString("0.00", CultureInfo.InvariantCulture) +
                                 " sent. Your wallet is credited once an admin approves it.";
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/PaymentRequest");
                return fail("5", "Unexpected error");
            }
            return Reply(res);
        }

        /// <summary>The user's own payment requests (default: last 30 days).</summary>
        [HttpPost]
        [Route("PaymentRequestList")]
        [Route("PaymentRequestReport")]
        public IHttpActionResult PaymentRequestList([FromBody] AppPaymentListRequest req)
        {
            var res = new AppPaymentListResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                DateTime to   = ParseDate(req.Enddate)   ?? DateTime.Today;
                DateTime from = ParseDate(req.Startdate) ?? to.AddDays(-30);
                if (to < from) { var t = from; from = to; to = t; }

                var all = _payRepo.GetMyRequests(user.Id, from, to);
                string status = string.IsNullOrWhiteSpace(req.status) || req.status.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)
                    ? null : req.status.Trim();

                var rows = all
                    .Where(r => status == null || r.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
                    .Select(r => new AppPaymentRow
                    {
                        RequestId   = r.Id,
                        Amount      = r.Amount,
                        Status      = r.Status,
                        UTR         = r.Chequeno,
                        PaymentMode = r.TransferType,
                        BankName    = r.BankName,
                        Remark      = r.PaymentRemark,
                        AdminRemark = r.Comment,
                        PaymentDate = r.PaymentDate,
                        RequestDate = r.AddedDate,
                        UpdatedDate = r.UpdatedDate
                    }).ToList();

                res.ERROR          = "0";
                res.STATUSCODE     = "1";
                res.MESSAGE        = rows.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.TOTAL          = rows.Count;
                res.REPORT         = rows;
                res.PENDINGCOUNT   = all.Count(r => r.Status == "Pending");
                res.PENDINGAMOUNT  = all.Where(r => r.Status == "Pending").Sum(r => r.Amount);
                res.APPROVEDCOUNT  = all.Count(r => r.Status == "Approved");
                res.APPROVEDAMOUNT = all.Where(r => r.Status == "Approved").Sum(r => r.Amount);
                res.REJECTEDCOUNT  = all.Count(r => r.Status == "Rejected");
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/PaymentRequestList");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region Outstanding Report

        /// <summary>The user's outstanding (credit) ledger — TxnLedgerCredit — with paging.</summary>
        [HttpPost]
        [Route("OutstandingReport")]
        [Route("OutStandingReport")]
        public IHttpActionResult OutstandingReport([FromBody] AppOutstandingRequest req)
        {
            var res = new AppOutstandingResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                DateTime to   = ParseDate(req.Enddate)   ?? DateTime.Today;
                DateTime from = ParseDate(req.Startdate) ?? to.AddDays(-30);
                if (to < from) { var t = from; from = to; to = t; }

                int pageIndex = req.PageIndex > 0 ? req.PageIndex : 1;
                int pageSize  = req.PageSize  > 0 ? Math.Min(req.PageSize, 200) : 50;

                var all = _txnRepo.GetOutStandingReport(user.Id, from, to, null, null, null);

                res.REPORT = all
                    .Skip((pageIndex - 1) * pageSize)
                    .Take(pageSize)
                    .Select(t => new AppOutstandingRow
                    {
                        Id         = t.Id,
                        RefTxnId   = t.RefTxnId,
                        OpeningBal = t.OpeningBal,
                        Credit     = t.Credit,
                        Debit      = t.Debit,
                        ClosingBal = t.ClosingBal,
                        AmtType    = t.AmtType,
                        TxnType    = t.TxnType,
                        Remark     = t.Remark,
                        Date       = t.TxnDate
                    }).ToList();

                var (_, outBal) = _appRepo.GetUserBalances(user.Id);

                res.ERROR              = "0";
                res.STATUSCODE         = "1";
                res.MESSAGE            = res.REPORT.Count > 0 ? "SUCCESS" : "No Record Availble";
                res.TOTAL              = all.Count;
                res.TOTALCREDIT        = all.Sum(t => t.Credit);
                res.TOTALDEBIT         = all.Sum(t => t.Debit);
                res.OutStandingBalance = outBal.ToString("0.00", CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/OutstandingReport");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        #endregion

        #region User Profile

        /// <summary>Profile of the signed-in user (works before KYC approval too).</summary>
        [HttpPost]
        [Route("UserProfile")]
        [Route("Profile")]
        public IHttpActionResult UserProfile([FromBody] AppTokenRequest req)
        {
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                    return Reply(new AppProfileResponse { ERROR = "9", STATUSCODE = "2", MESSAGE = "Authentication error!" });

                return Reply(BuildProfile(user, "SUCCESS"));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/UserProfile");
                return Reply(new AppProfileResponse { ERROR = "5", STATUSCODE = "2", MESSAGE = "Unexpected error" });
            }
        }

        /// <summary>Saves the profile (same validation as the web profile page) and returns it.</summary>
        [HttpPost]
        [Route("UpdateProfile")]
        [Route("UserProfileUpdate")]
        public IHttpActionResult UpdateProfile([FromBody] AppProfileUpdateRequest req)
        {
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                    return Reply(new AppProfileResponse { ERROR = "9", STATUSCODE = "2", MESSAGE = "Authentication error!" });

                int stateId = 0;
                if (!string.IsNullOrWhiteSpace(req.StateId) && !int.TryParse(req.StateId, out stateId))
                    return Reply(new AppProfileResponse { ERROR = "11", STATUSCODE = "2", MESSAGE = "Invalid StateId" });

                var model = new UserProfileViewModel
                {
                    Name       = req.Name?.Trim(),
                    EmailID    = Blank(req.Email),
                    Mobileno   = Blank(req.MobileNo),
                    Contactno  = Blank(req.WhatsApp),
                    ORGName    = Blank(req.ShopName),
                    GSTNo      = Blank(req.GSTNo),
                    GSTADDRESS = Blank(req.GSTAddress),
                    Address    = Blank(req.Address),
                    StateID    = stateId > 0 ? stateId : (int?)null,
                    City       = Blank(req.City),
                    Pincode    = Blank(req.Pincode)
                };

                var errors = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
                if (!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(model,
                        new System.ComponentModel.DataAnnotations.ValidationContext(model), errors, true))
                    return Reply(new AppProfileResponse
                    {
                        ERROR = "11", STATUSCODE = "2",
                        MESSAGE = string.Join(", ", errors.Select(e => e.ErrorMessage))
                    });

                _profileRepo.SaveProfile(user.Id, model);
                return Reply(BuildProfile(user, "Profile updated successfully"));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/UpdateProfile");
                return Reply(new AppProfileResponse { ERROR = "5", STATUSCODE = "2", MESSAGE = "Unexpected error" });
            }
        }

        private AppProfileResponse BuildProfile(User user, string message)
        {
            var p = _profileRepo.GetProfile(user.Id) ?? new UserProfileViewModel { Id = user.Id, Username = user.Username };
            var (bal, outBal) = _appRepo.GetUserBalances(user.Id);

            string kyc;
            try { kyc = IsAdminRole(user) ? "Approved" : _kycRepo.GetStatus(user.Id).OverallStatus; }
            catch { kyc = string.Empty; }

            return new AppProfileResponse
            {
                ERROR       = "0",
                STATUSCODE  = "1",
                MESSAGE     = message,
                USERID      = user.Id.ToString(CultureInfo.InvariantCulture),
                USERNAME    = p.Username ?? user.Username,
                USERTYPE    = p.RoleName ?? user.RoleName ?? string.Empty,
                PACKAGE     = p.PackageName ?? string.Empty,
                BALANCE     = bal.ToString("0.00", CultureInfo.InvariantCulture),
                OUTSTANDING = outBal.ToString("0.00", CultureInfo.InvariantCulture),
                NAME        = p.Name ?? string.Empty,
                EMAIL       = p.EmailID ?? string.Empty,
                MOBILENO    = p.Mobileno ?? string.Empty,
                WHATSAPP    = p.Contactno ?? string.Empty,
                SHOPNAME    = p.ORGName ?? string.Empty,
                GSTNO       = p.GSTNo ?? string.Empty,
                GSTADDRESS  = p.GSTADDRESS ?? string.Empty,
                ADDRESS     = p.Address ?? string.Empty,
                STATEID     = p.StateID?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                CITY        = p.City ?? string.Empty,
                PINCODE     = p.Pincode ?? string.Empty,
                KYCSTATUS   = kyc
            };
        }

        #endregion

        #region Operator Lookup / Browse Plan

        /// <summary>Operator + circle of a mobile number (external Plan API), mapped to our ids.</summary>
        [HttpPost]
        [Route("RechargeLookup")]
        [Route("OperatorLookup")]
        [Route("FetchOperator")]
        public IHttpActionResult RechargeLookup([FromBody] AppLookupRequest req)
        {
            var res = new AppLookupResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                string number = (req.MobileNo ?? string.Empty).Trim();
                if (!PlanApiService.IsValidNumber(number))
                {
                    res.ERROR = "11"; res.STATUSCODE = "2"; res.MESSAGE = "Enter a valid 10-digit number";
                    return Reply(res);
                }

                var r = PlanApiService.FetchOperator(number, _rcRepo.GetCircles());
                if (!r.Success)
                {
                    res.ERROR = "2"; res.STATUSCODE = "2"; res.MESSAGE = r.Message;
                    return Reply(res);
                }

                Operator op = MatchOperator(r.OperatorName);

                res.ERROR      = "0";
                res.STATUSCODE = "1";
                res.MESSAGE    = "SUCCESS";
                res.OPERATORID = op?.Id.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                res.OPERATOR   = op?.Name ?? r.OperatorName;
                res.CIRCLEID   = r.LocalCircle?.Id.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                res.CIRCLE     = r.LocalCircle?.Name ?? r.CircleName;
                res.CIRCLECODE = r.CircleCode ?? string.Empty;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/RechargeLookup");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Prepaid plans for an operator / circle (external BrowsePlan2 API).</summary>
        [HttpPost]
        [Route("BrowsePlan")]
        [Route("BrowsePlans")]
        public IHttpActionResult BrowsePlan([FromBody] AppBrowsePlanRequest req)
        {
            var res = new AppBrowsePlanResponse();
            try
            {
                User user = AuthUser(req?.Tokenid);
                if (user == null)
                {
                    res.ERROR = "9"; res.STATUSCODE = "2"; res.MESSAGE = "Authentication error!";
                    return Reply(res);
                }
                if (KycBlocked(user))
                {
                    res.ERROR = KYC_ERROR; res.STATUSCODE = "2"; res.MESSAGE = KYC_MESSAGE;
                    return Reply(res);
                }

                string opName = req.OperatorName;
                if (int.TryParse(req.Operator, out int opId))
                    opName = _rcRepo.GetActiveOperators().FirstOrDefault(o => o.Id == opId)?.Name ?? opName;
                if (string.IsNullOrWhiteSpace(opName))
                {
                    res.ERROR = "11"; res.STATUSCODE = "2"; res.MESSAGE = "Operator is required";
                    return Reply(res);
                }

                string circleName = req.CircleName;
                if (int.TryParse(req.CircleId, out int circleId))
                {
                    var c = _rcRepo.GetCircles().FirstOrDefault(x => x.Id == circleId);
                    circleName = c?.Name ?? c?.CircleName ?? circleName;
                }

                var r = PlanApiService.BrowsePlans(opName, null, circleName);
                res.ERROR      = r.Success ? "0" : "2";
                res.STATUSCODE = r.Success ? "1" : "2";
                res.MESSAGE    = r.Message;
                res.PLANS      = r.Categories;
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, ErrorLogger.App, "MobileApp/BrowsePlan");
                res.ERROR = "5"; res.STATUSCODE = "2"; res.MESSAGE = "Unexpected error";
            }
            return Reply(res);
        }

        /// <summary>Our active operator for a provider operator name (exact, then contains, then same plan code).</summary>
        private Operator MatchOperator(string providerName)
        {
            if (string.IsNullOrWhiteSpace(providerName)) return null;
            var ops = _rcRepo.GetActiveOperators().Where(o => !string.IsNullOrWhiteSpace(o.Name)).ToList();
            string p = providerName.Trim();

            return ops.FirstOrDefault(o => o.Name.Trim().Equals(p, StringComparison.OrdinalIgnoreCase))
                ?? ops.Where(o => o.Name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  p.IndexOf(o.Name.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                      .OrderBy(o => o.Name.Length).FirstOrDefault()
                ?? ops.Where(o =>
                      {
                          string code = PlanApiService.ResolveProviderOpCode(null, p);
                          return code.Length > 0 && PlanApiService.ResolveProviderOpCode(null, o.Name) == code;
                      })
                      .OrderBy(o => o.Name.Length).FirstOrDefault();
        }

        #endregion

        #region Helpers

        /// <summary>Web.config appSettings AppMaxDevices: devices one user may stay signed in on (0 = no limit).</summary>
        private static int MaxDevices =>
            int.TryParse(System.Configuration.ConfigurationManager.AppSettings["AppMaxDevices"], out int n) && n > 0 ? n : 0;

        private static bool IsYes(string value) =>
            !string.IsNullOrWhiteSpace(value) &&
            (value.Trim() == "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ||
             value.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase));

        private static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private string ClientIp() =>
            Request.Properties.TryGetValue("MS_HttpContext", out object ctx) && ctx is HttpContextWrapper http
                ? VIRENDRA.Infrastructure.ClientAddress.Get(http.Request)
                : VIRENDRA.Infrastructure.ClientAddress.Current();

        private static bool IsAdminRole(User user) =>
            user.RoleId == RoleConstants.SuperAdmin || user.RoleId == RoleConstants.Admin;

        /// <summary>Non-admin user whose 4 KYC documents are not all approved (fails closed).</summary>
        private bool KycBlocked(User user)
        {
            if (IsAdminRole(user)) return false;
            try { return !_kycRepo.IsApproved(user.Id); }
            catch { return true; }
        }

        /// <summary>Active, unlocked user owning this app token, or null.</summary>
        private User AuthUser(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            User user = _appRepo.GetUserByAppToken(token.Trim());
            if (user == null || user.IsDeleted || user.IsLocked || !user.IsActive) return null;
            return user;
        }

        private static string StatusFilter(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return null;
            string s = status.Trim();

            if (s == RechargeStatusCodes.SUCCESS.ToString(CultureInfo.InvariantCulture)) return "Success";
            if (s == RechargeStatusCodes.FAILED.ToString(CultureInfo.InvariantCulture))  return "Failed";
            if (s == RechargeStatusCodes.PENDING.ToString(CultureInfo.InvariantCulture)) return "Pending";

            if (s.Equals("success", StringComparison.OrdinalIgnoreCase)) return "Success";
            if (s.Equals("failed",  StringComparison.OrdinalIgnoreCase) ||
                s.Equals("failure", StringComparison.OrdinalIgnoreCase)) return "Failed";
            if (s.Equals("pending", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("process", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("processing", StringComparison.OrdinalIgnoreCase)) return "Pending";
            if (s.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            return s;
        }

        private static readonly string[] _dateFormats =
            { "yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy/MM/dd", "dd-MMM-yyyy", "yyyyMMdd" };

        private static DateTime? ParseDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (DateTime.TryParseExact(value.Trim(), _dateFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime d))
                return d.Date;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return d.Date;
            return null;
        }

        private static AppSignupResponse Signup(string error, string status, string message)
            => new AppSignupResponse { Error = error, Status = status, Message = message };

        private IHttpActionResult Reply<T>(T body) => Json(body, _json);

        #endregion
    }
}
