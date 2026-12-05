import Foundation

@main
struct AssistantStoreCheck {
    static func main() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let shared = directory.appendingPathComponent("Shared")
        let store = AssistantStore(shared: shared, local: directory.appendingPathComponent("Local"))
        defer { try? FileManager.default.removeItem(at: directory) }
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let archive = directory.appendingPathComponent("exported.zip")
        try Data([0x50, 0x4b, 0x03, 0x04, 0x01]).write(to: archive)
        try store.saveBackup(archive)
        try store.saveBackup(archive)
        let copies = try store.backups()
        precondition(copies.count == 2 && copies[0].id != copies[1].id)

        try store.submit("import", name: "恢复", source: copies[0].url)
        precondition(store.pending)
        let request = try Data(contentsOf: shared.appendingPathComponent("request.json"))
        let record = try JSONSerialization.jsonObject(with: request) as! [String: Any]
        let payload = shared.appendingPathComponent((record["id"] as! String) + ".input")
        let payloadBytes = try Data(contentsOf: payload)
        let originalBytes = try Data(contentsOf: archive)
        precondition(payloadBytes == originalBytes && FileManager.default.fileExists(atPath: copies[0].url.path))
        do {
            try store.submit("new", name: "不应覆盖")
            fatalError("A pending request was overwritten")
        } catch is AssistantError {}
        try store.saveConnection(ConnectionSettings(useLocal: false, host: "example.test", directoryPort: 10101))
        let settings = try store.connection()
        precondition(settings.host == "example.test" && !settings.useLocal)
        do {
            try store.saveConnection(ConnectionSettings(useLocal: false, host: "999.0.0.1"))
            fatalError("An invalid external address was accepted")
        } catch is AssistantError {}
        try checkModImport(in: directory)
        print("AssistantStore contract passed")
    }

    private static func checkModImport(in directory: URL) throws {
        let shared = directory.appendingPathComponent("ModShared")
        let local = directory.appendingPathComponent("ModLocal")
        let store = AssistantStore(shared: shared, local: local)
        let selected = directory.appendingPathComponent("fixture.zip")
        // The assistant stages ZIPs. The game validates the archive and manifest.
        let header = Data([0x50, 0x4b, 0x03, 0x04])
        try Data("invalid zip".utf8).write(to: selected)
        do {
            try store.submit("modImport", source: selected)
            fatalError("Invalid ZIP was staged")
        } catch is AssistantError {}
        precondition(!store.pending)
        var bytes = header
        bytes.append(Data(repeating: 1, count: 2 * 1024 * 1024))
        try bytes.write(to: selected)
        let unpaired = AssistantStore(shared: nil, local: local)
        do {
            try unpaired.submit("modImport", source: selected)
            fatalError("Missing app group accepted a game operation")
        } catch is AssistantError {}
        try store.submit("modImport", source: selected)
        let request = try Data(contentsOf: shared.appendingPathComponent("request.json"))
        let record = try JSONSerialization.jsonObject(with: request) as! [String: Any]
        let payload = shared.appendingPathComponent((record["id"] as! String) + ".input")
        let staged = try Data(contentsOf: payload)
        precondition(record["action"] as? String == "modImport" && staged == bytes && store.pending)
    }
}
