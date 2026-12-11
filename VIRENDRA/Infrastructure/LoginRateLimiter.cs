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
        // Wrong passwords (web + app share these): 3 per username in 15 min → 30 min block (client: 3-attempt
        // security); 10 per IP in 15 min → 15 min. A block is temporary on purpose: a permanent lock would let
        // anyone lock out any account by guessing its username. Admin edit / password reset clears it.
        public static readonly RateRule LoginIp   = new RateRule("login-ip",   10, 15, 15);
        public static readonly RateRule LoginUser = new RateRule("login-user",  3, 15, 30);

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

        /// <summary>Wrong-password tries left for this username before it is blocked (after a failed try).</summary>
        public static int AttemptsLeft(string username)
        {
            Counter c = Find(LoginUser, username, create: false);
            if (c == null) return LoginUser.MaxHits;
            lock (c)
            {
                if (DateTime.UtcNow - c.WindowStart > LoginUser.Window) return LoginUser.MaxHits;
                return Math.Max(0, LoginUser.MaxHits - c.Hits);
            }
        }

        /// <summary>Message after a wrong password: blocked, or how many tries are left.</summary>
        public static string FailedMessage(TimeSpan? blocked, string username)
        {
            if (blocked != null)
                return "Too many wrong passwords (" + LoginUser.MaxHits + " tries allowed). Your login is blocked for "
                       + Math.Max(1, (int)Math.Ceiling(blocked.Value.TotalMinutes)) + " minutes. Use Forgot password or contact the administrator.";
            int left = AttemptsLeft(username);
            return "Invalid username or password. " + left + " attempt" + (left == 1 ? "" : "s") + " left before your login is blocked.";
        }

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
