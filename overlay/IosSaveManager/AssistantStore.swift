import Foundation

struct GameSnapshot: Decodable {
    struct Profiles: Decodable {
        var activeProfileId: String
        var profiles: [Profile]
    }
    struct Profile: Decodable, Identifiable {
        let Id: String
        let Name: String
        var id: String { Id }
    }
    var version: Int
    var profiles: Profiles?
    var mods: [GameMod]
}

struct GameMod: Codable, Identifiable {
    struct Patch: Codable {
        var CardId: Int
        var FirstSkillDamagePercent: Int
    }
    var Id: String
    var Version: Int
    var Requires: String
    var RequiresVersion: Int
    var Disabled: Bool
    var Patches: [Patch]
    var id: String { Id }
    var title: String {
        if Id == "qingmo.local-tools" { return "调试工具与大佬商店" }
        return Id
    }
}

struct ConnectionSettings: Codable {
    var useLocal = true
    var host = ""
    var directoryPort = 10101
    var identity = ""
    var certificatePin = ""

    func validated() throws -> Self {
        if useLocal { return self }
        var settings = self
        let whitespace = CharacterSet.whitespacesAndNewlines
        settings.host = host.trimmingCharacters(in: whitespace)
        settings.identity = identity.trimmingCharacters(in: whitespace)
        settings.certificatePin = certificatePin.trimmingCharacters(in: whitespace)
        let hostPattern = #"(?i)\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*\.?\z"#
        guard settings.host.count <= 253, settings.host.range(of: hostPattern, options: .regularExpression) != nil,
              (1...65535).contains(directoryPort) else {
            throw AssistantError("请输入有效的域名或 IPv4 地址，端口范围为 1–65535。")
        }
        if settings.host.allSatisfy({ $0.isNumber || $0 == "." }) {
            let octets = settings.host.split(separator: ".", omittingEmptySubsequences: false)
            guard octets.count == 4, octets.allSatisfy({ part in
                guard let value = UInt8(part) else { return false }
                return String(value) == part
            }) else { throw AssistantError("IPv4 地址格式无效。") }
        }
        if !settings.identity.isEmpty || !settings.certificatePin.isEmpty {
            let identityPattern = #"\A[A-Za-z0-9_.@-]{1,128}:[A-Fa-f0-9]{64}\z"#
            let pinPattern = #"\A[A-Fa-f0-9]{64}\z"#
            guard settings.identity.range(of: identityPattern, options: .regularExpression) != nil,
                  settings.certificatePin.range(of: pinPattern, options: .regularExpression) != nil else {
                throw AssistantError("请一起填写服主给的连接凭据和 64 位证书指纹。")
            }
        }
        return settings
    }
}

struct AssistantError: LocalizedError {
    var errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

struct AssistantResult: Decodable {
    let id: String
    let success: Bool
    let message: String
}

struct AssistantBackup: Identifiable {
    let url: URL
    let date: Date
    let bytes: Int64
    var id: URL { url }
}

struct AssistantStore {
    struct Request: Encodable {
        let version = 1
        let id: String
        let action: String
        let target: String?
        let name: String?
    }
    private struct ModConfiguration: Encodable {
        let Version = 1
        let Mods: [GameMod]
    }

    let shared: URL?
    let local: URL
    private let files = FileManager.default
    static let saveLimit = 128 * 1024 * 1024

    static func live() -> Self {
        let local = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("BnsmAssistant", isDirectory: true)
        let group = Bundle.main.object(forInfoDictionaryKey: "BnsmAssistantAppGroup") as? String
        let shared = group.flatMap { FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: $0) }?
            .appendingPathComponent("Assistant-v1", isDirectory: true)
        return Self(shared: shared, local: local)
    }

    var pending: Bool {
        guard let shared else { return false }
        return ["request.json", "processing.json"].contains { name in
            files.fileExists(atPath: shared.appendingPathComponent(name).path)
        }
    }

    func snapshot() throws -> GameSnapshot? {
        guard let snapshot: GameSnapshot = try read("snapshot.json") else { return nil }
        guard snapshot.version == 1 else { throw AssistantError("请更新战灵助手。") }
        return snapshot
    }

    func result() throws -> AssistantResult? { try read("result.json") }
    func connection() throws -> ConnectionSettings { try read("connection.json") ?? ConnectionSettings() }

    func saveConnection(_ settings: ConnectionSettings) throws {
        let folder = try sharedFolder()
        let data = try JSONEncoder().encode(settings.validated())
        try data.write(to: folder.appendingPathComponent("connection.json"), options: [.atomic, .completeFileProtection])
    }

    func submit(_ action: String, target: String? = nil, name: String? = nil, source: URL? = nil) throws {
        let folder = try sharedFolder()
        guard !pending else { throw AssistantError("还有一项操作待处理，请重新启动游戏后刷新。") }
        let id = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        let staged = folder.appendingPathComponent(id + ".input")
        let command = folder.appendingPathComponent(id + ".request")
        defer { try? files.removeItem(at: command) }
        let profileName = name?.trimmingCharacters(in: .whitespacesAndNewlines)
        if let profileName,
           profileName.utf16.isEmpty || profileName.utf16.count > 40 || profileName.rangeOfCharacter(from: .controlCharacters) != nil {
            throw AssistantError("存档名应为 1–40 个字符。")
        }
        do {
            if let source {
                let limit: Int? = action == "modImport" ? nil : (action == "modLoad" ? 64 * 1024 : Self.saveLimit)
                try copy(source, to: staged, limit: limit, requireZip: action != "modLoad")
            }
            try JSONEncoder().encode(Request(id: id, action: action, target: target, name: profileName)).write(to: command)
            guard !pending else { throw AssistantError("还有一项操作待处理。") }
            try files.moveItem(at: command, to: folder.appendingPathComponent("request.json"))
        } catch {
            try? files.removeItem(at: staged)
            throw error
        }
    }

    func saveBackup(_ source: URL) throws {
        let folder = local.appendingPathComponent("Backups", isDirectory: true)
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        let basename = source.deletingPathExtension().lastPathComponent
        let label = String(basename.prefix(65))
        let suffix = UUID().uuidString.prefix(8)
        let url = folder.appendingPathComponent(label + "-" + suffix + ".zip")
        try copy(source, to: url, limit: Self.saveLimit, requireZip: true)
    }

    func backups() throws -> [AssistantBackup] {
        let folders = [local, shared].compactMap { $0 }.map { $0.appendingPathComponent("Backups", isDirectory: true) }
        let keys: Set<URLResourceKey> = [.isRegularFileKey, .contentModificationDateKey, .fileSizeKey]
        return try folders.flatMap { folder -> [AssistantBackup] in
            guard files.fileExists(atPath: folder.path) else { return [] }
            return try files.contentsOfDirectory(at: folder, includingPropertiesForKeys: Array(keys), options: .skipsHiddenFiles)
                .filter { $0.pathExtension.lowercased() == "zip" }
                .compactMap { url in
                    let info = try url.resourceValues(forKeys: keys)
                    guard info.isRegularFile == true, let length = info.fileSize, length > 0 else { return nil }
                    return AssistantBackup(url: url, date: info.contentModificationDate ?? .distantPast, bytes: Int64(length))
                }
        }.sorted { $0.date > $1.date }
    }

    func exportModConfiguration(_ mods: [GameMod]) throws -> URL {
        let folder = local.appendingPathComponent("Exports", isDirectory: true)
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        let file = folder.appendingPathComponent("Bnsm-Mods.json")
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(ModConfiguration(Mods: mods.filter { !$0.Disabled })).write(to: file, options: .atomic)
        return file
    }

    private func sharedFolder() throws -> URL {
        guard let shared else { throw AssistantError("存档联动需要配套游戏和同一 App Group 签名。") }
        try files.createDirectory(at: shared, withIntermediateDirectories: true)
        return shared
    }

    private func read<T: Decodable>(_ name: String) throws -> T? {
        guard let url = shared?.appendingPathComponent(name), files.fileExists(atPath: url.path) else { return nil }
        let data = try Data(contentsOf: url)
        return try JSONDecoder().decode(T.self, from: data)
    }

    private func copy(_ source: URL, to target: URL, limit: Int?, requireZip: Bool) throws {
        let access = source.startAccessingSecurityScopedResource()
        defer { if access { source.stopAccessingSecurityScopedResource() } }
        var coordinationError: NSError?
        var copyError: Error?
        NSFileCoordinator().coordinate(readingItemAt: source, options: [], error: &coordinationError) { input in
            do { try copyCoordinated(input, to: target, limit: limit, requireZip: requireZip) }
            catch { copyError = error }
        }
        if let coordinationError { throw coordinationError }
        if let copyError { throw copyError }
    }

    private func copyCoordinated(_ source: URL, to target: URL, limit: Int?, requireZip: Bool) throws {
        guard try source.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile == true else {
            throw AssistantError("请选择普通文件。")
        }
        let input = try FileHandle(forReadingFrom: source)
        defer { try? input.close() }
        let temporary = target.appendingPathExtension("part")
        guard files.createFile(atPath: temporary.path, contents: nil) else { throw AssistantError("无法暂存文件。") }
        defer { try? files.removeItem(at: temporary) }
        let output = try FileHandle(forWritingTo: temporary)
        defer { try? output.close() }
        var count = 0
        while let chunk = try input.read(upToCount: 65536), !chunk.isEmpty {
            if count == 0 && requireZip && Array(chunk.prefix(4)) != [0x50, 0x4b, 0x03, 0x04] {
                throw AssistantError("文件不是有效的 ZIP。")
            }
            count += chunk.count
            if let limit, count > limit { throw AssistantError("文件超过允许的大小。") }
            try output.write(contentsOf: chunk)
        }
        guard count > 0 else { throw AssistantError("文件为空。") }
        try output.synchronize()
        try files.moveItem(at: temporary, to: target)
    }
}
