import Foundation
import Darwin

enum CLIError: Error { case badResponse, stopped, timedOut, tooLarge }

// Finder does not read .zshrc. Add common installation locations without running a shell.
enum CLI {
    static func searchPaths(_ env: [String: String], home: String) -> [String] {
        var paths = [home+"/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", home+"/.npm-global/bin",
                     home+"/.volta/bin", home+"/.bun/bin", home+"/.asdf/shims", home+"/.local/share/mise/shims",
                     home+"/.antigravity/bin", "/Applications/Codex.app/Contents/Resources"]
        let node = home+"/.nvm/versions/node"
        if let versions = try? FileManager.default.contentsOfDirectory(atPath: node) {
            for version in versions.sorted(by: { $0.localizedStandardCompare($1) == .orderedDescending }) {
                paths.append(node+"/"+version+"/bin")
            }
        }
        paths += (env["PATH"] ?? "").split(separator: ":").map(String.init).filter { $0.hasPrefix("/") }
        return paths + ["/usr/bin","/bin","/usr/sbin","/sbin"]
    }

    static func read(_ provider: Provider, paths: [String]? = nil, timeout: TimeInterval = 25) throws -> [Meter] {
        var env = ProcessInfo.processInfo.environment
        let home = FileManager.default.homeDirectoryForCurrentUser
        let dirs = paths ?? searchPaths(env, home: home.path)
        guard let path = dirs.map({ $0+"/"+provider.executable }).first(where: {
            FileManager.default.isExecutableFile(atPath: $0)
        }) else { return [] }
        env["PATH"] = dirs.joined(separator: ":")
        let process = Process()
        process.environment = env
        process.executableURL = URL(fileURLWithPath: path)
        process.currentDirectoryURL = FileManager.default.temporaryDirectory
        let input = Pipe(), output = Pipe()
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        switch provider {
        case .claude:
            process.arguments = ["-p","--input-format","stream-json","--output-format","stream-json",
                "--verbose","--no-session-persistence","--safe-mode","--strict-mcp-config","--tools",""]
        case .codex: process.arguments = ["app-server","--stdio"]
        case .antigravity: process.arguments = ["usage","--json"]
        }
        try process.run()
        let writer = input.fileHandleForWriting
        let reader = output.fileHandleForReading
        defer {
            try? writer.close()
            try? reader.close()
            for _ in 0..<12 where process.isRunning { usleep(25_000) }
            if process.isRunning { process.terminate() }
            if process.isRunning {
                usleep(100_000)
                if process.isRunning { kill(process.processIdentifier, SIGKILL) }
            }
        }
        let until = ProcessInfo.processInfo.systemUptime + timeout
        var buffer = Data(), count = 0
        func receive() throws -> Bool {
            let remaining = until - ProcessInfo.processInfo.systemUptime
            if remaining <= 0 { throw CLIError.timedOut }
            var fd = pollfd(fd: reader.fileDescriptor, events: Int16(POLLIN), revents: 0)
            let rc = poll(&fd, 1, Int32(max(1,remaining * 1000)))
            if rc == 0 { throw CLIError.timedOut }
            if rc < 0 && errno == EINTR { return true }
            if rc < 0 { throw CLIError.stopped }
            // A stdio server waits for our next request. Consume only the bytes ready now.
            var data = [UInt8](repeating:0,count:16384)
            let n = data.withUnsafeMutableBytes { Darwin.read(reader.fileDescriptor,$0.baseAddress,$0.count) }
            if n < 0 && errno == EINTR { return true }
            guard n > 0 else { return false }
            count += n
            guard count <= 4 * 1024 * 1024 else { throw CLIError.tooLarge }
            buffer.append(contentsOf:data.prefix(n))
            return true
        }
        func send(_ object: JSON) throws {
            var packet = try JSONSerialization.data(withJSONObject: object)
            packet.append(10)
            try writer.write(contentsOf: packet)
        }
        func response(_ id: String) throws -> JSON {
            let claude = provider == .claude
            while true {
                guard let end = buffer.firstIndex(of: 10) else {
                    if try receive() { continue }
                    throw CLIError.stopped
                }
                let raw = buffer[..<end]
                buffer.removeSubrange(...end)
                guard let obj = try? JSONSerialization.jsonObject(with: raw) as? JSON else { continue }
                let record = claude ? obj.part("response") : obj
                guard record.string(claude ? "request_id" : "id") == id else { continue }
                guard record["error"] == nil, record.string("subtype") != "error",
                      let value = record[claude ? "response" : "result"] as? JSON else { throw CLIError.badResponse }
                return value
            }
        }
        switch provider {
        case .claude:
            try send(["type":"control_request","request_id":"init","request":["subtype":"initialize"]])
            _ = try response("init")
            try send(["type":"control_request","request_id":"quota","request":["subtype":"get_usage","skip_behaviors":true]])
            return try Quota.read(provider, response("quota"))
        case .codex:
            let info = ["name":"pulselet","title":"Pulselet","version":Bundle.main.version]
            try send(["method":"initialize","id":"init","params":["clientInfo":info]])
            _ = try response("init")
            try send(["method":"initialized","params":JSON()])
            try send(["method":"account/rateLimits/read","id":"quota","params":JSON()])
            let quota = try response("quota")
            var plan: String?
            if Quota.codexPlan(quota) == nil {
                try send(["method":"account/read","id":"plan","params":["refreshToken":false]])
                plan = try response("plan").part("account").string("planType")
            }
            return Quota.read(provider, quota, fallback: plan)
        case .antigravity:
            try writer.close()
            while try receive() {}
            guard let obj = try JSONSerialization.jsonObject(with: buffer) as? JSON else { throw CLIError.badResponse }
            return Quota.read(provider, obj)
        }
    }
}

extension Bundle {
    var version: String { object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.5.0" }
}
