import SwiftUI
import AppKit
import CryptoKit

@main struct UIChecks {
    @MainActor static func main() throws {
        setbuf(stdout,nil)
        if CommandLine.arguments[1] == "--package" {
            let archive = URL(fileURLWithPath:CommandLine.arguments[2])
            let destination = URL(fileURLWithPath:CommandLine.arguments[3])
            let contents = try Data(contentsOf:archive)
            let signature = SHA256.hash(data:contents).map { String(format:"%02x",$0) }.joined()
            let candidate = Release(version:CommandLine.arguments[4],url:archive,size:contents.count,digest:signature)
            let installed = try candidate.validate(archive,at:destination)
            precondition(FileManager.default.isExecutableFile(atPath:installed.appendingPathComponent("Contents/MacOS/Pulselet").path))
            print("PASS  Updater validates and extracts the universal ZIP")
            return
        }
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let folder = URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true)
        let key = "io.pulselet.tests."+UUID().uuidString
        let defaults = UserDefaults(suiteName:key)!
        defer { defaults.removePersistentDomain(forName:key) }
        let m = Model(defaults:defaults)
        m.preview = true
        let now = Date()
        m.now = now
        let feeds = Provider.allCases.enumerated().map { i,provider in
            let name = i == 2 ? "Gemini" : ""
            let five = Meter(name,"5h",[68,42,86][i],now.addingTimeInterval([8040,2880,11160][i]))
            let other = Meter(name,"Weekly",[81,63,57][i],now.addingTimeInterval(345600))
            return Feed(provider:provider,meters:[five,other],read:now)
        }
        for p in Provider.allCases {
            let url = Bundle.main.url(forResource:p.rawValue.lowercased(),withExtension:"png")!
            precondition(NSImage(contentsOf:url) != nil)
        }
        precondition(Bundle.main.url(forResource:"Theme",withExtension:"wav") != nil)
        let window = IslandPanel(contentRect:CGRect(x:30,y:30,width:550,height:550),styleMask:[.borderless,.nonactivatingPanel],
                                 backing:.buffered,defer:false)
        window.ignoresMouseEvents = true
        window.contentView = NSHostingView(rootView:Island(model:m))
        precondition(!window.canBecomeKey && !window.canBecomeMain && window.ignoresMouseEvents)
        print("PASS  Nonactivating AppKit panel and resources")
        @MainActor func snapshot(_ label:String) throws {
            let size = m.opened ? m.panel : m.strip
            let view = Island(model:m).frame(width:size.width+44,height:size.height+15,alignment:.top)
            // Also lay out real NSViews. The Intel hosted VM has no compatible Metal
            // device for SwiftUI ImageRenderer (actions/runner-images #15251).
            let host = NSHostingView(rootView:view)
            let rect = CGRect(origin:.zero,size:CGSize(width:size.width+44,height:size.height+15))
            window.setContentSize(rect.size)
            window.contentView = host
            host.frame = rect
            host.layoutSubtreeIfNeeded()
            precondition(abs(host.fittingSize.width-rect.width) < 1 && abs(host.fittingSize.height-rect.height) < 1)
            print("PASS  Native layout "+label)
            #if arch(x86_64)
            if ProcessInfo.processInfo.environment["GITHUB_ACTIONS"] == "true" { return }
            #endif
            let renderer = ImageRenderer(content:view)
            renderer.scale = 2
            guard let image = renderer.cgImage else { fatalError("No image") }
            let bitmap = NSBitmapImageRep(cgImage:image)
            precondition(image.width == Int((size.width+44)*2))
            let png = bitmap.representation(using:.png,properties:[:])!
            precondition(png.count > 1000)
            try png.write(to:folder.appendingPathComponent(label+".png"))
            print("PASS  "+label)
        }
        for count in 1...3 {
            m.feeds = Array(feeds.prefix(count))
            try snapshot("strip\(count)")
        }
        m.opened = true
        try snapshot("dark")
        m.flip()
        precondition(Model(defaults:defaults).light)
        try snapshot("light")
        m.page = .detail(.antigravity)
        try snapshot("detail")
        for i in 1...5 { m.feeds[2].meters.append(Meter("Workspace \(i)","5h",50,nil)) }
        precondition(m.pageCount == 2 && m.detailSlice.count == 5)
        try snapshot("many")
        m.detailPage = 1
        precondition(m.detailSlice.count == 2 && m.detailSlice[0].group == "Workspace 4")
        try snapshot("many-last")
        m.feeds = feeds
        m.select(.antigravity,feeds[2].meters[1])
        precondition(m.primary(feeds[2])?.window == "Weekly")
        m.reset()
        m.page = .options
        try snapshot("options")
        m.page = .summary
        m.opened = false
        try snapshot("strip-light")
        m.opened = true
        m.cutout = Cutout(gap:210,inset:37)
        m.light = false
        try snapshot("expanded-notch")
        m.opened = false
        for n in 1...3 {
            m.feeds = Array(feeds.prefix(n))
            try snapshot("notch\(n)")
        }
        let data = Data([1,2,3])
        let hash = SHA256.hash(data:data).map { String(format:"%02x",$0) }.joined()
        let name = "Pulselet-2.0.0-macos-universal.zip"
        var asset:JSON = ["name":name,"state":"uploaded","size":3,"digest":"sha256:"+hash,
            "browser_download_url":"https://github.com/"+Release.repository+"/releases/download/v2.0.0/"+name]
        var release:JSON = ["draft":false,"prerelease":false,"tag_name":"v2.0.0","assets":[asset]]
        let parsed = Release.parse(release,current:"1.9.9")!
        m.release = parsed
        m.cutout = Cutout()
        m.page = .detail(.antigravity)
        m.opened = true
        try snapshot("update")
        precondition(parsed.verified(data) && !parsed.verified(Data([1,2,2])))
        precondition(Release.parse(release,current:"2.0.0") == nil)
        release["prerelease"] = true
        precondition(Release.parse(release,current:"1.5.0") == nil)
        release["prerelease"] = false
        asset["browser_download_url"] = "https://example.com/file.zip"
        release["assets"] = [asset]
        precondition(Release.parse(release,current:"1.5.0") == nil)
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:temp,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:temp) }
        let left = temp.appendingPathComponent("one"), right = temp.appendingPathComponent("two")
        try data.write(to:left)
        try Data([0]).write(to:right)
        try Release.exchange(left,right)
        let updated = try Data(contentsOf:left)
        precondition(updated == Data([0]))
        try Release.exchange(left,right)
        let restored = try Data(contentsOf:left)
        precondition(restored == data)
        print("PASS  Release selection, package digest, atomic replacement and rollback")
    }
}
