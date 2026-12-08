using System;
using System.Runtime.Caching;

namespace VIRENDRA.Infrastructure
{
    /// <summary>One limit: after MaxHits hits inside Window, the key is blocked for Block.</summary>
    public sealed class RateRule
    {
        public RateRule(string name, int maxHits, int windowMinutes, int blockMinutes)
        {
            Name    = name;
            MaxHits = maxHits;
            Window  = TimeSpan.FromMinutes(windowMinutes);
            Block   = TimeSpan.FromMinutes(blockMinutes);
        }

        public string   Name    { get; }
        public int      MaxHits { get; }
        public TimeSpan Window  { get; }
        public TimeSpan Block   { get; }
    }

    /// <summary>
    /// In-memory brute-force protection for sign-in, OTP and API keys (per IP and per username).
    /// A block is temporary, so nobody can lock another person out for good by guessing their username.
    /// Counters live in this app's memory: an app-pool recycle clears them.
    /// </summary>
    public static class LoginRateLimiter
    {
        // Wrong passwords (web + app share these): 10 per IP or 5 per username in 15 min → 15 min block
        public static readonly RateRule LoginIp   = new RateRule("login-ip",   10, 15, 15);
        public static readonly RateRule LoginUser = new RateRule("login-user",  5, 15, 15);

        // Forgot-password OTP sends: 3 per username in 15 min → 30 min; 10 per IP in 60 min → 60 min
        public static readonly RateRule OtpUser   = new RateRule("otp-user",    3, 15, 30);
        public static readonly RateRule OtpIp     = new RateRule("otp-ip",     10, 60, 60);

        // Reseller API: 20 bad username/token/key tries per IP in 15 min → 15 min block
        public static readonly RateRule ApiIp     = new RateRule("api-ip",     20, 15, 15);

        private static readonly MemoryCache Cache = new MemoryCache("VIRENDRA.LoginRateLimiter");

        private sealed class Counter
        {
            public int      Hits;
            public DateTime WindowStart;
            public DateTime BlockedUntil;
        }

        /// <summary>Time left on a block for this key, or null when it may go ahead.</summary>
        public static TimeSpan? BlockedFor(RateRule rule, string key)
        {
            Counter c = Find(rule, key, create: false);
            if (c == null) return null;
            lock (c)
            {
                TimeSpan left = c.BlockedUntil - DateTime.UtcNow;
                return left > TimeSpan.Zero ? left : (TimeSpan?)null;
            }
        }

        /// <summary>Counts one hit; returns the block length when this hit used up the limit.</summary>
        public static TimeSpan? Hit(RateRule rule, string key)
        {
            Counter c = Find(rule, key, create: true);
            if (c == null) return null;
            lock (c)
            {
                DateTime now = DateTime.UtcNow;
                if (c.BlockedUntil > now) return c.BlockedUntil - now;
                if (now - c.WindowStart > rule.Window) { c.Hits = 0; c.WindowStart = now; }

                if (++c.Hits < rule.MaxHits) return null;

                c.Hits         = 0;
                c.WindowStart  = now;
                c.BlockedUntil = now + rule.Block;
                return rule.Block;
            }
        }

        public static void Reset(RateRule rule, string key)
        {
            string k = CacheKey(rule, key);
            if (k != null) Cache.Remove(k);
        }

        // ── Sign-in helpers (web + app) ─────────────────────────────────────

        public static TimeSpan? LoginBlocked(string ip, string username) =>
            Longer(BlockedFor(LoginIp, ip), BlockedFor(LoginUser, username));

        public static TimeSpan? LoginFailed(string ip, string username) =>
            Longer(Hit(LoginIp, ip), Hit(LoginUser, username));

        /// <summary>The username's counter is cleared; the IP's is not, so one good account can't reset it.</summary>
        public static void LoginSucceeded(string username) => Reset(LoginUser, username);

        public static string Message(TimeSpan wait)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
            return $"Too many attempts. Please try again after {minutes} minute{(minutes == 1 ? "" : "s")}.";
        }

        // ── Internals ───────────────────────────────────────────────────────

        private static TimeSpan? Longer(TimeSpan? a, TimeSpan? b) =>
            a == null ? b : b == null ? a : (a > b ? a : b);

        private static string CacheKey(RateRule rule, string key) =>
            string.IsNullOrWhiteSpace(key) ? null : rule.Name + ":" + key.Trim().ToLowerInvariant();

        private static Counter Find(RateRule rule, string key, bool create)
        {
            string k = CacheKey(rule, key);
            if (k == null) return null;
            if (!create) return Cache.Get(k) as Counter;

            var fresh  = new Counter { WindowStart = DateTime.UtcNow };
            var policy = new CacheItemPolicy
            {
                // Long enough to outlive both the counting window and the block
                SlidingExpiration = (rule.Window > rule.Block ? rule.Window : rule.Block) + TimeSpan.FromMinutes(1)
            };
            return (Counter)(Cache.AddOrGetExisting(k, fresh, policy) ?? fresh);
        }
    }
}
