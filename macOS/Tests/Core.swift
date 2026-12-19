import Foundation
import Darwin

func expect(_ ok: Bool, _ message: String) {
    if !ok { fatalError(message) }
    print("PASS  \(message)")
}

@main struct CoreChecks {
    static func main() throws {
        setbuf(stdout, nil)
        signal(SIGPIPE, SIG_IGN)
        let claude: JSON = ["subscription_type": "pro","rate_limits": [
            "five_hour":["utilization":12, "resets_at":"2099-01-01T00:00:00.000Z"],
            "seven_day":["utilization":100, "utilization_precise":99.8]
        ] as JSON]
        let m = Quota.read(.claude,claude)
        expect(m.count == 2 && m.first?.remaining == 88 && m.last?.remaining == 0 && m.first?.reset != nil,"Claude and weekly exhaustion")
        var free = claude
        free["subscription_type"] = "free"
        expect(Quota.read(.claude,free).isEmpty,"Free plan filtered")
        let codex: JSON = ["rateLimits":["primary":["usedPercent":36,"windowDurationMins":10080]]]
        expect(Quota.read(.codex,codex).isEmpty,"No inferred Codex subscription")
        let w = Quota.read(.codex,codex,fallback:"plus")
        expect(w.first?.window == "Weekly" && w.first?.remaining == 64,"Codex fallback tier")
        let google: JSON = ["command":["data":["groups":[["name":"Gemini Models","buckets":[["window":"weekly","remaining_fraction":0.42]]]]]]]
        expect(Quota.read(.antigravity,google).isEmpty,"Weekly-only free tier filtered")
        expect(Meter("", "5h", 20, .distantPast).value(false,Date()) == "—","Expired meters hidden")
        expect(Cutout().compactWidth(0)==0 && Cutout().compactWidth(1) < Cutout().compactWidth(2),"Dynamic width")
        let notch = Cutout(gap: 200,inset: 37)
        expect(notch.width(3) >= 482 && notch.height == 37,"Leave camera clearance")
        var hover = Hover()
        func point(_ time: Double, _ modifier: Bool, _ down: Bool = false) {
            hover.update(x:0,y:12,strip:CGSize(width:251,height:31),panel:CGSize(width:366,height:332),
                         radius:26,command:modifier,mouseDown:down,time:time)
        }
        point(0,false)
        expect(hover.faded && !hover.interactive && !hover.opened,"Passive pointer passes through")
        point(1,true,true); point(1.5,true)
        expect(!hover.opened,"Command-click does not activate")
        point(2,false); point(3,true); point(3.1,true)
        expect(!hover.opened,"Dwell threshold")
        point(3.16,true)
        expect(hover.opened && hover.interactive,"Deliberate hover")
        hover.pinned = true; point(4,false)
        expect(hover.opened && !hover.interactive,"Pinned panel passes clicks through")
        hover.pinned = false; point(5,false)
        expect(!hover.opened,"Release closes")
        let files = FileManager.default
        let dir = files.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try files.createDirectory(at:dir,withIntermediateDirectories:true)
        defer { try? files.removeItem(at:dir) }
        func fixture(_ provider: Provider, _ script: String) throws {
            let file = dir.appendingPathComponent(provider.executable)
            try ("#!/bin/bash\nset -eu\n"+script+"\n").write(to:file,atomically:true,encoding:.utf8)
            try files.setAttributes([.posixPermissions:0o700],ofItemAtPath:file.path)
        }
        try fixture(.claude, """
        read -r a; [[ "$a" == *initialize* ]]
        echo '{"response":{"request_id":"init","response":{}}}'
        read -r a; [[ "$a" == *get_usage* ]]
        echo '{"response":{"request_id":"quota","response":{"subscription_type":"max","rate_limits":{"five_hour":{"utilization":30}}}}}'
        """)
        try fixture(.codex, """
        read -r a; [[ "$a" == *initialize* ]]
        echo '{"id":"init","result":{}}'
        read -r a; read -r b
        echo '{"id":"quota","result":{"rateLimits":{"primary":{"usedPercent":51,"windowDurationMins":300}}}}'
        read -r a
        echo '{"id":"plan","result":{"account":{"planType":"pro"}}}'
        """)
        try fixture(.antigravity, """
        [[ "$1" == usage && "$2" == --json ]]
        echo '{"command":{"data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"weekly","remaining_fraction":0.2},{"window":"5h","remaining_fraction":0.81}]}]}}}'
        """)
        for (p,percent) in zip(Provider.allCases,[70.0,49.0,81.0]) {
            let rows = try CLI.read(p,paths:[dir.path],timeout:3)
            expect(rows.first?.remaining == percent,"Local CLI protocol for "+p.rawValue)
            if p == .antigravity {
                let feed = Feed(provider:p,meters:rows,read:Date())
                expect(feed.companion(to:rows[0],at:Date())?.remaining == 20,"Weekly meter matches group")
            }
        }
        try fixture(.codex,"exec /bin/sleep 5")
        do { _ = try CLI.read(.codex,paths:[dir.path],timeout:0.2); fatalError("Deadline ignored") }
        catch CLIError.timedOut { print("PASS  Unresponsive CLI stopped") }
    }
}
