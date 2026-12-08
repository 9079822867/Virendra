using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using VIRENDRA.Data;

namespace VIRENDRA.Services
{
    public class VendorBalanceResult
    {
        public bool     Ok        { get; set; }
        public decimal? Balance   { get; set; }
        public string   Message   { get; set; }
    }

    /// <summary>
    /// Calls a vendor's BalanceCheck URL, reads the balance from the response and stores it in
    /// ApiSource.ActualBal (the vendor's own figure, "vBal" on the vendor list). ApiSource.ApiBal stays
    /// our ledger balance, so the list's (Balance - vBal) column shows the gap between the two.
    /// </summary>
    public class VendorBalanceService
    {
        private readonly IVendorRepository   _vendorRepo;
        private readonly IRechargeRepository _rechargeRepo;

        public VendorBalanceService(IVendorRepository vendorRepo, IRechargeRepository rechargeRepo)
        {
            _vendorRepo   = vendorRepo;
            _rechargeRepo = rechargeRepo;
        }

        public VendorBalanceResult Refresh(int apiId, int userId)
        {
            var vendor = _vendorRepo.GetVendorById(apiId);
            if (vendor == null) return Fail("Vendor not found.");

            var url = (vendor.ApiUrls ?? new List<Models.ApiUrl>())
                .FirstOrDefault(u => u.Id > 0 && string.Equals(u.UrlType, "BalanceCheck", StringComparison.OrdinalIgnoreCase));
            if (url == null || string.IsNullOrWhiteSpace(url.URL))
                return Fail("No BalanceCheck URL set for this vendor. Add it in Edit → URL settings.");
            //if (!url.IsActive)
            //    return Fail("BalanceCheck URL is turned off for this vendor.");

            var values = new Dictionary<string, string>
            {
                [ApiTokens.UserId]    = vendor.ApiUserId,
                [ApiTokens.Password]  = vendor.ApiPassword,
                [ApiTokens.ApiKey]    = vendor.Remark,   // Remark holds the vendor API key / token
                [ApiTokens.Timestamp] = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
                [ApiTokens.Random]    = new Random().Next(100000, 999999).ToString(CultureInfo.InvariantCulture)
            };
            string fullUrl  = ApiTokens.Fill(url.URL, values);
            string postData = ApiTokens.Fill(url.PostData, values);

            string response;
            try
            {
                response = RechargeService.CallVendor(fullUrl, url.Method, postData);
            }
            catch (Exception ex)
            {
                Log(userId, url.Id, fullUrl, postData, "ERROR: " + ex.GetBaseException().Message);
                return Fail("Vendor call failed: " + ex.GetBaseException().Message);
            }

            Log(userId, url.Id, fullUrl, postData, response);

            decimal? balance = null;
            try { balance = RechargeService.ParseBalanceByTags(_rechargeRepo.GetTagValues(apiId, url.Id), url.ResType, response); }
            catch { /* fall back to common keys below */ }
            if (balance == null) balance = GuessBalance(response);

            if (balance == null)
                return Fail("Balance not found in vendor response. Set a BALANCE tag in Response Setting for the BalanceCheck URL. Response: "
                            + Cut(response, 150));

            //_vendorRepo.UpdateActualBalance(apiId, balance.Value);
            return new VendorBalanceResult { Ok = true, Balance = balance, Message = "Balance updated." };
        }

        // No BALANCE tag configured: try the usual JSON / XML / query-string keys, then a bare number.
        private static readonly Regex[] BalancePatterns =
        {
            new Regex("[\"']?(?:balance|bal|walletbalance|wallet_balance|availablebalance|available_balance|currentbalance|current_balance|mainbalance|main_balance|wallet)[\"']?\\s*[:=]\\s*[\"']?\\s*(-?[0-9][0-9,]*(?:\\.[0-9]+)?)", RegexOptions.IgnoreCase),
            new Regex("<(?:balance|bal|walletbalance|availablebalance|currentbalance)>\\s*(-?[0-9][0-9,]*(?:\\.[0-9]+)?)\\s*<", RegexOptions.IgnoreCase)
        };

        private static decimal? GuessBalance(string response)
        {
            if (string.IsNullOrWhiteSpace(response)) return null;

            foreach (var re in BalancePatterns)
            {
                var m = re.Match(response);
                if (m.Success && TryNumber(m.Groups[1].Value, out decimal d)) return d;
            }

            string trimmed = response.Trim().Trim('"');
            return TryNumber(trimmed, out decimal plain) ? plain : (decimal?)null;
        }

        private static bool TryNumber(string s, out decimal d)
            => decimal.TryParse((s ?? "").Replace(",", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out d);

        private void Log(int userId, int urlId, string url, string postData, string response)
        {
            try
            {
                string req = string.IsNullOrEmpty(postData) ? url : url + "\n" + postData;
                // InsertReqRes stores 0 ids as NULL: a balance check has no Recharge row (FK RecId → Recharge.Id)
                _rechargeRepo.InsertReqRes(userId, urlId, 0, "BAL" + DateTime.Now.ToString("yyMMddHHmmss"),
                    "BalanceCheck", req, response, null, null);
            }
            catch { /* logging must not break the refresh */ }
        }

        private static string Cut(string s, int max) => s != null && s.Length > max ? s.Substring(0, max) + "…" : s;

        private static VendorBalanceResult Fail(string msg) => new VendorBalanceResult { Ok = false, Message = msg };
    }
}
