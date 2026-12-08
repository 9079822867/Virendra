using System;
using System.Collections.Generic;
using System.Globalization;
using VIRENDRA.Data;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    public class StatusCheckResult
    {
        public long   RecId    { get; set; }
        public bool   Ok       { get; set; }   // vendor was asked and answered
        public bool   Changed  { get; set; }   // recharge moved to Success / Failed
        public string Status   { get; set; }   // Success | Failed | Pending
        public string Message  { get; set; }
    }

    /// <summary>
    /// Admin "Status Check" on Processing recharges: calls the StatusCheck URL of the vendor the
    /// recharge went to, reads the answer with that URL's Response Setting (same rules as a recharge
    /// response) and applies only Pending → Success / Failed through usp_UpdateRechargeStatus, which
    /// refunds on Failed exactly as a vendor callback does. API users get their webhook too.
    /// </summary>
    public class StatusCheckService
    {
        private readonly IRechargeRepository _repo;
        private readonly RechargeService     _rechargeSvc;

        public StatusCheckService(IRechargeRepository repo, RechargeService rechargeSvc)
        {
            _repo        = repo;
            _rechargeSvc = rechargeSvc;
        }

        public StatusCheckResult Check(long recId, string checkedBy)
        {
            var t = _repo.GetStatusCheckTarget(recId);
            if (t == null) return Fail(recId, "Recharge not found.");
            if (t.StatusId != RechargeStatusCodes.PENDING)
                return new StatusCheckResult { RecId = recId, Ok = true, Status = Name(t.StatusId), Message = "Already " + Name(t.StatusId) + "." };
            if (t.ApiId <= 0)            return Fail(recId, "Recharge was not sent to any vendor.");
            if (string.IsNullOrWhiteSpace(t.Url))
                return Fail(recId, "No StatusCheck URL set for vendor " + (t.ApiName ?? "#" + t.ApiId) + ".");
            if (!t.UrlActive)            return Fail(recId, "StatusCheck URL of " + t.ApiName + " is turned off.");

            string vendorOpCode = null;
            try { vendorOpCode = _repo.GetOperatorApiCode(t.OpId ?? 0, t.ApiId, out _, out _); } catch { }

            var values = new Dictionary<string, string>
            {
                [ApiTokens.UserId]      = t.ApiUserId,
                [ApiTokens.Password]    = t.ApiPassword,
                [ApiTokens.ApiKey]      = t.ApiKey,
                [ApiTokens.TxnId]       = t.OurRefTxnId,
                [ApiTokens.RefId]       = t.OurRefTxnId,
                [ApiTokens.VendorTxnId] = t.ApiTxnId,
                [ApiTokens.Mobile]      = t.CustomerNo,
                [ApiTokens.Account]     = t.CustomerNo,
                [ApiTokens.Amount]      = t.Amount.ToString("0.##", CultureInfo.InvariantCulture),
                [ApiTokens.Operator]    = string.IsNullOrEmpty(vendorOpCode) ? t.OperatorCode : vendorOpCode,
                [ApiTokens.Circle]      = t.CircleCode,
                [ApiTokens.Timestamp]   = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
                [ApiTokens.Random]      = new Random().Next(100000, 999999).ToString(CultureInfo.InvariantCulture)
            };
            string url      = ApiTokens.Fill(t.Url, values);
            string postData = ApiTokens.Fill(t.PostData, values);
            string request  = url + (string.IsNullOrEmpty(postData) ? "" : " | " + postData);

            string response;
            try
            {
                response = RechargeService.CallVendor(url, t.Method, postData);
            }
            catch (Exception ex)
            {
                Log(t, request, "ERROR: " + ex.GetBaseException().Message, "StatusCheck-Error");
                return Fail(recId, "Vendor call failed: " + ex.GetBaseException().Message);
            }

            // Only trust explicit rules: a keyword guess that says "failed" would refund a recharge
            // the vendor may still complete.
            bool hasRules = false;
            try
            {
                hasRules = _repo.GetTagValues(t.ApiId, t.UrlId).Count > 0
                        || _repo.GetFilterTags(t.ApiId).Count > 0;
            }
            catch { }
            if (!hasRules)
            {
                Log(t, request, response, "StatusCheck-NoRules");
                return Fail(recId, "No Response Setting for " + t.ApiName + "'s StatusCheck URL, so the answer can't be read safely. " +
                                   "Set SUCCESS / FAILED tags in Vendor → Edit → URL settings → Response Setting. Vendor said: " + Cut(response, 120));
            }

            var p = _rechargeSvc.ParseVendorStatus(t.ApiId, t.UrlId, t.ResType, response);

            if (p.StatusId != RechargeStatusCodes.SUCCESS && p.StatusId != RechargeStatusCodes.FAILED)
            {
                Log(t, request, response, "StatusCheck-Pending");
                return new StatusCheckResult { RecId = recId, Ok = true, Status = "Pending", Message = "Still pending at vendor. " + p.Message };
            }

            // Re-read: a callback may have finished it while we waited for the vendor
            var now = _repo.GetRechargeStatusId(recId);
            if (now != RechargeStatusCodes.PENDING)
            {
                Log(t, request, response, "StatusCheck-Ignored");
                return new StatusCheckResult { RecId = recId, Ok = true, Status = Name(now ?? 0), Message = "Already " + Name(now ?? 0) + " (updated meanwhile)." };
            }

            string msg = Cut("StatusCheck by " + checkedBy + ": " + p.Message, 200);
            _repo.UpdateRechargeStatus(recId, 0, p.StatusId,
                p.ApiTxnId, p.OperatorTxnId, msg, "StatusCheck",
                out bool isDownline, out bool isRefund, out string spLog,
                t.OpId ?? 0);

            Log(t, request, response, "StatusCheck");

            try { Controllers.CallbackController.QueueUserCallback(t, p.StatusId, p.OperatorTxnId ?? t.OptTxnId, msg); }
            catch { /* webhook is best-effort */ }

            return new StatusCheckResult
            {
                RecId   = recId,
                Ok      = true,
                Changed = true,
                Status  = Name(p.StatusId),
                Message = p.StatusId == RechargeStatusCodes.FAILED
                    ? "Failed at vendor." + (isRefund ? " Amount refunded." : " Refund not reported by SP.")
                    : "Success at vendor." + (string.IsNullOrEmpty(p.OperatorTxnId) ? "" : " Operator ref " + p.OperatorTxnId + ".")
            };
        }

        private void Log(StatusCheckTarget t, string request, string response, string remark)
        {
            try
            {
                _repo.InsertReqRes(t.UserId, t.UrlId, t.RecId, t.OurRefTxnId, remark,
                    Cut(request, 4000), Cut(response, 4000), t.CustomerNo, t.UserTxnId);
            }
            catch { /* logging must not break the check */ }
        }

        private static string Name(int statusId)
            => statusId == RechargeStatusCodes.SUCCESS ? "Success"
             : statusId == RechargeStatusCodes.FAILED  ? "Failed"
             : statusId == RechargeStatusCodes.PENDING ? "Pending"
             : "Hold";

        private static string Cut(string s, int max) => s != null && s.Length > max ? s.Substring(0, max) : s;

        private static StatusCheckResult Fail(long recId, string msg)
            => new StatusCheckResult { RecId = recId, Ok = false, Status = "Pending", Message = msg };
    }
}
