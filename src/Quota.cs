using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace Pulselet
{
    internal enum Provider { Claude, Codex, Antigravity }

    // Only the quota fields survive parsing. Never persist the raw CLI response.
    internal sealed class Meter
    {
        public readonly string Group, Window, Key;
        public readonly double Remaining;
        public readonly DateTimeOffset? Reset;

        public Meter(string group, string window, double remaining, DateTimeOffset? reset)
        {
            Group = group;
            Window = window;
            Key = group + "|" + window;
            Remaining = Math.Max(0, Math.Min(100, remaining));
            Reset = reset;
        }

        public bool Expired => Reset.HasValue && Reset.Value <= DateTimeOffset.UtcNow;
        public string Value(bool used)
        {
            if (Expired) return "—";
            double n = used ? 100 - Remaining : Remaining;
            if (n > 0 && n < 0.5) return "<1%";
            if (n < 100 && n >= 99.5) return ">99%";
            return Math.Round(n, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "%";
        }
        public string Countdown()
        {
            if (!Reset.HasValue) return "No reset scheduled";
            TimeSpan d = Reset.Value - DateTimeOffset.UtcNow;
            if (d.TotalSeconds <= 0) return "Awaiting refresh";
            if (d.TotalDays >= 1) return $"{d.Days}d {d.Hours}h";
            if (d.TotalHours >= 1) return $"{d.Hours}h {d.Minutes:D2}m";
            if (d.TotalMinutes >= 1) return $"{d.Minutes}m";
            return $"{Math.Max(1, d.Seconds)}s";
        }
        public string Caption => string.IsNullOrEmpty(Group) ? Window : Group + "  ·  " + Window;
    }

    internal static class Quota
    {
        // Require a known plan with quota data. Free plans can return perfectly valid percentages.
        static readonly HashSet<string> ClaudePlans = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "pro", "max", "ultra", "team", "enterprise", "education", "edu" };
        static readonly HashSet<string> CodexPlans = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "go","plus","pro","prolite","promax","team","business","enterprise","enterprise_cbp_automation",
            "enterprise_cbp_usage_based","self_serve_business_prolite","self_serve_business_usage_based",
            "ent26","hc","hc_consumption","law","finserv","education","edu","edu_plus","edu_pro","sci","sci_plus"
        };
        static readonly HashSet<string> GooglePlans = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "pro","ultra","google ai pro","google ai ultra","business","enterprise","teams","education","premium" };

        static bool Disabled(Map obj) => obj.Field("disabled") is bool disabled && disabled;

        internal static List<Meter> Subscribed(Provider provider, Map response, string fallbackPlan=null)
        {
            var none = new List<Meter>();
            if (response == null) return none;
            switch (provider)
            {
                case Provider.Claude:
                    if (!ClaudePlans.Contains(response.Str("subscription_type")) ||
                        response.Field("rate_limits_available") is false) return none;
                    return Claude(response);
                case Provider.Codex:
                    return CodexPlans.Contains(CodexPlan(response) ?? fallbackPlan) ? Codex(response) : none;
                case Provider.Antigravity:
                    var data=response.Part("command").Part("data");
                    var plan=data.Str("plan_tier") ?? response.Str("plan_tier");
                    var meters=Antigravity(response);
                    if (plan!=null) return GooglePlans.Contains(plan.Replace('_',' ').Trim()) ? meters : none;
                    // agy 1.6.1 omits the plan name. Its subscription quotas pair a 5h
                    // limit with a weekly limit for the same group. Free access is weekly only.
                    return meters.Any(m=>m.Window=="5h" && meters.Any(w=>w.Group==m.Group && w.Window=="Weekly"))
                        ? meters : none;
                default: return none;
            }
        }

        internal static string CodexPlan(Map response) =>
            response.Part("rateLimitsByLimitId").Part("codex").Str("planType") ?? response.Part("rateLimits").Str("planType");

        internal static Map Json(string body) =>
            new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.DeserializeObject(body) as Map;
        internal static object Field(this Map obj, string key) =>
            obj != null && obj.TryGetValue(key, out var value) ? value : null;
        internal static Map Part(this Map obj, string key) => obj.Field(key) as Map;
        internal static string Str(this Map obj, string key) => obj.Field(key) as string;
        static IEnumerable<Map> Rows(this Map obj, string key) =>
            (obj.Field(key) as object[] ?? new object[0]).OfType<Map>();
        static double? Number(this Map obj, string key)
        {
            object n = obj.Field(key);
            if (n == null || n is bool) return null;
            if (double.TryParse(Convert.ToString(n, CultureInfo.InvariantCulture), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
            return null;
        }
        static DateTimeOffset? Reset(Map obj, string field)
        {
            if (DateTimeOffset.TryParse(obj.Str(field), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var time)) return time;
            var seconds = obj.Number(field);
            return seconds > 0 && seconds < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : (DateTimeOffset?)null;
        }

        internal static List<Meter> Claude(Map response)
        {
            var limits = response.Part("rate_limits");
            var result = new List<Meter>();
            void Add(string key, string window, string group = "")
            {
                var w = limits.Part(key);
                double? used = w.Number("utilization");
                if (!used.HasValue) return;
                var exact = used >= 100 ? 100 : w.Number("utilization_precise") ?? used.Value;
                result.Add(new Meter(group, window, 100 - exact, Reset(w, "resets_at")));
            }
            Add("five_hour", "5h");
            Add("seven_day", "Weekly");
            Add("seven_day_opus", "Weekly", "Opus");
            Add("seven_day_sonnet", "Weekly", "Sonnet");
            Add("seven_day_cowork", "Weekly", "Cowork");
            Add("seven_day_oauth_apps", "Weekly", "Apps");
            // Newer versions can send the usage screen as a list of scoped rows.
            foreach (var row in limits.Rows("limits"))
            {
                var used = row.Number("percent");
                var kind = row.Str("kind");
                if (!used.HasValue || (kind != "session" && kind != "weekly_all" && kind != "weekly_scoped")) continue;
                string window = kind == "session" ? "5h" : "Weekly";
                string group = kind == "weekly_scoped" ? row.Part("scope").Str("label") : "";
                if (group == null || result.Any(m => m.Window == window && m.Group == group)) continue;
                result.Add(new Meter(group, window, 100-used.Value, Reset(row, "resets_at")));
            }
            return result;
        }

        internal static List<Meter> Codex(Map response)
        {
            var result = new List<Meter>();
            var main = response.Part("rateLimitsByLimitId").Part("codex") ?? response.Part("rateLimits");
            foreach (var field in new[] {"primary","secondary"})
            {
                var w = main.Part(field);
                var used = w.Number("usedPercent");
                if (!used.HasValue) continue;
                int mins = (int)(w.Number("windowDurationMins") ?? 0);
                string window = mins == 10080 ? "Weekly" : mins == 1440 ? "Daily" :
                    mins <= 0 ? (field == "primary" ? "Primary" : "Secondary") :
                    mins % 60 == 0 ? (mins/60) + "h" : mins + "m";
                result.Add(new Meter("", window, 100 - used.Value, Reset(w,"resetsAt")));
            }
            return result;
        }

        internal static List<Meter> Antigravity(Map response)
        {
            var result = new List<Meter>();
            foreach (var group in response.Part("command").Part("data").Rows("groups"))
            {
                if (Disabled(group)) continue;
                var name = group.Str("name") ?? "Models";
                if (name.EndsWith(" models", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 7);
                name = name.Replace(" and ", " + ");
                foreach (var w in group.Rows("buckets").OrderBy(b => b.Str("window") == "5h" ? 0 : 1))
                {
                    if (Disabled(w)) continue;
                    double? left = w.Number("remaining_fraction");
                    if (!left.HasValue) continue;
                    string window = w.Str("window") ?? w.Str("name") ?? "Quota";
                    result.Add(new Meter(name, window == "weekly" ? "Weekly" : window,
                        left.Value * 100, Reset(w, "reset_time")));
                }
            }
            return result;
        }
    }
}
