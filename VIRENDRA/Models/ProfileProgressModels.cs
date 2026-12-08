using System.Collections.Generic;
using System.Linq;

namespace VIRENDRA.Models
{
    public enum ProgressState
    {
        Missing  = 0,   // not filled / not uploaded
        Rejected = 1,   // admin rejected: upload / enter again
        Review   = 2,   // submitted, waiting for admin approval
        Done     = 3    // filled / approved / verified
    }

    /// <summary>One thing the user must complete (a profile field group or a KYC item).</summary>
    public class ProgressStep
    {
        public string        Key     { get; set; }
        public string        Group   { get; set; }   // "Profile" or "KYC"
        public string        Title   { get; set; }
        public string        Icon    { get; set; }   // Font Awesome name
        public ProgressState State   { get; set; }
        public string        Note    { get; set; }   // e.g. rejection remark
        public string        Url     { get; set; }   // where to fix it

        public string StateText =>
            State == ProgressState.Done     ? (Group == "KYC" ? "Approved" : "Done")
          : State == ProgressState.Review   ? "Waiting for approval"
          : State == ProgressState.Rejected ? "Rejected — submit again"
          : "Pending";

        public string StateClass =>
            State == ProgressState.Done     ? "success"
          : State == ProgressState.Review   ? "info"
          : State == ProgressState.Rejected ? "danger"
          : "warning";
    }

    /// <summary>Profile + KYC completion for one user (dashboard card and top-menu badge).</summary>
    public class ProfileProgress
    {
        public List<ProgressStep> Steps { get; set; } = new List<ProgressStep>();

        public int Total    => Steps.Count;
        public int Done     => Steps.Count(s => s.State == ProgressState.Done);
        public int Review   => Steps.Count(s => s.State == ProgressState.Review);
        public int Rejected => Steps.Count(s => s.State == ProgressState.Rejected);
        public int Pending  => Total - Done - Review;      // still the user's job (missing + rejected)

        /// <summary>Done counts fully, waiting-for-approval half: the bar moves as soon as they submit.</summary>
        public int Percent => Total == 0 ? 100 : (int)System.Math.Floor((Done + Review * 0.5) * 100.0 / Total);

        public bool IsComplete => Total > 0 && Done == Total;

        public IEnumerable<ProgressStep> InGroup(string group) => Steps.Where(s => s.Group == group);

        public int GroupPercent(string group)
        {
            var g = InGroup(group).ToList();
            return g.Count == 0 ? 100
                : (int)System.Math.Floor((g.Count(s => s.State == ProgressState.Done)
                                         + g.Count(s => s.State == ProgressState.Review) * 0.5) * 100.0 / g.Count);
        }

        /// <summary>The first step the user can act on (rejected first, then missing).</summary>
        public ProgressStep NextStep =>
            Steps.FirstOrDefault(s => s.State == ProgressState.Rejected)
            ?? Steps.FirstOrDefault(s => s.State == ProgressState.Missing);
    }
}
