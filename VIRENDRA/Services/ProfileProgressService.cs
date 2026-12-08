using System;
using System.Runtime.Caching;
using System.Web;
using VIRENDRA.Data;
using VIRENDRA.Infrastructure;
using VIRENDRA.Models;

namespace VIRENDRA.Services
{
    /// <summary>
    /// How much of a user's profile and KYC is complete (dashboard card, top-menu badge).
    /// Cached per user for 2 minutes; profile / KYC saves clear it at once (Invalidate).
    /// </summary>
    public static class ProfileProgressService
    {
        private static readonly MemoryCache Cache = new MemoryCache("VIRENDRA.ProfileProgress");

        public static ProfileProgress Get(int userId)
        {
            if (userId <= 0) return new ProfileProgress();
            string key = userId.ToString();
            if (Cache.Get(key) is ProfileProgress cached) return cached;

            ProfileProgress p;
            try
            {
                p = Build(new ProfileRepository().GetProfile(userId), new KycRepository().GetStatus(userId));
            }
            catch (Exception ex)
            {
                ErrorLogger.Log(ex, "ProfileProgress/Get");
                return new ProfileProgress();   // no card rather than a broken page
            }

            Cache.Set(key, p, DateTimeOffset.Now.AddMinutes(2));
            return p;
        }

        public static void Invalidate(int userId) => Cache.Remove(userId.ToString());

        private static ProfileProgress Build(UserProfileViewModel up, KycStatusViewModel kyc)
        {
            string profileUrl = VirtualPathUtility.ToAbsolute("~/Setting/UserProfile");
            string kycUrl     = VirtualPathUtility.ToAbsolute("~/Kyc");
            var p = new ProfileProgress();

            // ── Profile ─────────────────────────────────────────────────────
            void Field(string key, string title, string icon, bool filled) =>
                p.Steps.Add(new ProgressStep
                {
                    Key = key, Group = "Profile", Title = title, Icon = icon, Url = profileUrl,
                    State = filled ? ProgressState.Done : ProgressState.Missing
                });

            Field("Name",    "Full name",               "fa-user",        Has(up?.Name));
            Field("Mobile",  "Mobile number",           "fa-mobile-screen", Has(up?.Mobileno));
            Field("Email",   "Email",                   "fa-envelope",    Has(up?.EmailID));
            Field("Shop",    "Shop / firm name",        "fa-store",       Has(up?.ORGName));
            Field("Address", "Address, city, state & pincode", "fa-location-dot",
                  Has(up?.Address) && Has(up?.City) && up?.StateID > 0 && Has(up?.Pincode));

            // ── KYC documents ───────────────────────────────────────────────
            foreach (string category in KycConstants.Categories)
            {
                UserKyc doc = kyc?.Get(category);
                p.Steps.Add(new ProgressStep
                {
                    Key   = category, Group = "KYC", Url = kycUrl,
                    Title = KycConstants.CategoryTitle(category),
                    Icon  = category == KycConstants.Selfie ? "fa-camera" : "fa-id-card",
                    State = DocState(doc?.StatusId),
                    Note  = doc?.StatusId == KycConstants.Rejected ? doc.Remark : null
                });
            }

            // ── Aadhaar / PAN numbers ───────────────────────────────────────
            UserKycDetail d = kyc?.Detail;
            p.Steps.Add(new ProgressStep
            {
                Key = "AadhaarNo", Group = "KYC", Title = "Aadhaar number verified", Icon = "fa-fingerprint", Url = kycUrl,
                State = NumberState(d?.AadhaarNumber, d?.AadhaarStatusId),
                Note  = d?.AadhaarStatusId == KycConstants.Rejected ? d.AadhaarRemark : null
            });
            p.Steps.Add(new ProgressStep
            {
                Key = "PanNo", Group = "KYC", Title = "PAN number verified", Icon = "fa-address-card", Url = kycUrl,
                State = NumberState(d?.PanNumber, d?.PanStatusId),
                Note  = d?.PanStatusId == KycConstants.Rejected ? d.PanRemark : null
            });

            return p;
        }

        private static ProgressState DocState(int? statusId) =>
            statusId == KycConstants.Approved ? ProgressState.Done
          : statusId == KycConstants.Rejected ? ProgressState.Rejected
          : statusId == KycConstants.Pending  ? ProgressState.Review
          : ProgressState.Missing;

        private static ProgressState NumberState(string number, int? statusId) =>
            string.IsNullOrWhiteSpace(number) ? ProgressState.Missing : DocState(statusId ?? KycConstants.Pending);

        private static bool Has(string s) => !string.IsNullOrWhiteSpace(s);
    }
}
