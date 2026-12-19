import AppKit
import SwiftUI
import ServiceManagement

enum Page: Equatable { case summary, detail(Provider), options }

@MainActor final class Model: ObservableObject {
    @Published var feeds: [Feed] = []
    @Published var busy = Set<Provider>()
    @Published var now = Date()
    @Published var page = Page.summary {
        didSet { if oldValue != page { detailPage = 0 } }
    }
    @Published var detailPage = 0
    @Published var cutout = Cutout()
    @Published var opened = false
    @Published var pinned = false
    @Published var faded = false
    @Published var hidden = false
    @Published var used: Bool { didSet { defaults.set(used,forKey:"used") } }
    @Published var light: Bool { didSet { defaults.set(light,forKey:"light") } }
    @Published var radius: CGFloat { didSet { defaults.set(Double(radius),forKey:"radius") } }
    @Published var login = false
    @Published var requiresApproval = false
    @Published var notice = ""
    @Published var updateLabel = "Check for updates"
    @Published var updateBusy = false
    @Published var release: Release?
    private let defaults: UserDefaults
    private var lastAttempt = [Provider:Date]()
    private var lastCheck = Date.distantPast
    private var noteUntil = Date.distantPast
    private var loadedSound: NSSound?
    var preview = false

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        used = defaults.bool(forKey:"used")
        light = defaults.bool(forKey:"light")
        radius = CGFloat(defaults.object(forKey:"radius") as? Double ?? 26)
    }
    var focus: Feed? {
        if case .detail(let p) = page { return feeds.first { $0.provider == p } }
        return nil
    }
    var heading: String {
        if let focus { return focus.provider.rawValue }
        return page == .options ? "Options" : used ? "Used" : "Remaining"
    }
    var pageCount: Int { max(1,((focus?.meters.count ?? 0)+4)/5) }
    var detailSlice: [Meter] {
        let start = 5 * min(detailPage,pageCount-1)
        return Array((focus?.meters ?? []).dropFirst(start).prefix(5))
    }
    var strip: CGSize { CGSize(width:cutout.compactWidth(feeds.count),height:cutout.height) }
    var panel: CGSize {
        let rows = focus == nil ? feeds.count : detailSlice.count
        let body = page == .options ? CGFloat(266) : CGFloat(min(5,rows) * 77)
        return CGSize(width:cutout.width(feeds.count),height:cutout.inset+98+body)
    }
    var status: String {
        if !notice.isEmpty { return notice }
        if page == .options { return "Saved on this Mac" }
        if !busy.isEmpty { return "Refreshing usage…" }
        let seconds = max(0,Int(now.timeIntervalSince(feeds.map(\.read).min() ?? now)))
        if seconds < 10 { return "Updated just now" }
        return seconds < 60 ? "Updated \(seconds)s ago" : "Updated \(seconds/60)m ago"
    }
    func tell(_ message: String) { notice = message; noteUntil = Date().addingTimeInterval(4) }
    func primary(_ feed: Feed) -> Meter? { feed.primary(defaults.string(forKey:feed.provider.selection)) }
    func select(_ p: Provider, _ m: Meter) {
        defaults.set(m.id,forKey:p.selection)
        page = .summary
    }
    func reset() {
        for p in Provider.allCases { defaults.removeObject(forKey:p.selection) }
        page = .summary
    }
    func flip() {
        light.toggle()
        guard !preview else { return }
        if loadedSound == nil, let url = Bundle.main.url(forResource:"Theme",withExtension:"wav") {
            loadedSound = NSSound(contentsOf:url,byReference:false)
        }
        loadedSound?.stop()
        loadedSound?.play()
    }
    func updateLoginStatus() {
        login = SMAppService.mainApp.status == .enabled
        requiresApproval = SMAppService.mainApp.status == .requiresApproval
    }
    func configureLogin(firstLaunch: Bool = false) {
        updateLoginStatus()
        if firstLaunch {
            let parent = Bundle.main.bundleURL.deletingLastPathComponent().path
            guard parent == "/Applications" || parent == NSHomeDirectory()+"/Applications",
                  !defaults.bool(forKey:"loginOffered") else { return }
            defaults.set(true,forKey:"loginOffered")
            if login || requiresApproval { return }
        }
        if requiresApproval { SMAppService.openSystemSettingsLoginItems(); return }
        do {
            if login { try SMAppService.mainApp.unregister() }
            else { try SMAppService.mainApp.register() }
        } catch { tell("Check Login Items in System Settings") }
        updateLoginStatus()
        if requiresApproval { tell("Approve in Login Items") }
    }
    func tick(manual: Bool = false) {
        now = Date()
        if !notice.isEmpty && now >= noteUntil { notice = "" }
        if now.timeIntervalSince(lastCheck) >= 21600 { checkForUpdates() }
        var requested = false
        for p in Provider.allCases where !busy.contains(p) {
            if manual, let focus, focus.provider != p { continue }
            let since = lastAttempt[p] ?? .distantPast
            let feed = feeds.first { $0.provider == p }
            let reset = feed?.meters.contains { $0.expired(now) && ($0.reset ?? .distantPast) > since } ?? false
            let delay: Double = manual || reset ? 8 : feed == nil ? 180 : opened ? 30 : 60
            guard now.timeIntervalSince(since) >= delay else { continue }
            lastAttempt[p] = now
            busy.insert(p)
            requested = true
            Task {
                let values = await Task.detached(priority:.utility) { (try? CLI.read(p)) ?? [] }.value
                busy.remove(p)
                var next = feeds.filter { $0.provider != p }
                if !values.isEmpty { next.append(Feed(provider:p,meters:values,read:Date())) }
                feeds = Provider.allCases.compactMap { key in next.first { $0.provider == key } }
                if case .detail(let chosen) = page, chosen == p && values.isEmpty { page = .summary }
                if feeds.isEmpty { pinned = false }
            }
        }
        if manual && !requested { tell("Checked recently") }
    }
    func checkForUpdates() {
        guard !updateBusy else { return }
        lastCheck = Date()
        updateBusy = true
        updateLabel = "Checking…"
        Task {
            defer { updateBusy = false }
            do {
                release = try await Release.latest()
                updateLabel = release.map { "Update to v" + $0.version } ?? "Up to date"
            } catch { updateLabel = release == nil ? "Retry update check" : "Retry update" }
        }
    }
    func updateAction() {
        if updateBusy { return }
        guard let release else { checkForUpdates(); return }
        updateBusy = true
        updateLabel = "Installing…"
        Task {
            do {
                try await release.install()
            } catch {
                updateBusy = false
                updateLabel = "Retry update"
                tell("Install in a writable Applications folder")
                NSWorkspace.shared.open(Release.downloadPage)
            }
        }
    }
}
