import Foundation
import CoreFoundation

typealias JSON = [String: Any]

enum Provider: String, CaseIterable, Identifiable {
    case claude = "Claude", codex = "Codex", antigravity = "Antigravity"
    var id: Self { self }
    var executable: String { self == .antigravity ? "agy" : rawValue.lowercased() }
    var selection: String { "limit."+rawValue }
}

struct Meter: Identifiable {
    let group: String
    let window: String
    let remaining: Double
    let reset: Date?
    var id: String { group + "|" + window }
    var caption: String { group.isEmpty ? window : group + "  ·  " + window }
    init(_ group: String, _ window: String, _ remaining: Double, _ reset: Date?) {
        self.group = group
        self.window = window
        self.remaining = min(100, max(0, remaining))
        self.reset = reset
    }
    func expired(_ now: Date) -> Bool { reset.map { $0 <= now } ?? false }
    func percent(_ used: Bool) -> Double { used ? 100 - remaining : remaining }
    func value(_ used: Bool, _ now: Date) -> String {
        if expired(now) { return "—" }
        let n = percent(used)
        if n > 0 && n < 0.5 { return "<1%" }
        if n >= 99.5 && n < 100 { return ">99%" }
        return "\(Int(n.rounded()))%"
    }
    func countdown(_ now: Date) -> String {
        guard let reset else { return "No reset scheduled" }
        let s = Int(reset.timeIntervalSince(now))
        if s <= 0 { return "Awaiting refresh" }
        if s >= 86400 { return "\(s/86400)d \(s/3600%24)h" }
        if s >= 3600 { return String(format: "%dh %02dm", s/3600, s/60%60) }
        return s >= 60 ? "\(s/60)m" : "\(s)s"
    }
}

extension Dictionary where Key == String, Value == Any {
    func part(_ key: String) -> JSON { self[key] as? JSON ?? [:] }
    func rows(_ key: String) -> [JSON] { self[key] as? [JSON] ?? [] }
    func string(_ key: String) -> String? { self[key] as? String }
    func number(_ key: String) -> Double? {
        if let n = self[key] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(), n.doubleValue.isFinite {
            return n.doubleValue
        }
        if let s = string(key), let n = Double(s), n.isFinite { return n }
        return nil
    }
    func date(_ key: String) -> Date? {
        if let n = number(key), n > 0, n < 253402300799 { return Date(timeIntervalSince1970: n) }
        guard let s = string(key) else { return nil }
        let f = ISO8601DateFormatter()
        if let date = f.date(from: s) { return date }
        f.formatOptions.insert(.withFractionalSeconds)
        return f.date(from: s)
    }
}

enum Quota {
    static func codexPlan(_ obj: JSON) -> String? {
        obj.part("rateLimitsByLimitId").part("codex").string("planType") ?? obj.part("rateLimits").string("planType")
    }
    // Only recognized plans with actual windows may contribute a slot.
    static func read(_ provider: Provider, _ data: JSON, fallback: String? = nil) -> [Meter] {
        var result = [Meter]()
        switch provider {
        case .claude:
            guard let plan = data.string("subscription_type")?.lowercased(),
                  ["pro","max","ultra","team","enterprise","education","edu"].contains(plan),
                  data["rate_limits_available"] as? Bool != false else { return [] }
            let limits = data.part("rate_limits")
            for (key, group) in [("five_hour",""),("seven_day",""),("seven_day_opus","Opus"),
                                 ("seven_day_sonnet","Sonnet"),("seven_day_cowork","Cowork"),("seven_day_oauth_apps","Apps")] {
                let w = limits.part(key)
                guard let used = w.number("utilization") else { continue }
                let exact = used >= 100 ? 100 : (w.number("utilization_precise") ?? used)
                result.append(Meter(group, key == "five_hour" ? "5h" : "Weekly", 100 - exact, w.date("resets_at")))
            }
            for item in limits.rows("limits") {
                guard let used = item.number("percent"), let kind = item.string("kind"),
                      ["session","weekly_all","weekly_scoped"].contains(kind) else { continue }
                let group = kind == "weekly_scoped" ? item.part("scope").string("label") : ""
                guard let group else { continue }
                let meter = Meter(group, kind == "session" ? "5h" : "Weekly", 100 - used, item.date("resets_at"))
                if !result.contains(where: { $0.id == meter.id }) { result.append(meter) }
            }
        case .codex:
            let plans = ["go","plus","pro","prolite","promax","team","business","enterprise","enterprise_cbp_automation",
                         "enterprise_cbp_usage_based","self_serve_business_prolite","self_serve_business_usage_based",
                         "ent26","hc","hc_consumption","law","finserv","education","edu","edu_plus","edu_pro","sci","sci_plus"]
            guard let plan = (codexPlan(data) ?? fallback)?.lowercased(), plans.contains(plan) else { return [] }
            let main = (data.part("rateLimitsByLimitId")["codex"] as? JSON) ?? data.part("rateLimits")
            for key in ["primary","secondary"] {
                let w = main.part(key)
                guard let used = w.number("usedPercent") else { continue }
                let minutes = Int(min(5256000, max(0, w.number("windowDurationMins") ?? 0)))
                let window: String
                switch minutes {
                case 0: window = key.capitalized
                case 1440: window = "Daily"
                case 10080: window = "Weekly"
                default: window = minutes % 60 == 0 ? "\(minutes/60)h" : "\(minutes)m"
                }
                result.append(Meter("", window, 100 - used, w.date("resetsAt")))
            }
        case .antigravity:
            let body = data.part("command").part("data")
            for row in body.rows("groups") where row["disabled"] as? Bool != true {
                var group = row.string("name") ?? "Models"
                if group.lowercased().hasSuffix(" models") { group.removeLast(7) }
                group = group.replacingOccurrences(of: " and ", with: " + ")
                let buckets = row.rows("buckets")
                for b in buckets.filter({ $0.string("window") == "5h" }) + buckets.filter({ $0.string("window") != "5h" }) {
                    guard b["disabled"] as? Bool != true, let left = b.number("remaining_fraction") else { continue }
                    let window = b.string("window") ?? b.string("name") ?? "Quota"
                    result.append(Meter(group, window == "weekly" ? "Weekly" : window, 100 * left, b.date("reset_time")))
                }
            }
            if let tier = body.string("plan_tier") ?? data.string("plan_tier") {
                let plan = tier.lowercased().replacingOccurrences(of: "_", with: " ").trimmingCharacters(in: .whitespaces)
                guard ["pro","ultra","google ai pro","google ai ultra","business","enterprise","teams","education","premium"].contains(plan) else { return [] }
            } else if !result.contains(where: { m in
                m.window == "5h" && result.contains { $0.window == "Weekly" && $0.group == m.group }
            }) { return [] }
        }
        return result
    }
}

struct Feed: Identifiable {
    let provider: Provider
    var meters: [Meter]
    let read: Date
    var id: Provider { provider }
    func primary(_ key: String?) -> Meter? { meters.first { $0.id == key } ?? meters.first }
    func companion(to m: Meter, at now: Date) -> Meter? {
        meters.first { $0.group == m.group && $0.window != m.window && !$0.expired(now) }
    }
}
