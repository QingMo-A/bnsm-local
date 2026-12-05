import SwiftUI
import UniformTypeIdentifiers
import UIKit

@main
struct BattleSpiritAssistant: App {
    var body: some Scene { WindowGroup { AssistantView() } }
}

struct AssistantView: View {
    private enum Tab { case saves, backups, mods, connection }
    private enum Pick: String {
        case importSave, keepBackup, importMod, loadMods

        var requiresGame: Bool { self != .keepBackup }
        var contentType: UTType { self == .loadMods ? .json : .zip }
    }
    private struct NameRequest {
        let title: String
        let action: String
        var target: String? = nil
        var initial: String
        var source: URL? = nil
    }
    private enum Presentation: Identifiable {
        case picker(Pick)
        case name(NameRequest)
        case share(URL)

        var id: String {
            switch self {
            case .picker(let pick): return "picker-\(pick.rawValue)"
            case .name(let request): return "name-\(request.action)"
            case .share(let url): return "share-\(url.absoluteString)"
            }
        }
    }

    @Environment(\.scenePhase) private var phase
    @State private var tab: Tab = .saves
    @State private var snapshot: GameSnapshot?
    @State private var result: AssistantResult?
    @State private var backups: [AssistantBackup] = []
    @State private var connection = ConnectionSettings()
    @State private var port = "10101"
    @State private var pending = false
    @State private var busy = false
    @State private var presentation: Presentation?
    @State private var nameAfterPicker: NameRequest?
    @State private var archive: GameSnapshot.Profile?
    @State private var message = ""
    private let store = AssistantStore.live()
    private var paired: Bool { store.shared != nil }
    private var available: Bool { paired && !pending && !busy }

    var body: some View {
        TabView(selection: $tab) {
            page("存档", icon: "folder", tab: .saves) { saves }
            page("备份", icon: "externaldrive", tab: .backups) { backupList }
            page("模组", icon: "puzzlepiece.extension", tab: .mods) { mods }
            page("连接", icon: "network", tab: .connection) { server }
        }
        .tint(Color(red: 0.12, green: 0.37, blue: 0.56))
        .onAppear {
            refresh()
            do {
                connection = try store.connection()
                port = String(connection.directoryPort)
            } catch { message = error.localizedDescription }
        }
        .onChange(of: phase) { if $0 == .active { refresh() } }
        .sheet(item: $presentation, onDismiss: pickerDismissed) { item in
            switch item {
            case .picker(let pick):
                FilePicker(type: pick.contentType) { file in
                    picked(file, for: pick)
                }
            case .name(let request):
                NameSheet(title: request.title, value: request.initial) { value in
                    submit(request.action, target: request.target, name: value, source: request.source)
                }
            case .share(let url):
                ShareSheet(items: [url])
            }
        }
        .alert("归档存档", isPresented: Binding(get: { archive != nil }, set: { if !$0 { archive = nil } }), presenting: archive) { item in
            Button("归档", role: .destructive) { submit("archive", target: item.Id) }
            Button("取消", role: .cancel) {}
        } message: { item in
            Text("将「\(item.Name)」移出存档列表，并保留一份可重新导入的备份。")
        }
    }

    private func page<Content: View>(_ title: String, icon: String, tab: Tab, @ViewBuilder content: () -> Content) -> some View {
        NavigationView {
            List {
                if pending || busy || !message.isEmpty {
                    Section {
                        if busy { ProgressView("正在处理…") }
                        if pending {
                            Label("有一项修改待应用。请从多任务界面退出游戏，再重新打开。", systemImage: "clock")
                            Button("打开游戏", action: openGame)
                        }
                        if !message.isEmpty { Text(message).foregroundStyle(.secondary) }
                    }
                }
                content()
            }
            .listStyle(.insetGrouped)
            .refreshable { refresh() }
            .navigationTitle(title)
            .toolbar { ToolbarItem(placement: .navigationBarTrailing) {
                Button(action: refresh) { Label("刷新", systemImage: "arrow.clockwise") }
                    .accessibilityLabel("刷新")
            }}
        }
        .navigationViewStyle(.stack)
        .tabItem { Label(title, systemImage: icon) }
        .tag(tab)
    }

    private var saves: some View {
        Group {
            if !paired {
                Section {
                    Label("尚未获得游戏共享权限", systemImage: "link.badge.plus")
                    Text("配套游戏与助手需要使用同一 App Group。你仍可在「备份」页保存和分享文件。")
                        .foregroundStyle(.secondary)
                }
            } else {
                Section {
                    Button { presentation = .name(NameRequest(title: "新建存档", action: "new", initial: "新的冒险")) }
                        label: { Label("新建独立存档", systemImage: "plus") }
                    Button { choose(.importSave) } label: { Label("从「文件」导入", systemImage: "square.and.arrow.down") }
                }
                .disabled(!available)
                Section("游戏存档") {
                    if let current = snapshot?.profiles, !current.profiles.isEmpty {
                        ForEach(current.profiles) { item in
                            let active = item.Id == current.activeProfileId
                            VStack(alignment: .leading, spacing: 8) {
                                Text(item.Name).font(.headline)
                                if active { Label("当前存档", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.secondary) }
                            }
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .overlay(alignment: .trailing) {
                                Menu {
                                    if !active { Button("切换到此存档") { submit("switch", target: item.Id) } }
                                    Button("重命名") {
                                        presentation = .name(NameRequest(title: "重命名存档", action: "rename",
                                                                         target: item.Id, initial: item.Name))
                                    }
                                    Button("创建备份") { submit("backup", target: item.Id) }
                                    if !active { Button("归档", role: .destructive) { archive = item } }
                                } label: {
                                    Image(systemName: "ellipsis.circle").font(.title2).frame(width: 46, height: 44)
                                }
                                .accessibilityLabel("管理 \(item.Name)")
                                .disabled(!available)
                            }
                            .padding(.trailing, 4)
                        }
                    } else {
                        Text("暂无游戏存档。可以新建，也可以打开配套游戏同步现有进度。").foregroundStyle(.secondary)
                    }
                }
            }
        }
    }

    private var backupList: some View {
        Group {
            Section {
                Button { choose(.keepBackup) } label: { Label("从「文件」保留一份备份", systemImage: "square.and.arrow.down") }
                    .disabled(busy)
            } footer: {
                Text("每次保留都会创建独立副本。恢复时添加到存档列表，原备份继续保留。")
            }
            Section("备份文件") {
                if backups.isEmpty { Text("还没有备份。").foregroundStyle(.secondary) }
                ForEach(backups) { backup in
                    VStack(alignment: .leading, spacing: 5) {
                        Text(backup.url.deletingPathExtension().lastPathComponent).lineLimit(1)
                        Text(backup.date.formatted(date: .abbreviated, time: .shortened) + " · " +
                             ByteCountFormatter.string(fromByteCount: backup.bytes, countStyle: .file))
                            .font(.caption).foregroundStyle(.secondary)
                        HStack(spacing: 18) {
                            Button("导入到存档") {
                                presentation = .name(NameRequest(title: "恢复为独立存档", action: "import",
                                                                 initial: "从备份恢复", source: backup.url))
                            }
                            .disabled(!available)
                            Button("分享") { presentation = .share(backup.url) }
                        }.buttonStyle(.borderless)
                    }
                }
            }
        }
    }

    private var mods: some View {
        Group {
            Section {
                Button { choose(.importMod) } label: { Label("导入模组 ZIP", systemImage: "plus") }
                    .disabled(busy)
                Button("加载模组配置") { choose(.loadMods) }.disabled(!available)
                Button("导出模组配置") {
                    do { presentation = .share(try store.exportModConfiguration(snapshot?.mods ?? [])) }
                    catch { message = error.localizedDescription }
                }.disabled(snapshot == nil)
            } footer: {
                if paired {
                    Text("导入请求会在游戏完全退出并重新打开时处理。导出的配置包含已启用的模组。")
                } else {
                    Text("模组管理需要助手和合并端使用同一个 App Group。请检查两款应用的签名。")
                }
            }
            Section("已安装模组") {
                if snapshot?.mods.isEmpty != false { Text("暂无已安装模组。").foregroundStyle(.secondary) }
                ForEach(snapshot?.mods ?? []) { mod in
                    VStack(alignment: .leading, spacing: 5) {
                        Text(mod.title).font(.headline)
                        Text("v\(mod.Version) · \(mod.Disabled ? "已停用" : "已启用")")
                            .font(.caption).foregroundStyle(.secondary)
                        HStack(spacing: 18) {
                            Button(mod.Disabled ? "启用" : "停用") {
                                submit(mod.Disabled ? "modEnable" : "modDisable", target: mod.Id)
                            }
                            Button("移除", role: .destructive) { submit("modRemove", target: mod.Id) }
                        }.buttonStyle(.borderless).disabled(!available)
                    }
                }
            }
        }
    }

    private var server: some View {
        Group {
            Section {
                Toggle("使用本地服务端", isOn: $connection.useLocal)
            } footer: {
                Text("开启后，游戏下次启动时自动启动并连接内置服。")
            }
            if !connection.useLocal {
                Section("外部服务器") {
                    TextField("服务器域名或 IPv4 地址", text: $connection.host)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                    TextField("目录服端口", text: $port).keyboardType(.numberPad)
                    SecureField("连接凭据", text: $connection.identity)
                    TextField("64 位证书指纹", text: $connection.certificatePin)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                }
            }
            Section {
                Button("保存服务器设置") {
                    if !connection.useLocal {
                        guard let number = Int(port) else { message = "目录服端口需为数字。"; return }
                        connection.directoryPort = number
                    }
                    do {
                        try store.saveConnection(connection)
                        message = "已保存，游戏完全退出并重开后生效。"
                    } catch { message = error.localizedDescription }
                }.disabled(!paired || busy)
            } footer: {
                if !paired { Text("设置需要配套游戏与助手的 App Group 权限。") }
            }
        }
    }

    private func choose(_ selection: Pick) {
        guard !busy, presentation == nil else { return }
        if selection.requiresGame {
            guard paired else {
                message = "助手没有游戏共享权限。请确认两款应用的签名保留了同一个 App Group。"
                return
            }
            pending = store.pending
            guard !pending else {
                message = "还有一项请求待处理。请完全退出游戏并重新打开，再回到助手刷新。"
                return
            }
        }
        message = ""
        presentation = .picker(selection)
    }

    private func picked(_ file: URL?, for pick: Pick) {
        if let file, pick == .importSave {
            nameAfterPicker = NameRequest(title: "导入为独立存档", action: "import", initial: "导入的进度", source: file)
        }
        presentation = nil
        guard let file else { return }
        switch pick {
        case .importSave: break
        case .keepBackup:
            perform("已保留一份新备份。") { try store.saveBackup(file) }
        case .importMod: submit("modImport", source: file)
        case .loadMods: submit("modLoad", source: file)
        }
    }

    private func pickerDismissed() {
        guard let request = nameAfterPicker else { return }
        nameAfterPicker = nil
        presentation = .name(request)
    }

    private func refresh() {
        do {
            pending = store.pending
            snapshot = try store.snapshot()
            let current = try store.result()
            if !pending, let current, current.id != result?.id { message = current.message }
            result = current
            backups = try store.backups()
        } catch { message = error.localizedDescription }
    }

    private func submit(_ action: String, target: String? = nil, name: String? = nil, source: URL? = nil) {
        perform(action == "modImport" ? "已提交模组导入。" : "") {
            try store.submit(action, target: target, name: name, source: source)
        }
    }

    private func perform(_ success: String, work: @escaping @Sendable () throws -> Void) {
        guard !busy else { return }
        busy = true
        message = ""
        Task {
            do {
                try await Task.detached(priority: .userInitiated, operation: work).value
                message = success
                refresh()
            } catch { message = error.localizedDescription }
            busy = false
        }
    }

    private func openGame() {
        guard let url = URL(string: "bnsm-local-game://assistant") else { return }
        UIApplication.shared.open(url) { opened in
            if !opened { message = "未找到配套的 iOS 合并端。安装后可从这里打开游戏。" }
        }
    }
}

private struct NameSheet: View {
    @Environment(\.dismiss) private var dismiss
    let title: String
    @State var value: String
    let done: (String) -> Void
    var body: some View {
        NavigationView {
            Form { TextField("存档名称", text: $value) }
                .navigationTitle(title)
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                    ToolbarItem(placement: .confirmationAction) {
                        Button("确定") { done(value); dismiss() }
                            .disabled(value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                }
        }.navigationViewStyle(.stack)
    }
}

private struct ShareSheet: UIViewControllerRepresentable {
    let items: [Any]
    func makeUIViewController(context: Context) -> UIActivityViewController {
        UIActivityViewController(activityItems: items, applicationActivities: nil)
    }
    func updateUIViewController(_ controller: UIActivityViewController, context: Context) {}
}

private struct FilePicker: UIViewControllerRepresentable {
    let type: UTType
    let selected: (URL?) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(selected: selected) }

    func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let picker = UIDocumentPickerViewController(forOpeningContentTypes: [type], asCopy: false)
        picker.allowsMultipleSelection = false
        picker.delegate = context.coordinator
        return picker
    }

    func updateUIViewController(_ controller: UIDocumentPickerViewController, context: Context) {}

    final class Coordinator: NSObject, UIDocumentPickerDelegate {
        let selected: (URL?) -> Void

        init(selected: @escaping (URL?) -> Void) { self.selected = selected }

        func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
            selected(urls.first)
        }

        func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) {
            selected(nil)
        }
    }
}
