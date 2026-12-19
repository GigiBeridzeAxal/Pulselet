import Foundation
import AppKit
import CryptoKit
import Darwin

enum UpdateError: Error { case invalid, failed, readOnly }

struct Release {
    static let repository = "GigiBeridzeAxal/Pulselet"
    static let downloadPage = URL(string:"https://github.com/"+repository+"/releases/latest")!
    let version: String
    let url: URL
    let size: Int
    let digest: String

    static func parse(_ data: JSON, current: String) -> Release? {
        guard data["draft"] as? Bool == false, data["prerelease"] as? Bool == false,
              let tag = data.string("tag_name"),
              tag.range(of:#"^v(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$"#,options:.regularExpression) != nil
        else { return nil }
        let version = String(tag.dropFirst())
        guard version.compare(current,options:.numeric) == .orderedDescending else { return nil }
        let filename = "Pulselet-"+version+"-macos-universal.zip"
        let address = "https://github.com/"+repository+"/releases/download/"+tag+"/"+filename
        guard let asset = data.rows("assets").first(where: { $0.string("name") == filename }),
              asset.string("state") == "uploaded", asset.string("browser_download_url") == address,
              let bytes = asset["size"] as? Int, bytes > 0 && bytes <= 32*1024*1024,
              let hash = asset.string("digest"),
              hash.range(of:"^sha256:[0-9a-f]{64}$",options:.regularExpression) != nil,
              let url = URL(string:address) else { return nil }
        return Release(version:version,url:url,size:bytes,digest:String(hash.dropFirst(7)))
    }

    static func latest() async throws -> Release? {
        let url = URL(string:"https://api.github.com/repos/"+repository+"/releases/latest")!
        var request = URLRequest(url:url,cachePolicy:.reloadIgnoringLocalCacheData,timeoutInterval:15)
        request.setValue("Pulselet/"+Bundle.main.version,forHTTPHeaderField:"User-Agent")
        let (data,response) = try await URLSession.shared.data(for:request)
        guard (response as? HTTPURLResponse)?.statusCode == 200, response.url == url,
              let object = try JSONSerialization.jsonObject(with:data) as? JSON else { throw UpdateError.failed }
        return parse(object,current:Bundle.main.version)
    }
    func verified(_ data: Data) -> Bool {
        data.count == size && SHA256.hash(data:data).map { String(format:"%02x",$0) }.joined() == digest
    }
    private func validate(_ archive: URL, at staging: URL) throws -> URL {
        func run(_ path: String, _ arguments: [String], listing: Bool = false) throws -> String {
            let task = Process(), pipe = Pipe()
            task.executableURL = URL(fileURLWithPath:path)
            task.arguments = arguments
            task.standardOutput = pipe
            task.standardError = FileHandle.nullDevice
            try task.run()
            let result = pipe.fileHandleForReading.readDataToEndOfFile()
            task.waitUntilExit()
            guard task.terminationStatus == 0 else { throw UpdateError.invalid }
            return listing ? String(decoding:result,as:UTF8.self) : ""
        }
        let bytes = try Data(contentsOf:archive,options:.mappedIfSafe)
        guard verified(bytes) else { throw UpdateError.invalid }
        let names = try run("/usr/bin/unzip",["-Z1",archive.path],listing:true).split(separator:"\n")
        guard !names.isEmpty, names.allSatisfy({ name in
            name.hasPrefix("Pulselet.app/") && !name.contains("\\") && !name.split(separator:"/").contains("..")
        }) else { throw UpdateError.invalid }
        _ = try run("/usr/bin/ditto",["-x","-k",archive.path,staging.path])
        let app = staging.appendingPathComponent("Pulselet.app")
        guard let enumerator = FileManager.default.enumerator(at:app,includingPropertiesForKeys:[.isSymbolicLinkKey]) else {
            throw UpdateError.invalid
        }
        for case let entry as URL in enumerator {
            if try entry.resourceValues(forKeys:[.isSymbolicLinkKey]).isSymbolicLink == true { throw UpdateError.invalid }
        }
        guard let bundle = Bundle(url:app), bundle.bundleIdentifier == "io.github.gigiberidzeaxal.Pulselet",
              bundle.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String == version,
              bundle.object(forInfoDictionaryKey:"CFBundleExecutable") as? String == "Pulselet" else { throw UpdateError.invalid }
        _ = try run("/usr/bin/codesign",["--verify","--strict",app.path])
        return app
    }
    // Both bundles stay on the same volume. Swapping avoids a missing-app interval.
    static func exchange(_ a: URL, _ b: URL) throws {
        if renamex_np(a.path,b.path,UInt32(RENAME_SWAP)) != 0 { throw UpdateError.readOnly }
    }
    @MainActor func install() async throws {
        let current = Bundle.main.bundleURL
        let parent = current.deletingLastPathComponent()
        let files = FileManager.default
        guard !current.path.contains("/AppTranslocation/"), files.isWritableFile(atPath:parent.path),
              current.pathExtension == "app" else { throw UpdateError.readOnly }
        let stage = parent.appendingPathComponent(".pulselet-"+UUID().uuidString)
        try files.createDirectory(at:stage,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        var keepBackup = false
        defer { if !keepBackup { try? files.removeItem(at:stage) } }
        var request = URLRequest(url:url,timeoutInterval:60)
        request.setValue("Pulselet/"+Bundle.main.version,forHTTPHeaderField:"User-Agent")
        let (temp,response) = try await URLSession.shared.download(for:request)
        guard (response as? HTTPURLResponse)?.statusCode == 200, response.url?.scheme == "https",
              let host = response.url?.host, ["github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"].contains(host)
              else { throw UpdateError.invalid }
        let archive = stage.appendingPathComponent("update.zip")
        try files.moveItem(at:temp,to:archive)
        let incoming = try await Task.detached(priority:.utility) { try validate(archive,at:stage) }.value
        try Self.exchange(current,incoming)
        do {
            let config = NSWorkspace.OpenConfiguration()
            config.createsNewApplicationInstance = true
            config.activates = false
            _ = try await NSWorkspace.shared.openApplication(at:current,configuration:config)
        } catch {
            do { try Self.exchange(current,incoming) } catch { keepBackup = true }
            throw UpdateError.failed
        }
        NSApp.terminate(nil)
    }
}
